import os from 'node:os';
import type { IncomingMessage, ServerResponse } from 'node:http';
import type { Plugin, PreviewServer, ViteDevServer } from 'vite';
import { WebSocket, WebSocketServer } from 'ws';

interface HubClient {
  id: string;
  ws: WebSocket;
  role: 'idle' | 'host' | 'client';
  roomId: string | null;
  roomName: string;
  format: number;
  lastSeen: number;
}

interface HubRoom {
  id: string;
  name: string;
  format: number;
  hostId: string;
  clientId: string | null;
  createdAt: number;
}

function getLocalIPv4Addresses(): string[] {
  const preferred: string[] = [];
  const others: string[] = [];
  const nets = os.networkInterfaces();
  for (const name of Object.keys(nets)) {
    const addrs = nets[name] ?? [];
    for (const info of addrs) {
      if (info.family !== 'IPv4' || info.internal) continue;
      if (info.address.startsWith('169.254.')) continue;
      if (
        info.address.startsWith('192.168.') ||
        info.address.startsWith('10.') ||
        /^172\.(1[6-9]|2\d|3[01])\./.test(info.address)
      ) {
        if (!preferred.includes(info.address)) preferred.push(info.address);
      } else if (!others.includes(info.address)) {
        others.push(info.address);
      }
    }
  }
  const all = [...preferred, ...others];
  return all.length > 0 ? all : ['127.0.0.1'];
}

function sendJson(ws: WebSocket, payload: unknown): void {
  if (ws.readyState === WebSocket.OPEN) {
    ws.send(JSON.stringify(payload));
  }
}

export function attachWsHub(
  httpServer: NonNullable<ViteDevServer['httpServer']>,
  middlewares: { use: (path: string, handler: (req: IncomingMessage, res: ServerResponse, next: () => void) => void) => void }
): void {
  middlewares.use('/api/lan-info', (req, res, next) => {
    if (req.method !== 'GET') {
      next();
      return;
    }
    res.setHeader('Content-Type', 'application/json; charset=utf-8');
    res.end(JSON.stringify({ ips: getLocalIPv4Addresses() }));
  });

  const wss = new WebSocketServer({ noServer: true });
  const clients = new Map<string, HubClient>();
  const rooms = new Map<string, HubRoom>();
  let nextId = 1;

  const broadcastRoomList = (): void => {
    const list = Array.from(rooms.values())
      .filter((r) => !r.clientId)
      .map((r) => ({
        id: r.id,
        roomName: r.name,
        format: r.format,
        createdAt: r.createdAt
      }));
    const msg = { type: 'hub_rooms', rooms: list };
    for (const c of clients.values()) {
      sendJson(c.ws, msg);
    }
  };

  const detachFromRoom = (client: HubClient, notifyPeer: boolean): void => {
    if (!client.roomId) return;
    const room = rooms.get(client.roomId);
    if (room) {
      if (room.hostId === client.id) {
        if (notifyPeer && room.clientId) {
          const peer = clients.get(room.clientId);
          if (peer) {
            peer.roomId = null;
            peer.role = 'idle';
            sendJson(peer.ws, { type: 'hub_peer_left', reason: '房主已关闭房间' });
          }
        }
        rooms.delete(room.id);
      } else if (room.clientId === client.id) {
        room.clientId = null;
        if (notifyPeer) {
          const host = clients.get(room.hostId);
          if (host) {
            sendJson(host.ws, { type: 'hub_peer_left', reason: '对方已断开连接' });
          }
        }
      }
    }
    client.roomId = null;
    client.role = 'idle';
    broadcastRoomList();
  };

  httpServer.on('upgrade', (req, socket, head) => {
    const urlStr = req.url ?? '';
    const pathname = urlStr.split('?')[0];
    if (pathname !== '/ws') return;
    wss.handleUpgrade(req, socket, head, (ws) => {
      wss.emit('connection', ws, req);
    });
  });

  wss.on('connection', (ws) => {
    const id = `c_${nextId++}`;
    const client: HubClient = {
      id,
      ws,
      role: 'idle',
      roomId: null,
      roomName: 'Ace Rally 房间',
      format: 0,
      lastSeen: Date.now()
    };
    clients.set(id, client);
    sendJson(ws, { type: 'hub_welcome', clientId: id, ips: getLocalIPv4Addresses() });
    broadcastRoomList();

    ws.on('message', (raw) => {
      client.lastSeen = Date.now();
      let msg: Record<string, unknown>;
      try {
        msg = JSON.parse(String(raw)) as Record<string, unknown>;
      } catch {
        return;
      }

      const kind = msg.type;
      if (kind === 'hub_list') {
        const list = Array.from(rooms.values())
          .filter((r) => !r.clientId)
          .map((r) => ({ id: r.id, roomName: r.name, format: r.format, createdAt: r.createdAt }));
        sendJson(ws, { type: 'hub_rooms', rooms: list });
        return;
      }

      if (kind === 'hub_host') {
        detachFromRoom(client, true);
        const roomId = String(msg.roomId || `ACE-${Math.floor(1000 + Math.random() * 9000)}`);
        const roomName = String(msg.roomName || 'Ace Rally 局域网房间').slice(0, 48);
        const format = Number(msg.format || 0);
        rooms.set(roomId, {
          id: roomId,
          name: roomName,
          format,
          hostId: client.id,
          clientId: null,
          createdAt: Date.now()
        });
        client.role = 'host';
        client.roomId = roomId;
        client.roomName = roomName;
        client.format = format;
        sendJson(ws, { type: 'hub_hosted', roomId, roomName, format });
        broadcastRoomList();
        return;
      }

      if (kind === 'hub_join') {
        detachFromRoom(client, true);
        const roomId = String(msg.roomId || '');
        const room = rooms.get(roomId);
        if (!room) {
          sendJson(ws, { type: 'hub_error', message: `未找到房间 ${roomId}` });
          return;
        }
        if (room.clientId) {
          sendJson(ws, { type: 'hub_error', message: '该房间已满' });
          return;
        }
        const host = clients.get(room.hostId);
        if (!host) {
          rooms.delete(room.id);
          broadcastRoomList();
          sendJson(ws, { type: 'hub_error', message: '房主已离线' });
          return;
        }
        room.clientId = client.id;
        client.role = 'client';
        client.roomId = room.id;
        sendJson(host.ws, { type: 'hub_peer_joined', roomId: room.id, peerId: client.id });
        sendJson(client.ws, { type: 'hub_joined', roomId: room.id, hostId: host.id, roomName: room.name, format: room.format });
        broadcastRoomList();
        return;
      }

      if (kind === 'hub_leave') {
        detachFromRoom(client, true);
        return;
      }

      if (kind === 'hub_relay') {
        if (!client.roomId) return;
        const room = rooms.get(client.roomId);
        if (!room) return;
        const targetId = client.id === room.hostId ? room.clientId : room.hostId;
        if (!targetId) return;
        const target = clients.get(targetId);
        if (target) {
          sendJson(target.ws, { type: 'hub_relay', payload: msg.payload });
        }
      }
    });

    ws.on('close', () => {
      detachFromRoom(client, true);
      clients.delete(id);
    });
  });

  httpServer.on('close', () => {
    wss.close();
  });
}

export function aceRallyWsHubPlugin(): Plugin {
  return {
    name: 'ace-rally-ws-hub',
    configureServer(server: ViteDevServer) {
      if (server.httpServer) {
        attachWsHub(server.httpServer, server.middlewares);
      }
    },
    configurePreviewServer(server: PreviewServer) {
      if (server.httpServer) {
        attachWsHub(server.httpServer, server.middlewares);
      }
    }
  };
}

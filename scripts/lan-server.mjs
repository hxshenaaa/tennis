import http from 'node:http';
import fs from 'node:fs';
import path from 'node:path';
import os from 'node:os';
import { fileURLToPath } from 'node:url';
import { WebSocket, WebSocketServer } from 'ws';

const __dirname = path.dirname(fileURLToPath(import.meta.url));
const distDir = path.resolve(__dirname, '../dist');
const port = Number(process.env.PORT || 5173);

const MIME = {
  '.html': 'text/html; charset=utf-8',
  '.js': 'application/javascript; charset=utf-8',
  '.css': 'text/css; charset=utf-8',
  '.json': 'application/json; charset=utf-8',
  '.png': 'image/png',
  '.jpg': 'image/jpeg',
  '.svg': 'image/svg+xml',
  '.ico': 'image/x-icon',
  '.woff2': 'font/woff2'
};

function getLocalIPv4Addresses() {
  const preferred = [];
  const others = [];
  const nets = os.networkInterfaces();
  for (const name of Object.keys(nets)) {
    for (const info of nets[name] || []) {
      if (info.family !== 'IPv4' || info.internal || info.address.startsWith('169.254.')) continue;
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

const server = http.createServer((req, res) => {
  const urlPath = (req.url || '/').split('?')[0];
  if (urlPath === '/api/lan-info') {
    res.setHeader('Content-Type', 'application/json; charset=utf-8');
    res.end(JSON.stringify({ ips: getLocalIPv4Addresses() }));
    return;
  }

  let filePath = path.join(distDir, urlPath === '/' ? 'index.html' : urlPath);
  if (!filePath.startsWith(distDir) || !fs.existsSync(filePath) || fs.statSync(filePath).isDirectory()) {
    filePath = path.join(distDir, 'index.html');
  }
  if (!fs.existsSync(filePath)) {
    res.statusCode = 404;
    res.end('dist/ not found. Run npm run build first.');
    return;
  }
  const ext = path.extname(filePath).toLowerCase();
  res.setHeader('Content-Type', MIME[ext] || 'application/octet-stream');
  res.setHeader('Cache-Control', 'no-store, no-cache, must-revalidate');
  fs.createReadStream(filePath).pipe(res);
});

const wss = new WebSocketServer({ noServer: true });
const clients = new Map();
const rooms = new Map();
let nextId = 1;

function sendJson(ws, payload) {
  if (ws.readyState === WebSocket.OPEN) ws.send(JSON.stringify(payload));
}

function broadcastRooms() {
  const list = Array.from(rooms.values())
    .filter((r) => !r.clientId)
    .map((r) => ({ id: r.id, roomName: r.name, format: r.format, createdAt: r.createdAt }));
  const msg = { type: 'hub_rooms', rooms: list };
  for (const c of clients.values()) sendJson(c.ws, msg);
}

function detach(client, notifyPeer) {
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
        if (host) sendJson(host.ws, { type: 'hub_peer_left', reason: '对方已断开连接' });
      }
    }
  }
  client.roomId = null;
  client.role = 'idle';
  broadcastRooms();
}

server.on('upgrade', (req, socket, head) => {
  if ((req.url || '').split('?')[0] !== '/ws') return;
  wss.handleUpgrade(req, socket, head, (ws) => wss.emit('connection', ws, req));
});

wss.on('connection', (ws) => {
  const id = `c_${nextId++}`;
  const client = { id, ws, role: 'idle', roomId: null };
  clients.set(id, client);
  sendJson(ws, { type: 'hub_welcome', clientId: id, ips: getLocalIPv4Addresses() });
  broadcastRooms();

  ws.on('message', (raw) => {
    let msg;
    try {
      msg = JSON.parse(String(raw));
    } catch {
      return;
    }
    if (msg.type === 'hub_list') {
      const list = Array.from(rooms.values())
        .filter((r) => !r.clientId)
        .map((r) => ({ id: r.id, roomName: r.name, format: r.format, createdAt: r.createdAt }));
      sendJson(ws, { type: 'hub_rooms', rooms: list });
    } else if (msg.type === 'hub_host') {
      detach(client, true);
      const roomId = String(msg.roomId || `ACE-${Math.floor(1000 + Math.random() * 9000)}`);
      rooms.set(roomId, {
        id: roomId,
        name: String(msg.roomName || 'Ace Rally 局域网房间').slice(0, 48),
        format: Number(msg.format || 0),
        hostId: client.id,
        clientId: null,
        createdAt: Date.now()
      });
      client.role = 'host';
      client.roomId = roomId;
      sendJson(ws, { type: 'hub_hosted', roomId });
      broadcastRooms();
    } else if (msg.type === 'hub_join') {
      detach(client, true);
      const room = rooms.get(String(msg.roomId || ''));
      if (!room) {
        sendJson(ws, { type: 'hub_error', message: '未找到该房间' });
        return;
      }
      if (room.clientId) {
        sendJson(ws, { type: 'hub_error', message: '该房间已满' });
        return;
      }
      const host = clients.get(room.hostId);
      if (!host) {
        rooms.delete(room.id);
        broadcastRooms();
        sendJson(ws, { type: 'hub_error', message: '房主已离线' });
        return;
      }
      room.clientId = client.id;
      client.role = 'client';
      client.roomId = room.id;
      sendJson(host.ws, { type: 'hub_peer_joined', roomId: room.id });
      sendJson(ws, { type: 'hub_joined', roomId: room.id, format: room.format });
      broadcastRooms();
    } else if (msg.type === 'hub_leave') {
      detach(client, true);
    } else if (msg.type === 'hub_relay' && client.roomId) {
      const room = rooms.get(client.roomId);
      if (!room) return;
      const targetId = client.id === room.hostId ? room.clientId : room.hostId;
      const target = clients.get(targetId);
      if (target) sendJson(target.ws, { type: 'hub_relay', payload: msg.payload });
    }
  });

  ws.on('close', () => {
    detach(client, true);
    clients.delete(id);
  });
});

server.listen(port, '0.0.0.0', () => {
  console.log(`\nACE RALLY 3JS LAN Server running:`);
  console.log(`  Local:   http://localhost:${port}`);
  for (const ip of getLocalIPv4Addresses()) {
    console.log(`  Network: http://${ip}:${port}`);
  }
  console.log('');
});

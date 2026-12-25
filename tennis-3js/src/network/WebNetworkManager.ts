import { CourtConstants } from '../core/CourtConstants';
import { MatchFormat, type DiscoveredRoomInfo } from '../core/GameTypes';
import type { NetworkAdapter } from '../gameplay/TennisMatchManager';
import type { NetMessage } from './NetProtocol';

type ActiveTransport = 'none' | 'tab' | 'ws' | 'peer';

const DISCOVERY_CHANNEL = 'acerally-discovery-v1';

interface TabBeacon {
  type: 'beacon' | 'join' | 'join_ack' | 'data' | 'leave';
  roomId: string;
  roomName?: string;
  format?: MatchFormat;
  senderId: string;
  payload?: NetMessage;
}

/**
 * Unified Web Multiplayer Manager supporting:
 * 1. Zero-server same-machine BroadcastChannel (instant two-tab discovery & 0ms play)
 * 2. LAN WebSocket Room Hub (/ws built into Vite dev/preview & scripts/lan-server.mjs)
 * 3. Optional PeerJS WebRTC P2P room code (?join=ACE-XXXX) for pure static hosting
 */
export class WebNetworkManager implements NetworkAdapter {
  isConnected = false;
  pingMs = 0;
  localIps: string[] = ['localhost'];
  discoveredRooms: DiscoveredRoomInfo[] = [];

  onPeerConnected?: () => void;
  onPeerDisconnected?: (reason: string) => void;
  onConnectFailed?: (reason: string) => void;
  onMessageReceived?: (msg: NetMessage) => void;
  onRoomsUpdated?: () => void;

  private instanceId = `p_${Math.random().toString(36).slice(2, 10)}`;
  private transport: ActiveTransport = 'none';
  private roomId = '';
  private role: 'idle' | 'host' | 'client' = 'idle';
  private hostedRoomName = 'Ace Rally 房间';
  private hostedFormat: MatchFormat = MatchFormat.Tiebreak7;

  // BroadcastChannel state
  private discoveryCh: BroadcastChannel | null = null;
  private beaconTimer: number | null = null;
  private roomPruneTimer: number | null = null;
  private activePeerId: string | null = null;

  // WebSocket LAN Hub state
  private ws: WebSocket | null = null;
  private wsReady = false;
  private wsRooms: DiscoveredRoomInfo[] = [];
  private tabRooms = new Map<string, DiscoveredRoomInfo>();
  private pingInterval: number | null = null;

  // Optional PeerJS P2P fallback
  private peerObj: {
    destroy: () => void;
    on: (ev: string, fn: (...args: unknown[]) => void) => void;
    connect: (id: string) => {
      on: (ev: string, fn: (...args: unknown[]) => void) => void;
      send: (d: unknown) => void;
      close: () => void;
      open: boolean;
    };
  } | null = null;
  private peerConn: {
    send: (d: unknown) => void;
    close: () => void;
    open: boolean;
  } | null = null;

  constructor() {
    this.initLocalInfo();
    this.initBroadcastChannel();
  }

  private initLocalInfo(): void {
    if (typeof window === 'undefined') return;
    fetch('./api/lan-info')
      .then((r) => (r.ok ? r.json() : null))
      .then((data: { ips?: string[] } | null) => {
        if (data?.ips && data.ips.length > 0) {
          this.localIps = data.ips;
        }
      })
      .catch(() => {
        if (window.location.hostname) {
          this.localIps = [window.location.hostname];
        }
      });
  }

  getInviteUrl(roomId: string): string {
    if (typeof window === 'undefined') return `?join=${roomId}`;
    const url = new URL(window.location.href);
    url.searchParams.set('join', roomId);
    return url.toString();
  }

  getLanUrl(): string {
    if (typeof window === 'undefined') return 'http://localhost:5173';
    const port = window.location.port ? `:${window.location.port}` : '';
    const ip = this.localIps[0] || window.location.hostname || 'localhost';
    return `${window.location.protocol}//${ip}${port}${window.location.pathname}`;
  }

  private initBroadcastChannel(): void {
    if (typeof BroadcastChannel === 'undefined') return;
    this.discoveryCh = new BroadcastChannel(DISCOVERY_CHANNEL);
    this.discoveryCh.onmessage = (ev: MessageEvent<TabBeacon>) => {
      const msg = ev.data;
      if (!msg || msg.senderId === this.instanceId) return;

      if (msg.type === 'beacon') {
        this.tabRooms.set(msg.roomId, {
          id: msg.roomId,
          roomName: msg.roomName || '同机标签页房间',
          format: msg.format ?? MatchFormat.Tiebreak7,
          source: 'tab',
          lastSeenTime: performance.now()
        });
        this.mergeRoomLists();
      } else if (msg.type === 'join' && this.role === 'host' && msg.roomId === this.roomId) {
        if (!this.isConnected) {
          this.transport = 'tab';
          this.activePeerId = msg.senderId;
          this.isConnected = true;
          this.stopBeacon();
          this.discoveryCh?.postMessage({
            type: 'join_ack',
            roomId: this.roomId,
            senderId: this.instanceId
          } satisfies TabBeacon);
          this.startPingLoop();
          this.onPeerConnected?.();
        }
      } else if (msg.type === 'join_ack' && this.role === 'client' && msg.roomId === this.roomId) {
        if (!this.isConnected) {
          this.transport = 'tab';
          this.activePeerId = msg.senderId;
          this.isConnected = true;
          this.startPingLoop();
          this.onPeerConnected?.();
        }
      } else if (
        msg.type === 'data' &&
        this.isConnected &&
        this.transport === 'tab' &&
        msg.roomId === this.roomId &&
        msg.payload
      ) {
        this.handleIncomingNetMessage(msg.payload);
      } else if (msg.type === 'leave' && msg.roomId === this.roomId && this.isConnected && this.transport === 'tab') {
        this.handleRemoteDisconnect('对方已断开连接');
      }
    };

    if (typeof window !== 'undefined') {
      this.roomPruneTimer = window.setInterval(() => {
        const now = performance.now();
        let changed = false;
        for (const [id, r] of this.tabRooms.entries()) {
          if (now - r.lastSeenTime > CourtConstants.RoomExpireSeconds * 1000) {
            this.tabRooms.delete(id);
            changed = true;
          }
        }
        if (changed) this.mergeRoomLists();
      }, 1000);
    }
  }

  private ensureWs(customHost?: string): WebSocket | null {
    if (typeof WebSocket === 'undefined' || typeof window === 'undefined') return null;
    if (this.ws && (this.ws.readyState === WebSocket.OPEN || this.ws.readyState === WebSocket.CONNECTING) && !customHost) {
      return this.ws;
    }
    this.closeWs();

    const proto = window.location.protocol === 'https:' ? 'wss:' : 'ws:';
    const targetHost = customHost ? customHost.trim() : window.location.host;
    if (!targetHost) return null;
    const url = targetHost.includes('://') ? targetHost : `${proto}//${targetHost}/ws`;

    try {
      const ws = new WebSocket(url);
      this.ws = ws;
      this.wsReady = false;

      ws.onopen = () => {
        this.wsReady = true;
        if (this.role === 'host' && this.roomId) {
          ws.send(
            JSON.stringify({
              type: 'hub_host',
              roomId: this.roomId,
              roomName: this.hostedRoomName,
              format: this.hostedFormat
            })
          );
        } else {
          ws.send(JSON.stringify({ type: 'hub_list' }));
        }
      };

      ws.onmessage = (ev) => {
        let data: Record<string, unknown>;
        try {
          data = JSON.parse(String(ev.data)) as Record<string, unknown>;
        } catch {
          return;
        }
        const kind = data.type;
        if (kind === 'hub_welcome' && Array.isArray(data.ips) && data.ips.length > 0) {
          this.localIps = data.ips.map(String);
        } else if (kind === 'hub_rooms' && Array.isArray(data.rooms)) {
          this.wsRooms = data.rooms.map((r: { id: string; roomName: string; format: number }) => ({
            id: r.id,
            roomName: r.roomName,
            format: r.format as MatchFormat,
            source: 'ws',
            lastSeenTime: performance.now()
          }));
          this.mergeRoomLists();
        } else if (kind === 'hub_peer_joined' && this.role === 'host' && !this.isConnected) {
          this.transport = 'ws';
          this.isConnected = true;
          this.stopBeacon();
          this.startPingLoop();
          this.onPeerConnected?.();
        } else if (kind === 'hub_joined' && this.role === 'client' && !this.isConnected) {
          this.transport = 'ws';
          this.isConnected = true;
          this.startPingLoop();
          this.onPeerConnected?.();
        } else if (kind === 'hub_peer_left' && this.isConnected && this.transport === 'ws') {
          this.handleRemoteDisconnect(String(data.reason || '对方已断开连接'));
        } else if (kind === 'hub_error' && this.role === 'client' && !this.isConnected) {
          this.onConnectFailed?.(String(data.message || '加入房间失败'));
          this.disconnect(false);
        } else if (kind === 'hub_relay' && data.payload && this.transport === 'ws') {
          this.handleIncomingNetMessage(data.payload as NetMessage);
        }
      };

      ws.onerror = () => {
        this.wsReady = false;
      };
      ws.onclose = () => {
        this.wsReady = false;
      };
      return ws;
    } catch {
      return null;
    }
  }

  private closeWs(): void {
    if (this.ws) {
      try {
        this.ws.close();
      } catch {
        // ignore
      }
      this.ws = null;
      this.wsReady = false;
    }
  }

  private mergeRoomLists(): void {
    const combined = new Map<string, DiscoveredRoomInfo>();
    for (const r of this.wsRooms) {
      if (r.id !== this.roomId) combined.set(r.id, r);
    }
    for (const r of this.tabRooms.values()) {
      if (r.id !== this.roomId) combined.set(r.id, r);
    }
    this.discoveredRooms = Array.from(combined.values());
    this.onRoomsUpdated?.();
  }

  startHost(roomName: string, format: MatchFormat): string {
    this.disconnect(false);
    this.role = 'host';
    this.roomId = `ACE-${Math.floor(1000 + Math.random() * 9000)}`;
    this.hostedRoomName = roomName || 'Ace Rally 房间';
    this.hostedFormat = format;

    // 1. BroadcastChannel beacon for zero-server same-machine multi-tab play
    const sendBeacon = () => {
      this.discoveryCh?.postMessage({
        type: 'beacon',
        roomId: this.roomId,
        roomName: this.hostedRoomName,
        format: this.hostedFormat,
        senderId: this.instanceId
      } satisfies TabBeacon);
    };
    sendBeacon();
    if (typeof window !== 'undefined') {
      this.beaconTimer = window.setInterval(sendBeacon, CourtConstants.DiscoveryBroadcastInterval * 1000);
    }

    // 2. LAN WebSocket hub (if running under Vite dev/preview or scripts/lan-server.mjs)
    const ws = this.ensureWs();
    if (ws && this.wsReady) {
      ws.send(
        JSON.stringify({
          type: 'hub_host',
          roomId: this.roomId,
          roomName: this.hostedRoomName,
          format: this.hostedFormat
        })
      );
    }

    // 3. Best-effort PeerJS WebRTC listener for internet/static-hosting link play
    this.tryHostPeerJs(this.roomId);

    return this.roomId;
  }

  private async tryHostPeerJs(roomId: string): Promise<void> {
    if (typeof window === 'undefined') return;
    try {
      const mod = await import('peerjs');
      const PeerCtor = mod.default;
      const peerId = `acerally-${roomId.toLowerCase()}`;
      const peer = new PeerCtor(peerId);
      if (this.role !== 'host' || this.roomId !== roomId) {
        peer.destroy();
        return;
      }
      this.peerObj = peer as unknown as typeof this.peerObj;
      peer.on('connection', (conn) => {
        if (this.isConnected) {
          conn.close();
          return;
        }
        conn.on('open', () => {
          if (this.isConnected) return;
          this.transport = 'peer';
          this.peerConn = conn;
          this.isConnected = true;
          this.stopBeacon();
          this.startPingLoop();
          this.onPeerConnected?.();
        });
        conn.on('data', (data) => {
          if (this.transport === 'peer' && data) {
            this.handleIncomingNetMessage(data as NetMessage);
          }
        });
        conn.on('close', () => {
          if (this.transport === 'peer') this.handleRemoteDisconnect('对方已断开连接');
        });
      });
      peer.on('error', () => {
        // Silently degrade if external signaling server is unreachable (LAN/Tab still works!)
      });
    } catch {
      // ignore offline
    }
  }

  openJoinPanel(): void {
    this.ensureWs();
    if (this.ws && this.wsReady) {
      this.ws.send(JSON.stringify({ type: 'hub_list' }));
    }
    this.mergeRoomLists();
  }

  closeJoinPanel(): void {
    // Keep BroadcastChannel active lightly so return is instant.
  }

  joinRoom(target: string): void {
    this.disconnect(false);
    const trimmed = target.trim();
    if (!trimmed) {
      this.onConnectFailed?.('请输入房间号或房主 IP');
      return;
    }

    this.role = 'client';

    // Case A: Known room code (ACE-XXXX)
    if (/^ACE-\d{3,6}$/i.test(trimmed)) {
      this.roomId = trimmed.toUpperCase();

      // 1) Try same-machine BroadcastChannel immediately
      if (this.tabRooms.has(this.roomId)) {
        this.discoveryCh?.postMessage({
          type: 'join',
          roomId: this.roomId,
          senderId: this.instanceId
        } satisfies TabBeacon);
      }

      // 2) Try LAN WebSocket hub
      const ws = this.ensureWs();
      if (ws) {
        const sendJoin = () => {
          ws.send(JSON.stringify({ type: 'hub_join', roomId: this.roomId }));
        };
        if (this.wsReady) sendJoin();
        else ws.addEventListener('open', sendJoin, { once: true });
      }

      // 3) Fallback PeerJS WebRTC P2P after brief local grace
      window.setTimeout(() => {
        if (!this.isConnected && this.role === 'client' && this.roomId === trimmed.toUpperCase()) {
          this.tryJoinPeerJs(this.roomId);
        }
      }, 650);

      // Timeout safeguard
      window.setTimeout(() => {
        if (!this.isConnected && this.role === 'client' && this.roomId === trimmed.toUpperCase()) {
          this.onConnectFailed?.(`连接房间 ${this.roomId} 超时`);
          this.disconnect(false);
        }
      }, 9000);
      return;
    }

    // Case B: Direct IP / host[:port] WebSocket connection
    const port = window.location.port ? `:${window.location.port}` : ':5173';
    const hostWithPort = trimmed.includes(':') ? trimmed : `${trimmed}${port}`;
    this.roomId = 'DIRECT';
    const ws = this.ensureWs(hostWithPort);
    if (!ws) {
      this.onConnectFailed?.('无法建立 WebSocket 连接');
      this.disconnect(false);
      return;
    }
    ws.addEventListener(
      'open',
      () => {
        ws.send(JSON.stringify({ type: 'hub_list' }));
      },
      { once: true }
    );
    ws.addEventListener(
      'message',
      (ev) => {
        try {
          const data = JSON.parse(String(ev.data)) as { type?: string; rooms?: Array<{ id: string }> };
          if (data.type === 'hub_rooms' && !this.isConnected && data.rooms && data.rooms.length > 0) {
            this.roomId = data.rooms[0].id;
            ws.send(JSON.stringify({ type: 'hub_join', roomId: this.roomId }));
          }
        } catch {
          // ignore
        }
      }
    );
    window.setTimeout(() => {
      if (!this.isConnected && this.role === 'client') {
        this.onConnectFailed?.(`连接 ${hostWithPort} 超时，请确认对方已创建房间`);
        this.disconnect(false);
      }
    }, 6000);
  }

  private async tryJoinPeerJs(roomId: string): Promise<void> {
    if (typeof window === 'undefined') return;
    try {
      const mod = await import('peerjs');
      const PeerCtor = mod.default;
      const peer = new PeerCtor();
      this.peerObj = peer as unknown as typeof this.peerObj;
      peer.on('open', () => {
        const conn = peer.connect(`acerally-${roomId.toLowerCase()}`);
        conn.on('open', () => {
          if (this.isConnected) {
            conn.close();
            return;
          }
          this.transport = 'peer';
          this.peerConn = conn;
          this.isConnected = true;
          this.startPingLoop();
          this.onPeerConnected?.();
        });
        conn.on('data', (data) => {
          if (this.transport === 'peer' && data) {
            this.handleIncomingNetMessage(data as NetMessage);
          }
        });
        conn.on('close', () => {
          if (this.transport === 'peer') this.handleRemoteDisconnect('对方已断开连接');
        });
      });
    } catch {
      // ignore
    }
  }

  sendMessage(msg: NetMessage): void {
    if (!this.isConnected) return;
    if (this.transport === 'tab') {
      this.discoveryCh?.postMessage({
        type: 'data',
        roomId: this.roomId,
        senderId: this.instanceId,
        payload: msg
      } satisfies TabBeacon);
    } else if (this.transport === 'ws' && this.ws && this.wsReady) {
      this.ws.send(JSON.stringify({ type: 'hub_relay', payload: msg }));
    } else if (this.transport === 'peer' && this.peerConn?.open) {
      this.peerConn.send(msg);
    }
  }

  private handleIncomingNetMessage(msg: NetMessage): void {
    if (msg.type === 'ping') {
      this.sendMessage({ type: 'pong', ts: msg.ts });
      return;
    }
    if (msg.type === 'pong') {
      this.pingMs = Math.max(0, Math.min(999, Math.round(performance.now() - msg.ts)));
      return;
    }
    this.onMessageReceived?.(msg);
  }

  private startPingLoop(): void {
    this.stopPingLoop();
    if (typeof window === 'undefined') return;
    this.pingInterval = window.setInterval(() => {
      if (this.isConnected) {
        this.sendMessage({ type: 'ping', ts: performance.now() });
      }
    }, 1000);
  }

  private stopPingLoop(): void {
    if (this.pingInterval !== null) {
      window.clearInterval(this.pingInterval);
      this.pingInterval = null;
    }
  }

  private stopBeacon(): void {
    if (this.beaconTimer !== null) {
      window.clearInterval(this.beaconTimer);
      this.beaconTimer = null;
    }
  }

  private handleRemoteDisconnect(reason: string): void {
    this.isConnected = false;
    this.stopPingLoop();
    this.transport = 'none';
    this.role = 'idle';
    this.onPeerDisconnected?.(reason);
  }

  disconnect(notify = false): void {
    const hadConn = this.isConnected;
    if (hadConn && this.transport === 'tab') {
      this.discoveryCh?.postMessage({
        type: 'leave',
        roomId: this.roomId,
        senderId: this.instanceId
      } satisfies TabBeacon);
    }
    if (this.ws && this.wsReady) {
      try {
        this.ws.send(JSON.stringify({ type: 'hub_leave' }));
      } catch {
        // ignore
      }
    }
    this.stopBeacon();
    this.stopPingLoop();
    if (this.peerConn) {
      try {
        this.peerConn.close();
      } catch {
        // ignore
      }
      this.peerConn = null;
    }
    if (this.peerObj) {
      try {
        this.peerObj.destroy();
      } catch {
        // ignore
      }
      this.peerObj = null;
    }
    this.isConnected = false;
    this.transport = 'none';
    this.role = 'idle';
    this.roomId = '';
    this.pingMs = 0;
    this.activePeerId = null;

    if (notify && hadConn) {
      this.onPeerDisconnected?.('已断开连接');
    }
    void this.activePeerId;
  }

  dispose(): void {
    this.disconnect(false);
    this.closeWs();
    if (this.roomPruneTimer !== null) {
      window.clearInterval(this.roomPruneTimer);
      this.roomPruneTimer = null;
    }
    this.discoveryCh?.close();
    this.discoveryCh = null;
  }
}

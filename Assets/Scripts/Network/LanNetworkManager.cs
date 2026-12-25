using System;
using System.Collections.Concurrent;
using System.IO;
using System.Net;
using System.Net.Sockets;
using System.Threading;
using AceRally.Core;
using UnityEngine;

namespace AceRally.Network
{
    /// <summary>
    /// Zero-dependency TCP (NoDelay) LAN transport with length-prefixed binary framing.
    /// Background thread reads complete frames into a ConcurrentQueue consumed on Unity main thread.
    /// </summary>
    public class LanNetworkManager : MonoBehaviour
    {
        public NetworkRole Role { get; private set; } = NetworkRole.OfflineAI;
        public bool IsConnected { get; private set; }
        public bool IsListening { get; private set; }
        public bool IsConnecting { get; private set; }
        public int PingMs { get; private set; }
        public string StatusText { get; private set; } = string.Empty;
        public int ActivePort { get; private set; } = CourtConstants.GameTcpPort;

        public event Action OnPeerConnected;
        public event Action<string> OnPeerDisconnected;
        public event Action<string> OnConnectFailed;
        public event Action<PacketType, BinaryReader> OnPacketReceived;

        private TcpListener _listener;
        private Thread _acceptThread;
        private TcpClient _peerClient;
        private NetworkStream _stream;
        private Thread _readThread;
        private Thread _connectThread;
        private readonly object _sendLock = new object();
        private volatile bool _shuttingDown;

        private readonly ConcurrentQueue<byte[]> _rxQueue = new ConcurrentQueue<byte[]>();
        private readonly ConcurrentQueue<Action> _mainThreadEvents = new ConcurrentQueue<Action>();
        private float _pingTimer;
        private bool _wasConnected;

        public void StartHost(int port = CourtConstants.GameTcpPort)
        {
            Disconnect(false);
            _shuttingDown = false;
            Role = NetworkRole.LanHost;
            ActivePort = port;
            StatusText = "正在等待好友加入...";

            try
            {
                _listener = new TcpListener(IPAddress.Any, port);
                _listener.Start(2);
                IsListening = true;

                _acceptThread = new Thread(AcceptLoop)
                {
                    IsBackground = true,
                    Name = "AceRally_HostAccept"
                };
                _acceptThread.Start();
            }
            catch (Exception ex)
            {
                StatusText = $"创建房间失败: {ex.Message}";
                Role = NetworkRole.OfflineAI;
                IsListening = false;
                OnConnectFailed?.Invoke(StatusText);
            }
        }

        public void ConnectToHost(string hostIp, int port = CourtConstants.GameTcpPort, float timeoutSeconds = 5.0f)
        {
            Disconnect(false);
            _shuttingDown = false;
            Role = NetworkRole.LanClient;
            ActivePort = port;
            IsConnecting = true;
            StatusText = $"正在连接 {hostIp}:{port} ...";

            string ipCopy = (hostIp ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(ipCopy)) ipCopy = "127.0.0.1";

            _connectThread = new Thread(() =>
            {
                TcpClient client = null;
                try
                {
                    client = new TcpClient { NoDelay = true };
                    var ar = client.BeginConnect(ipCopy, port, null, null);
                    bool ok = ar.AsyncWaitHandle.WaitOne(TimeSpan.FromSeconds(timeoutSeconds));
                    if (!ok || _shuttingDown)
                    {
                        client.Close();
                        if (!_shuttingDown)
                        {
                            _mainThreadEvents.Enqueue(() =>
                            {
                                IsConnecting = false;
                                Role = NetworkRole.OfflineAI;
                                StatusText = "连接超时，请检查 IP 与防火墙";
                                OnConnectFailed?.Invoke(StatusText);
                            });
                        }
                        return;
                    }
                    client.EndConnect(ar);
                    if (_shuttingDown)
                    {
                        client.Close();
                        return;
                    }

                    AttachPeer(client);
                }
                catch (Exception ex)
                {
                    try { client?.Close(); } catch { }
                    if (!_shuttingDown)
                    {
                        string msg = $"连接失败: {ex.Message}";
                        _mainThreadEvents.Enqueue(() =>
                        {
                            IsConnecting = false;
                            Role = NetworkRole.OfflineAI;
                            StatusText = msg;
                            OnConnectFailed?.Invoke(msg);
                        });
                    }
                }
            })
            {
                IsBackground = true,
                Name = "AceRally_ClientConnect"
            };
            _connectThread.Start();
        }

        private void AcceptLoop()
        {
            while (!_shuttingDown && _listener != null)
            {
                try
                {
                    var accepted = _listener.AcceptTcpClient();
                    if (_shuttingDown || IsConnected)
                    {
                        accepted.Close();
                        continue;
                    }
                    accepted.NoDelay = true;
                    AttachPeer(accepted);
                }
                catch
                {
                    if (_shuttingDown) break;
                }
            }
        }

        private void AttachPeer(TcpClient client)
        {
            _peerClient = client;
            _stream = client.GetStream();
            _wasConnected = true;
            IsConnected = true;
            IsConnecting = false;
            StatusText = "已连接";

            // Send Hello immediately.
            SendRaw(NetProtocol.EncodeHello(new HelloMessage
            {
                protocolVersion = CourtConstants.ProtocolVersion,
                playerName = Role == NetworkRole.LanHost ? "房主" : "挑战者"
            }));

            _mainThreadEvents.Enqueue(() =>
            {
                OnPeerConnected?.Invoke();
            });

            _readThread = new Thread(ReadLoop)
            {
                IsBackground = true,
                Name = $"AceRally_Read_{Role}"
            };
            _readThread.Start();
        }

        private void ReadLoop()
        {
            byte[] lenBuf = new byte[4];
            try
            {
                while (!_shuttingDown && _stream != null)
                {
                    if (!ReadExact(_stream, lenBuf, 4)) break;
                    int payloadLen = BitConverter.ToInt32(lenBuf, 0);
                    if (payloadLen <= 0 || payloadLen > CourtConstants.MaxPacketSize) break;

                    byte[] payload = new byte[payloadLen];
                    if (!ReadExact(_stream, payload, payloadLen)) break;

                    _rxQueue.Enqueue(payload);
                }
            }
            catch
            {
                // Socket closed or reset.
            }

            if (!_shuttingDown && _wasConnected)
            {
                _wasConnected = false;
                IsConnected = false;
                _mainThreadEvents.Enqueue(() =>
                {
                    StatusText = "对方已断开连接";
                    OnPeerDisconnected?.Invoke(StatusText);
                });
            }
        }

        private static bool ReadExact(NetworkStream stream, byte[] buffer, int count)
        {
            int offset = 0;
            while (offset < count)
            {
                int read = stream.Read(buffer, offset, count - offset);
                if (read <= 0) return false;
                offset += read;
            }
            return true;
        }

        public bool SendRaw(byte[] framedPacket)
        {
            if (framedPacket == null || _stream == null || !IsConnected) return false;
            try
            {
                lock (_sendLock)
                {
                    _stream.Write(framedPacket, 0, framedPacket.Length);
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        public void PollMessages()
        {
            while (_mainThreadEvents.TryDequeue(out var evt))
            {
                evt?.Invoke();
            }

            while (_rxQueue.TryDequeue(out var payload))
            {
                if (payload == null || payload.Length < 1) continue;
                using (var ms = new MemoryStream(payload))
                using (var br = new BinaryReader(ms))
                {
                    PacketType type = (PacketType)br.ReadByte();
                    if (type == PacketType.Ping)
                    {
                        long ticks = br.ReadInt64();
                        SendRaw(NetProtocol.EncodePong(ticks));
                        continue;
                    }
                    if (type == PacketType.Pong)
                    {
                        long sentTicks = br.ReadInt64();
                        double msDiff = (DateTime.UtcNow.Ticks - sentTicks) / 10000.0;
                        PingMs = Mathf.Clamp(Mathf.RoundToInt((float)msDiff), 0, 999);
                        continue;
                    }

                    OnPacketReceived?.Invoke(type, br);
                }
            }

            if (IsConnected)
            {
                _pingTimer += Time.unscaledDeltaTime;
                if (_pingTimer >= 1.0f)
                {
                    _pingTimer = 0f;
                    SendRaw(NetProtocol.EncodePing(DateTime.UtcNow.Ticks));
                }
            }
        }

        private void Update()
        {
            PollMessages();
        }

        public void Disconnect(bool notify = false)
        {
            bool hadConnection = IsConnected;
            _shuttingDown = true;
            _wasConnected = false;
            IsConnected = false;
            IsListening = false;
            IsConnecting = false;
            PingMs = 0;

            try { _stream?.Close(); } catch { }
            try { _peerClient?.Close(); } catch { }
            try { _listener?.Stop(); } catch { }
            _stream = null;
            _peerClient = null;
            _listener = null;
            _acceptThread = null;
            _readThread = null;
            _connectThread = null;

            while (_rxQueue.TryDequeue(out _)) { }
            while (_mainThreadEvents.TryDequeue(out _)) { }

            Role = NetworkRole.OfflineAI;
            StatusText = string.Empty;

            if (notify && hadConnection)
            {
                OnPeerDisconnected?.Invoke("已断开连接");
            }
        }

        private void OnDestroy()
        {
            Disconnect(false);
        }

        private void OnApplicationQuit()
        {
            Disconnect(false);
        }
    }
}

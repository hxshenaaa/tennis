using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Threading;
using AceRally.Core;
using UnityEngine;

namespace AceRally.Network
{
    /// <summary>
    /// Zero-dependency UDP LAN room discovery.
    /// Host broadcasts from an ephemeral port to global broadcast, subnet broadcasts, and 127.0.0.1
    /// (allowing two instances on the same PC to discover each other automatically).
    /// Client binds DiscoveryPort with ReuseAddress enabled.
    /// </summary>
    public class LanDiscovery : MonoBehaviour
    {
        public bool IsBroadcasting { get; private set; }
        public bool IsListening { get; private set; }

        private UdpClient _broadcastClient;
        private float _broadcastTimer;
        private int _broadcastPort = CourtConstants.GameTcpPort;
        private MatchFormat _broadcastFormat = MatchFormat.Tiebreak7;
        private string _broadcastRoomName = "Ace Rally 房间";

        private UdpClient _listenClient;
        private Thread _listenThread;
        private volatile bool _stopListening;
        private readonly ConcurrentQueue<DiscoveredRoomInfo> _incomingRooms = new ConcurrentQueue<DiscoveredRoomInfo>();
        private readonly List<DiscoveredRoomInfo> _rooms = new List<DiscoveredRoomInfo>();

        public IReadOnlyList<DiscoveredRoomInfo> DiscoveredRooms => _rooms;

        public void StartBroadcasting(int gamePort, MatchFormat format, string roomName)
        {
            StopBroadcasting();
            _broadcastPort = gamePort;
            _broadcastFormat = format;
            _broadcastRoomName = string.IsNullOrEmpty(roomName) ? "Ace Rally 房间" : roomName.Replace("|", " ");

            try
            {
                _broadcastClient = new UdpClient(0)
                {
                    EnableBroadcast = true
                };
                IsBroadcasting = true;
                _broadcastTimer = 0f; // Broadcast immediately on next Update.
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LanDiscovery] StartBroadcasting failed: {ex.Message}");
                IsBroadcasting = false;
            }
        }

        public void StopBroadcasting()
        {
            IsBroadcasting = false;
            if (_broadcastClient != null)
            {
                try { _broadcastClient.Close(); } catch { }
                _broadcastClient = null;
            }
        }

        public void StartListening()
        {
            StopListening();
            _rooms.Clear();
            _stopListening = false;

            try
            {
                var client = new UdpClient();
                client.Client.SetSocketOption(SocketOptionLevel.Socket, SocketOptionName.ReuseAddress, true);
                client.ExclusiveAddressUse = false;
                client.Client.Bind(new IPEndPoint(IPAddress.Any, CourtConstants.DiscoveryPort));
                client.EnableBroadcast = true;
                _listenClient = client;
                IsListening = true;

                _listenThread = new Thread(ListenLoop)
                {
                    IsBackground = true,
                    Name = "AceRally_LanDiscovery"
                };
                _listenThread.Start();
            }
            catch (Exception ex)
            {
                Debug.LogWarning($"[LanDiscovery] StartListening failed: {ex.Message}");
                IsListening = false;
            }
        }

        public void StopListening()
        {
            _stopListening = true;
            IsListening = false;
            if (_listenClient != null)
            {
                try { _listenClient.Close(); } catch { }
                _listenClient = null;
            }
            _listenThread = null;
            while (_incomingRooms.TryDequeue(out _)) { }
        }

        private void Update()
        {
            if (IsBroadcasting && _broadcastClient != null)
            {
                _broadcastTimer -= Time.unscaledDeltaTime;
                if (_broadcastTimer <= 0f)
                {
                    _broadcastTimer = CourtConstants.DiscoveryBroadcastInterval;
                    SendBeacon();
                }
            }

            float now = Time.unscaledTime;
            while (_incomingRooms.TryDequeue(out var room))
            {
                room.lastSeenTime = now;
                bool updated = false;
                for (int i = 0; i < _rooms.Count; i++)
                {
                    if (_rooms[i].hostIp == room.hostIp && _rooms[i].port == room.port)
                    {
                        _rooms[i].roomName = room.roomName;
                        _rooms[i].format = room.format;
                        _rooms[i].lastSeenTime = now;
                        updated = true;
                        break;
                    }
                }
                if (!updated)
                {
                    _rooms.Add(room);
                }
            }

            for (int i = _rooms.Count - 1; i >= 0; i--)
            {
                if (now - _rooms[i].lastSeenTime > CourtConstants.RoomExpireSeconds)
                {
                    _rooms.RemoveAt(i);
                }
            }
        }

        private void SendBeacon()
        {
            string msg = $"{CourtConstants.ProtocolMagic}|v{CourtConstants.ProtocolVersion}|{_broadcastPort}|{(int)_broadcastFormat}|{_broadcastRoomName}";
            byte[] data = Encoding.UTF8.GetBytes(msg);

            var targets = new HashSet<IPAddress>
            {
                IPAddress.Broadcast,
                IPAddress.Loopback
            };

            foreach (var bcast in GetSubnetBroadcastAddresses())
            {
                targets.Add(bcast);
            }

            foreach (var ip in targets)
            {
                try
                {
                    _broadcastClient?.Send(data, data.Length, new IPEndPoint(ip, CourtConstants.DiscoveryPort));
                }
                catch
                {
                    // Ignore unreachable interface broadcasts.
                }
            }
        }

        private void ListenLoop()
        {
            IPEndPoint remote = new IPEndPoint(IPAddress.Any, 0);
            while (!_stopListening && _listenClient != null)
            {
                try
                {
                    byte[] data = _listenClient.Receive(ref remote);
                    string text = Encoding.UTF8.GetString(data);
                    string[] parts = text.Split('|');
                    if (parts.Length >= 5 &&
                        parts[0] == CourtConstants.ProtocolMagic &&
                        parts[1] == $"v{CourtConstants.ProtocolVersion}" &&
                        int.TryParse(parts[2], out int port) &&
                        int.TryParse(parts[3], out int fmtInt))
                    {
                        _incomingRooms.Enqueue(new DiscoveredRoomInfo
                        {
                            hostIp = remote.Address.ToString(),
                            port = port,
                            format = (MatchFormat)fmtInt,
                            roomName = parts[4],
                            lastSeenTime = 0f
                        });
                    }
                }
                catch
                {
                    if (_stopListening) break;
                }
            }
        }

        public static List<string> GetLocalIPv4Addresses()
        {
            var preferred = new List<string>();
            var others = new List<string>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    var props = ni.GetIPProperties();
                    foreach (var ua in props.UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        string ip = ua.Address.ToString();
                        if (ip.StartsWith("169.254.")) continue;
                        if (ip.StartsWith("192.168.") || ip.StartsWith("10.") || Is172Private(ip))
                        {
                            if (!preferred.Contains(ip)) preferred.Add(ip);
                        }
                        else
                        {
                            if (!others.Contains(ip)) others.Add(ip);
                        }
                    }
                }
            }
            catch { }

            preferred.AddRange(others);
            if (preferred.Count == 0) preferred.Add("127.0.0.1");
            return preferred;
        }

        private static bool Is172Private(string ip)
        {
            if (!ip.StartsWith("172.")) return false;
            string[] parts = ip.Split('.');
            if (parts.Length < 2) return false;
            if (!int.TryParse(parts[1], out int second)) return false;
            return second >= 16 && second <= 31;
        }

        private static List<IPAddress> GetSubnetBroadcastAddresses()
        {
            var list = new List<IPAddress>();
            try
            {
                foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
                {
                    if (ni.OperationalStatus != OperationalStatus.Up) continue;
                    if (ni.NetworkInterfaceType == NetworkInterfaceType.Loopback) continue;
                    foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                    {
                        if (ua.Address.AddressFamily != AddressFamily.InterNetwork) continue;
                        if (ua.IPv4Mask == null) continue;
                        byte[] ipBytes = ua.Address.GetAddressBytes();
                        byte[] maskBytes = ua.IPv4Mask.GetAddressBytes();
                        if (ipBytes.Length != 4 || maskBytes.Length != 4) continue;
                        byte[] bcast = new byte[4];
                        for (int i = 0; i < 4; i++)
                        {
                            bcast[i] = (byte)(ipBytes[i] | (maskBytes[i] ^ 255));
                        }
                        list.Add(new IPAddress(bcast));
                    }
                }
            }
            catch { }
            return list;
        }

        private void OnDestroy()
        {
            StopBroadcasting();
            StopListening();
        }

        private void OnApplicationQuit()
        {
            StopBroadcasting();
            StopListening();
        }
    }
}

using System;
using System.IO;
using AceRally.Core;
using UnityEngine;

namespace AceRally.Network
{
    public enum PacketType : byte
    {
        Hello = 1,
        MatchStart = 2,
        ClientInput = 3,
        ClientSwipe = 4,
        StateSnapshot = 5,
        GameEvent = 6,
        RematchRequest = 7,
        Ping = 8,
        Pong = 9
    }

    public enum GameEventKind : byte
    {
        Hit = 1,
        Bounce = 2,
        NetHit = 3,
        PointEnd = 4,
        SwingAnim = 5
    }

    [Serializable]
    public struct HelloMessage
    {
        public int protocolVersion;
        public string playerName;
    }

    [Serializable]
    public struct MatchStartMessage
    {
        public MatchFormat format;
        public int initialServer;
        public string roomName;
    }

    [Serializable]
    public struct ClientInputMessage
    {
        public float posX;
        public float posZ;
        public float velX;
        public float velZ;
        public bool isCharging;
        public bool isServingToss;
        public bool isSliding;
    }

    [Serializable]
    public struct StateSnapshotMessage
    {
        public int tick;
        public MatchPhase phase;
        public float phaseTimer;
        public Vector3 p0Pos;
        public Vector3 p0Vel;
        public bool p0Charging;
        public bool p0Sliding;
        public Vector3 p1Pos;
        public Vector3 p1Vel;
        public bool p1Charging;
        public bool p1Sliding;
        public Vector3 ballPos;
        public Vector3 ballVel;
        public float ballTopspin;
        public bool ballActive;
        public int ballLastHitter;
        public MatchScoreState score;
        public int rallyHitCount;
    }

    [Serializable]
    public struct GameEventMessage
    {
        public GameEventKind kind;
        public int playerIndex;
        public Vector3 pos;
        public Vector3 vel;
        public float topspin;
        public float speedKmh;
        public float aimAngleDeg;
        public HitQuality quality;
        public ShotType shotType;
        public bool flag; // Bounce: isIn; NetHit: isCordClip; SwingAnim: isForehand
        public bool flag2; // SwingAnim: isServe
        public int winnerIndex;
        public PointEndReason reason;
        public string callout;
        public MatchScoreState score;
    }

    public static class NetProtocol
    {
        public static byte[] FramePacket(PacketType type, Action<BinaryWriter> writePayload)
        {
            using (var ms = new MemoryStream(128))
            using (var bw = new BinaryWriter(ms))
            {
                bw.Write(0); // Length placeholder
                bw.Write((byte)type);
                writePayload?.Invoke(bw);
                int totalPayloadLen = (int)ms.Length - 4;
                ms.Position = 0;
                bw.Write(totalPayloadLen);
                return ms.ToArray();
            }
        }

        public static byte[] EncodeHello(HelloMessage msg)
        {
            return FramePacket(PacketType.Hello, bw =>
            {
                bw.Write(msg.protocolVersion);
                bw.Write(msg.playerName ?? string.Empty);
            });
        }

        public static HelloMessage DecodeHello(BinaryReader br)
        {
            return new HelloMessage
            {
                protocolVersion = br.ReadInt32(),
                playerName = br.ReadString()
            };
        }

        public static byte[] EncodeMatchStart(MatchStartMessage msg)
        {
            return FramePacket(PacketType.MatchStart, bw =>
            {
                bw.Write((byte)msg.format);
                bw.Write((byte)msg.initialServer);
                bw.Write(msg.roomName ?? string.Empty);
            });
        }

        public static MatchStartMessage DecodeMatchStart(BinaryReader br)
        {
            return new MatchStartMessage
            {
                format = (MatchFormat)br.ReadByte(),
                initialServer = br.ReadByte(),
                roomName = br.ReadString()
            };
        }

        public static byte[] EncodeClientInput(ClientInputMessage msg)
        {
            return FramePacket(PacketType.ClientInput, bw =>
            {
                bw.Write(msg.posX);
                bw.Write(msg.posZ);
                bw.Write(msg.velX);
                bw.Write(msg.velZ);
                bw.Write(msg.isCharging);
                bw.Write(msg.isServingToss);
                bw.Write(msg.isSliding);
            });
        }

        public static ClientInputMessage DecodeClientInput(BinaryReader br)
        {
            return new ClientInputMessage
            {
                posX = br.ReadSingle(),
                posZ = br.ReadSingle(),
                velX = br.ReadSingle(),
                velZ = br.ReadSingle(),
                isCharging = br.ReadBoolean(),
                isServingToss = br.ReadBoolean(),
                isSliding = br.ReadBoolean()
            };
        }

        public static byte[] EncodeClientSwipe(SwipeShotCommand cmd)
        {
            return FramePacket(PacketType.ClientSwipe, bw =>
            {
                bw.Write(cmd.worldAimDirXZ.x);
                bw.Write(cmd.worldAimDirXZ.y);
                bw.Write(cmd.rawPower);
                bw.Write((byte)cmd.shotType);
                bw.Write(cmd.tossHeightNorm);
            });
        }

        public static SwipeShotCommand DecodeClientSwipe(BinaryReader br)
        {
            return new SwipeShotCommand
            {
                worldAimDirXZ = new Vector2(br.ReadSingle(), br.ReadSingle()),
                rawPower = br.ReadSingle(),
                shotType = (ShotType)br.ReadByte(),
                tossHeightNorm = br.ReadSingle()
            };
        }

        public static byte[] EncodeStateSnapshot(StateSnapshotMessage s)
        {
            return FramePacket(PacketType.StateSnapshot, bw =>
            {
                bw.Write(s.tick);
                bw.Write((byte)s.phase);
                bw.Write(s.phaseTimer);
                WriteVec3(bw, s.p0Pos);
                WriteVec3(bw, s.p0Vel);
                bw.Write(s.p0Charging);
                bw.Write(s.p0Sliding);
                WriteVec3(bw, s.p1Pos);
                WriteVec3(bw, s.p1Vel);
                bw.Write(s.p1Charging);
                bw.Write(s.p1Sliding);
                WriteVec3(bw, s.ballPos);
                WriteVec3(bw, s.ballVel);
                bw.Write(s.ballTopspin);
                bw.Write(s.ballActive);
                bw.Write((sbyte)s.ballLastHitter);
                WriteScore(bw, s.score);
                bw.Write(s.rallyHitCount);
            });
        }

        public static StateSnapshotMessage DecodeStateSnapshot(BinaryReader br)
        {
            return new StateSnapshotMessage
            {
                tick = br.ReadInt32(),
                phase = (MatchPhase)br.ReadByte(),
                phaseTimer = br.ReadSingle(),
                p0Pos = ReadVec3(br),
                p0Vel = ReadVec3(br),
                p0Charging = br.ReadBoolean(),
                p0Sliding = br.ReadBoolean(),
                p1Pos = ReadVec3(br),
                p1Vel = ReadVec3(br),
                p1Charging = br.ReadBoolean(),
                p1Sliding = br.ReadBoolean(),
                ballPos = ReadVec3(br),
                ballVel = ReadVec3(br),
                ballTopspin = br.ReadSingle(),
                ballActive = br.ReadBoolean(),
                ballLastHitter = br.ReadSByte(),
                score = ReadScore(br),
                rallyHitCount = br.ReadInt32()
            };
        }

        public static byte[] EncodeGameEvent(GameEventMessage e)
        {
            return FramePacket(PacketType.GameEvent, bw =>
            {
                bw.Write((byte)e.kind);
                bw.Write((sbyte)e.playerIndex);
                WriteVec3(bw, e.pos);
                WriteVec3(bw, e.vel);
                bw.Write(e.topspin);
                bw.Write(e.speedKmh);
                bw.Write(e.aimAngleDeg);
                bw.Write((byte)e.quality);
                bw.Write((byte)e.shotType);
                bw.Write(e.flag);
                bw.Write(e.flag2);
                bw.Write((sbyte)e.winnerIndex);
                bw.Write((byte)e.reason);
                bw.Write(e.callout ?? string.Empty);
                WriteScore(bw, e.score);
            });
        }

        public static GameEventMessage DecodeGameEvent(BinaryReader br)
        {
            return new GameEventMessage
            {
                kind = (GameEventKind)br.ReadByte(),
                playerIndex = br.ReadSByte(),
                pos = ReadVec3(br),
                vel = ReadVec3(br),
                topspin = br.ReadSingle(),
                speedKmh = br.ReadSingle(),
                aimAngleDeg = br.ReadSingle(),
                quality = (HitQuality)br.ReadByte(),
                shotType = (ShotType)br.ReadByte(),
                flag = br.ReadBoolean(),
                flag2 = br.ReadBoolean(),
                winnerIndex = br.ReadSByte(),
                reason = (PointEndReason)br.ReadByte(),
                callout = br.ReadString(),
                score = ReadScore(br)
            };
        }

        public static byte[] EncodeRematchRequest()
        {
            return FramePacket(PacketType.RematchRequest, null);
        }

        public static byte[] EncodePing(long timestampTicks)
        {
            return FramePacket(PacketType.Ping, bw => bw.Write(timestampTicks));
        }

        public static byte[] EncodePong(long timestampTicks)
        {
            return FramePacket(PacketType.Pong, bw => bw.Write(timestampTicks));
        }

        private static void WriteVec3(BinaryWriter bw, Vector3 v)
        {
            bw.Write(v.x);
            bw.Write(v.y);
            bw.Write(v.z);
        }

        private static Vector3 ReadVec3(BinaryReader br)
        {
            return new Vector3(br.ReadSingle(), br.ReadSingle(), br.ReadSingle());
        }

        private static void WriteScore(BinaryWriter bw, MatchScoreState s)
        {
            bw.Write((short)s.p0Points);
            bw.Write((short)s.p1Points);
            bw.Write((byte)s.p0Games);
            bw.Write((byte)s.p1Games);
            bw.Write((byte)s.serverIndex);
            bw.Write(s.isDeuceSide);
            bw.Write((byte)s.serveAttempt);
            bw.Write((byte)s.format);
            bw.Write((sbyte)s.winnerIndex);
        }

        private static MatchScoreState ReadScore(BinaryReader br)
        {
            return new MatchScoreState
            {
                p0Points = br.ReadInt16(),
                p1Points = br.ReadInt16(),
                p0Games = br.ReadByte(),
                p1Games = br.ReadByte(),
                serverIndex = br.ReadByte(),
                isDeuceSide = br.ReadBoolean(),
                serveAttempt = br.ReadByte(),
                format = (MatchFormat)br.ReadByte(),
                winnerIndex = br.ReadSByte()
            };
        }
    }
}

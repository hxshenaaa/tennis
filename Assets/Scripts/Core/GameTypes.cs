using System;
using UnityEngine;

namespace AceRally.Core
{
    public enum NetworkRole
    {
        OfflineAI = 0,
        LanHost = 1,
        LanClient = 2
    }

    public enum MatchFormat
    {
        Tiebreak7 = 0,
        StandardBestOf3Games = 1
    }

    public enum MatchPhase
    {
        ReadyOverlay = 0,
        WaitingForOpponent = 1,
        Countdown = 2,
        ServeReady = 3,
        ServeToss = 4,
        InRally = 5,
        PointOver = 6,
        MatchOver = 7
    }

    public enum ShotType
    {
        Drive = 0,
        Slice = 1,
        Lob = 2,
        Serve = 3,
        Smash = 4
    }

    public enum HitQuality
    {
        Early = 0,
        Perfect = 1,
        Late = 2
    }

    public enum PointEndReason
    {
        None = 0,
        WinnerDoubleBounce = 1,
        OutLong = 2,
        OutWide = 3,
        HitNet = 4,
        ServeFaultNet = 5,
        ServeFaultOut = 6,
        ServeDoubleFault = 7,
        ServeLet = 8,
        ServeAce = 9
    }

    [Serializable]
    public struct SwipeShotCommand
    {
        public Vector2 worldAimDirXZ;
        public float rawPower;
        public ShotType shotType;
        public float tossHeightNorm;
    }

    [Serializable]
    public struct ShotCalculationResult
    {
        public Vector3 launchVelocity;
        public float topspin;
        public HitQuality quality;
        public ShotType resolvedType;
        public float speedKmh;
        public float aimAngleDeg;
    }

    [Serializable]
    public struct BounceEventData
    {
        public Vector3 pos;
        public bool isIn;
        public int bounceCountOnSide;
        public int side; // -1 South (P0), +1 North (P1)
        public PointEndReason faultOrOutReason;
    }

    [Serializable]
    public struct ShotTelemetry
    {
        public bool hasData;
        public int hitterIndex;
        public float speedKmh;
        public float aimAngleDeg;
        public ShotType shotType;
        public HitQuality quality;
        public string verdict;
        public bool isOutOrFault;
    }

    [Serializable]
    public class DiscoveredRoomInfo
    {
        public string hostIp;
        public int port;
        public string roomName;
        public MatchFormat format;
        public float lastSeenTime;
    }

    [Serializable]
    public struct MatchScoreState
    {
        public int p0Points;
        public int p1Points;
        public int p0Games;
        public int p1Games;
        public int serverIndex;     // 0 or 1
        public bool isDeuceSide;    // true = right side of server (deuce court)
        public int serveAttempt;    // 1 or 2
        public MatchFormat format;
        public int winnerIndex;     // -1 = ongoing, 0 or 1 = winner

        public void Reset(MatchFormat matchFormat, int initialServer = 0)
        {
            p0Points = 0;
            p1Points = 0;
            p0Games = 0;
            p1Games = 0;
            serverIndex = initialServer;
            isDeuceSide = true;
            serveAttempt = 1;
            format = matchFormat;
            winnerIndex = -1;
        }

        public static string FormatStandardPoint(int own, int opp)
        {
            if (own >= 3 && opp >= 3)
            {
                if (own == opp) return "40";
                return own > opp ? "AD" : "40";
            }

            switch (own)
            {
                case 0: return "0";
                case 1: return "15";
                case 2: return "30";
                case 3: return "40";
                default: return "40";
            }
        }

        public string GetPointLabel(int playerIndex)
        {
            if (format == MatchFormat.Tiebreak7)
            {
                return (playerIndex == 0 ? p0Points : p1Points).ToString();
            }

            int own = playerIndex == 0 ? p0Points : p1Points;
            int opp = playerIndex == 0 ? p1Points : p0Points;
            return FormatStandardPoint(own, opp);
        }

        public bool IsMatchPointFor(int playerIndex)
        {
            if (winnerIndex >= 0) return false;
            int ownPts = playerIndex == 0 ? p0Points : p1Points;
            int oppPts = playerIndex == 0 ? p1Points : p0Points;

            if (format == MatchFormat.Tiebreak7)
            {
                return ownPts >= 6 && ownPts >= oppPts + 1;
            }

            int ownGames = playerIndex == 0 ? p0Games : p1Games;
            if (ownGames < 2) return false;
            return ownPts >= 3 && ownPts >= oppPts + 1;
        }
    }
}

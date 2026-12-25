using System;
using AceRally.Core;
using UnityEngine;

namespace AceRally.Physics
{
    /// <summary>
    /// Deterministic fixed-step tennis ball physics with continuous net & ground collision checks.
    /// Shared identically by live gameplay, AI trajectory prediction, and headless verification.
    /// </summary>
    public class BallPhysics : MonoBehaviour
    {
        public Vector3 Position { get; private set; } = new Vector3(0f, 1.5f, -11.5f);
        public Vector3 Velocity { get; private set; } = Vector3.zero;
        public float Topspin { get; private set; }
        public bool IsActive { get; private set; }
        public int LastHitterIndex { get; private set; } = -1;
        public bool HasCrossedNetSinceHit { get; private set; }
        public bool HasClippedNetCordSinceHit { get; private set; }
        public int BouncesSinceHit { get; private set; }
        public bool WasServeShot { get; private set; }
        public ShotType LastShotType { get; private set; } = ShotType.Drive;

        public event Action<Vector3> OnGroundBounce;
        public event Action<Vector3, bool> OnNetHit; // (hitPos, isCordClip)

        public void SetHeldState(Vector3 worldPos, int holderIndex)
        {
            Position = worldPos;
            Velocity = Vector3.zero;
            Topspin = 0f;
            IsActive = false;
            LastHitterIndex = holderIndex;
            HasCrossedNetSinceHit = false;
            HasClippedNetCordSinceHit = false;
            BouncesSinceHit = 0;
            WasServeShot = false;
        }

        public void ApplySnapshot(
            Vector3 pos,
            Vector3 vel,
            float topspin,
            bool isActive,
            int lastHitter)
        {
            Position = pos;
            Velocity = vel;
            Topspin = topspin;
            IsActive = isActive;
            LastHitterIndex = lastHitter;
        }

        public void Launch(Vector3 startPos, Vector3 velocity, float topspin, int hitterIndex, ShotType shotType)
        {
            Position = startPos;
            Velocity = velocity;
            Topspin = topspin;
            IsActive = true;
            LastHitterIndex = hitterIndex;
            HasCrossedNetSinceHit = false;
            HasClippedNetCordSinceHit = false;
            BouncesSinceHit = 0;
            WasServeShot = shotType == ShotType.Serve;
            LastShotType = shotType;
        }

        public void LaunchToss(Vector3 startPos, float upwardSpeed, int serverIndex)
        {
            Position = startPos;
            Velocity = new Vector3(0f, upwardSpeed, 0f);
            Topspin = 0f;
            IsActive = true;
            LastHitterIndex = serverIndex;
            HasCrossedNetSinceHit = false;
            HasClippedNetCordSinceHit = false;
            BouncesSinceHit = 0;
            WasServeShot = false;
        }

        public void StopBall()
        {
            Velocity = Vector3.zero;
            Topspin = 0f;
            IsActive = false;
        }

        public void StepSimulation(float dt)
        {
            if (!IsActive || dt <= 0f) return;

            const int substeps = 2;
            float subDt = dt / substeps;
            for (int i = 0; i < substeps; i++)
            {
                if (!IsActive) break;
                StepSingle(subDt);
            }
        }

        private void StepSingle(float dt)
        {
            Vector3 prevPos = Position;
            Vector3 vel = Velocity;

            // Forces: gravity + topspin/backspin Magnus + light quadratic air drag.
            float speed = vel.magnitude;
            Vector3 accel = new Vector3(
                0f,
                -CourtConstants.Gravity - Topspin * CourtConstants.TopspinMagnusAccel,
                0f);
            if (speed > 0.01f)
            {
                accel -= vel * (CourtConstants.AirDrag * speed);
            }

            vel += accel * dt;
            Vector3 nextPos = prevPos + vel * dt;

            // Continuous net plane crossing check (z = 0).
            if ((prevPos.z < 0f && nextPos.z >= 0f) || (prevPos.z > 0f && nextPos.z <= 0f))
            {
                float dz = nextPos.z - prevPos.z;
                float t = Mathf.Abs(dz) > 1e-6f ? Mathf.Clamp01(-prevPos.z / dz) : 0.5f;
                float xAtNet = Mathf.Lerp(prevPos.x, nextPos.x, t);
                float yAtNet = Mathf.Lerp(prevPos.y, nextPos.y, t);

                if (Mathf.Abs(xAtNet) <= CourtConstants.NetHalfWidth)
                {
                    float netHeight = GetNetHeightAtX(xAtNet);
                    Vector3 netHitPos = new Vector3(xAtNet, yAtNet, 0f);

                    if (yAtNet < netHeight - CourtConstants.NetCordTolerance)
                    {
                        // Solid net collision: deflect softly back onto hitter's side.
                        float backSign = prevPos.z >= 0f ? 1f : -1f;
                        Position = new Vector3(xAtNet, Mathf.Max(CourtConstants.BallRadius, yAtNet), backSign * 0.14f);
                        Velocity = new Vector3(vel.x * 0.35f, Mathf.Min(vel.y, 0.5f), -vel.z * 0.18f);
                        Topspin *= 0.2f;
                        OnNetHit?.Invoke(netHitPos, false);
                        return;
                    }
                    else if (yAtNet <= netHeight + CourtConstants.BallRadius)
                    {
                        // Net cord clip: slow down and pop upward, continues over net!
                        vel.z *= 0.62f;
                        vel.y = Mathf.Max(vel.y + 1.4f, 1.2f);
                        Topspin *= 0.6f;
                        HasClippedNetCordSinceHit = true;
                        HasCrossedNetSinceHit = true;
                        OnNetHit?.Invoke(netHitPos, true);
                    }
                    else
                    {
                        HasCrossedNetSinceHit = true;
                    }
                }
                else
                {
                    HasCrossedNetSinceHit = true;
                }
            }

            // Continuous ground bounce check (y = BallRadius).
            if (prevPos.y > CourtConstants.BallRadius && nextPos.y <= CourtConstants.BallRadius && vel.y < 0f)
            {
                float dy = nextPos.y - prevPos.y;
                float t = Mathf.Abs(dy) > 1e-6f ? Mathf.Clamp01((CourtConstants.BallRadius - prevPos.y) / dy) : 1f;
                Vector3 bouncePos = new Vector3(
                    Mathf.Lerp(prevPos.x, nextPos.x, t),
                    CourtConstants.BallRadius,
                    Mathf.Lerp(prevPos.z, nextPos.z, t));

                // Clay-court bounce restitution modulated by topspin/backspin.
                float spinKick = Mathf.Clamp(Topspin * 0.12f, -0.14f, 0.14f);
                float xzFactor = Mathf.Clamp(CourtConstants.ClayBaseFrictionXZ + spinKick, 0.56f, 0.94f);
                vel.x *= xzFactor;
                vel.z *= xzFactor;
                vel.y = Mathf.Abs(vel.y) * CourtConstants.BounceRestitutionY;
                Topspin *= 0.5f;

                Position = bouncePos;
                Velocity = vel;
                BouncesSinceHit++;
                OnGroundBounce?.Invoke(bouncePos);

                if (vel.y < 0.35f && vel.magnitude < 0.8f)
                {
                    StopBall();
                }
                return;
            }

            // Prevent sinking below court plane.
            if (nextPos.y < CourtConstants.BallRadius)
            {
                nextPos.y = CourtConstants.BallRadius;
                if (vel.y < 0f) vel.y = 0f;
                vel.x *= 0.92f;
                vel.z *= 0.92f;
                if (vel.magnitude < 0.6f)
                {
                    Position = nextPos;
                    StopBall();
                    return;
                }
            }

            // Outer courtyard walls stop dead balls cleanly.
            if (Mathf.Abs(nextPos.x) > CourtConstants.ArenaHalfWidth ||
                Mathf.Abs(nextPos.z) > CourtConstants.ArenaHalfLength)
            {
                nextPos.x = Mathf.Clamp(nextPos.x, -CourtConstants.ArenaHalfWidth, CourtConstants.ArenaHalfWidth);
                nextPos.z = Mathf.Clamp(nextPos.z, -CourtConstants.ArenaHalfLength, CourtConstants.ArenaHalfLength);
                Position = nextPos;
                Velocity = new Vector3(vel.x * -0.15f, vel.y * 0.4f, vel.z * -0.15f);
                if (Velocity.magnitude < 1.5f)
                {
                    StopBall();
                }
                return;
            }

            Position = nextPos;
            Velocity = vel;
        }

        public static float GetNetHeightAtX(float x)
        {
            float t = Mathf.Clamp01(Mathf.Abs(x) / CourtConstants.NetHalfWidth);
            return Mathf.Lerp(CourtConstants.NetCenterHeight, CourtConstants.NetPostHeight, t);
        }

        /// <summary>
        /// Pure simulation helper (used by AI, footwork assist, and headless tests).
        /// Returns landing position and whether ball hit net cleanly before landing.
        /// </summary>
        public static bool SimulateUntilFirstBounceOrNet(
            Vector3 startPos,
            Vector3 startVel,
            float topspin,
            out Vector3 endPos,
            out bool hitNet,
            out bool clippedNetCord,
            float maxTime = 4.0f)
        {
            Vector3 pos = startPos;
            Vector3 vel = startVel;
            float spin = topspin;
            hitNet = false;
            clippedNetCord = false;
            endPos = startPos;

            float dt = 0.01f;
            int steps = Mathf.CeilToInt(maxTime / dt);
            for (int i = 0; i < steps; i++)
            {
                Vector3 prevPos = pos;
                float speed = vel.magnitude;
                Vector3 accel = new Vector3(
                    0f,
                    -CourtConstants.Gravity - spin * CourtConstants.TopspinMagnusAccel,
                    0f);
                if (speed > 0.01f) accel -= vel * (CourtConstants.AirDrag * speed);
                vel += accel * dt;
                Vector3 nextPos = prevPos + vel * dt;

                if ((prevPos.z < 0f && nextPos.z >= 0f) || (prevPos.z > 0f && nextPos.z <= 0f))
                {
                    float dz = nextPos.z - prevPos.z;
                    float t = Mathf.Abs(dz) > 1e-6f ? Mathf.Clamp01(-prevPos.z / dz) : 0.5f;
                    float xAtNet = Mathf.Lerp(prevPos.x, nextPos.x, t);
                    float yAtNet = Mathf.Lerp(prevPos.y, nextPos.y, t);
                    if (Mathf.Abs(xAtNet) <= CourtConstants.NetHalfWidth)
                    {
                        float nh = GetNetHeightAtX(xAtNet);
                        if (yAtNet < nh - CourtConstants.NetCordTolerance)
                        {
                            hitNet = true;
                            endPos = new Vector3(xAtNet, yAtNet, 0f);
                            return true;
                        }
                        if (yAtNet <= nh + CourtConstants.BallRadius)
                        {
                            vel.z *= 0.62f;
                            vel.y = Mathf.Max(vel.y + 1.4f, 1.2f);
                            spin *= 0.6f;
                            clippedNetCord = true;
                        }
                    }
                }

                if (prevPos.y > CourtConstants.BallRadius && nextPos.y <= CourtConstants.BallRadius && vel.y < 0f)
                {
                    float dy = nextPos.y - prevPos.y;
                    float t = Mathf.Abs(dy) > 1e-6f ? Mathf.Clamp01((CourtConstants.BallRadius - prevPos.y) / dy) : 1f;
                    endPos = new Vector3(
                        Mathf.Lerp(prevPos.x, nextPos.x, t),
                        CourtConstants.BallRadius,
                        Mathf.Lerp(prevPos.z, nextPos.z, t));
                    return true;
                }

                pos = nextPos;
            }

            endPos = pos;
            return false;
        }

        public Vector3 PredictInterceptOnSide(float sideSign, float preferredZ)
        {
            if (!IsActive) return new Vector3(0f, 0f, preferredZ);

            Vector3 pos = Position;
            Vector3 vel = Velocity;
            float spin = Topspin;
            float dt = 0.02f;
            Vector3 best = new Vector3(Mathf.Clamp(pos.x, -CourtConstants.SinglesHalfWidth, CourtConstants.SinglesHalfWidth), 0f, preferredZ);
            bool foundBounce = false;

            for (int i = 0; i < 120; i++)
            {
                Vector3 prevPos = pos;
                float speed = vel.magnitude;
                Vector3 accel = new Vector3(0f, -CourtConstants.Gravity - spin * CourtConstants.TopspinMagnusAccel, 0f);
                if (speed > 0.01f) accel -= vel * (CourtConstants.AirDrag * speed);
                vel += accel * dt;
                pos += vel * dt;

                if (prevPos.y > CourtConstants.BallRadius && pos.y <= CourtConstants.BallRadius && vel.y < 0f)
                {
                    float xzFactor = Mathf.Clamp(CourtConstants.ClayBaseFrictionXZ + Mathf.Clamp(spin * 0.12f, -0.14f, 0.14f), 0.56f, 0.94f);
                    vel.x *= xzFactor;
                    vel.z *= xzFactor;
                    vel.y = Mathf.Abs(vel.y) * CourtConstants.BounceRestitutionY;
                    spin *= 0.5f;
                    pos.y = CourtConstants.BallRadius;

                    if (pos.z * sideSign > 0.2f && !foundBounce)
                    {
                        foundBounce = true;
                        best = new Vector3(pos.x, 0f, pos.z + Mathf.Sign(vel.z) * 1.1f);
                    }
                }

                // Target position around preferred baseline depth after crossing onto our side.
                if (pos.z * sideSign > 0.5f && Mathf.Abs(pos.z) >= Mathf.Abs(preferredZ) - 1.2f && vel.z * sideSign > 0f)
                {
                    best = new Vector3(pos.x, 0f, pos.z);
                    break;
                }
            }

            best.x = Mathf.Clamp(best.x, CourtConstants.PlayerMinX + 0.5f, CourtConstants.PlayerMaxX - 0.5f);
            float minZ = sideSign * CourtConstants.PlayerMinZFromNet;
            float maxZ = sideSign * (CourtConstants.PlayerMaxZFromNet - 0.6f);
            best.z = sideSign > 0f ? Mathf.Clamp(best.z, minZ, maxZ) : Mathf.Clamp(best.z, maxZ, minZ);
            return best;
        }
    }
}

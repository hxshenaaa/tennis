using AceRally.Core;
using UnityEngine;

namespace AceRally.Physics
{
    /// <summary>
    /// Scheme A: 1-to-1 mouse cursor ground aiming ("point where you want to hit") and
    /// physically honest ballistic calculation. Never clamps shots inside sidelines or
    /// baselines: aiming wide flies OUT WIDE, overcharging flies OUT LONG, undercharging hits NET.
    /// </summary>
    public static class SwipeShotCalculator
    {
        public static Vector2 ComputeGroundAimDirection(
            Camera cam,
            Vector3 originPos,
            Vector2 mouseScreenPos,
            float playerForwardZSign,
            out Vector3 groundTargetPoint)
        {
            float fwdSign = playerForwardZSign >= 0f ? 1f : -1f;
            groundTargetPoint = new Vector3(originPos.x, 0.02f, fwdSign * 6.0f);

            if (cam == null)
            {
                Vector3 fallbackDelta = new Vector3(groundTargetPoint.x - originPos.x, 0f, groundTargetPoint.z - originPos.z);
                if (fallbackDelta.sqrMagnitude < 1e-5f) return new Vector2(0f, fwdSign);
                return new Vector2(fallbackDelta.x, fallbackDelta.z).normalized;
            }

            Ray ray = cam.ScreenPointToRay(mouseScreenPos);
            Plane groundPlane = new Plane(Vector3.up, Vector3.zero);

            if (groundPlane.Raycast(ray, out float enter) && enter > 0.01f && enter <= 120f)
            {
                groundTargetPoint = ray.GetPoint(enter);
            }
            else
            {
                // Horizon-safe fallback: intersect a far vertical plane in front of the player
                // so horizontal aim never flips or snaps unexpectedly when pointing above the horizon.
                Plane farPlane = new Plane(new Vector3(0f, 0f, -fwdSign), new Vector3(0f, 0f, fwdSign * 30f));
                if (farPlane.Raycast(ray, out float farEnter) && farEnter > 0.01f)
                {
                    Vector3 farHit = ray.GetPoint(farEnter);
                    groundTargetPoint = new Vector3(Mathf.Clamp(farHit.x, -45f, 45f), 0f, farHit.z);
                }
                else
                {
                    Vector3 camRayXZ = new Vector3(ray.direction.x, 0f, ray.direction.z);
                    if (camRayXZ.sqrMagnitude < 1e-5f) camRayXZ = new Vector3(0f, 0f, fwdSign);
                    camRayXZ.Normalize();
                    groundTargetPoint = new Vector3(originPos.x, 0f, originPos.z) + camRayXZ * 24f;
                }
            }

            Vector2 delta = new Vector2(groundTargetPoint.x - originPos.x, groundTargetPoint.z - originPos.z);
            if (delta.sqrMagnitude < 0.01f)
            {
                return new Vector2(0f, fwdSign);
            }

            groundTargetPoint.y = 0.02f;
            return delta.normalized;
        }

        public static ShotCalculationResult CalculateShot(
            Vector3 contactPos,
            Vector3 playerPos,
            float forwardZSign,
            Vector2 worldAimDirXZ,
            float rawPower,
            ShotType requestedType,
            bool isServe,
            float tossHeightNorm = 0.5f)
        {
            float power = Mathf.Clamp(rawPower, 0.08f, 1.35f);
            float fwdSign = forwardZSign >= 0f ? 1f : -1f;
            Vector2 aim = worldAimDirXZ.sqrMagnitude > 1e-5f
                ? worldAimDirXZ.normalized
                : new Vector2(0f, fwdSign);

            // Relative aim angle for telemetry: positive = screen right (+X for P0, -X for P1).
            float screenRightSign = fwdSign;
            float aimAngleDeg = Mathf.Atan2(aim.x * screenRightSign, aim.y * fwdSign) * Mathf.Rad2Deg;

            // Backward aim guard: produces a weak mishit rather than launching behind the stadium.
            float forwardDot = aim.y * fwdSign;
            if (forwardDot < 0.08f)
            {
                Vector2 mishitAim = new Vector2(aim.x * 0.6f, fwdSign * 0.25f).normalized;
                Vector3 mishitVel = new Vector3(mishitAim.x * 4.5f, 1.6f, mishitAim.y * 4.5f);
                return new ShotCalculationResult
                {
                    launchVelocity = mishitVel,
                    topspin = -0.2f,
                    quality = HitQuality.Late,
                    resolvedType = isServe ? ShotType.Serve : ShotType.Drive,
                    speedKmh = mishitVel.magnitude * 3.6f,
                    aimAngleDeg = aimAngleDeg
                };
            }

            HitQuality quality = EvaluateHitQuality(contactPos, playerPos, isServe, tossHeightNorm);

            ShotType resolved = isServe ? ShotType.Serve : requestedType;
            if (!isServe && contactPos.y > 1.85f && power > 0.50f && requestedType == ShotType.Drive)
            {
                resolved = ShotType.Smash;
            }

            // Subtle authentic timing scatter (never overrides the player's intentional aim direction).
            float scatterDeg = 0f;
            if (!isServe)
            {
                if (quality == HitQuality.Early) scatterDeg = -1.6f * screenRightSign;
                else if (quality == HitQuality.Late) scatterDeg = 1.6f * screenRightSign;
            }
            if (Mathf.Abs(scatterDeg) > 0.01f)
            {
                float rad = scatterDeg * Mathf.Deg2Rad;
                float cs = Mathf.Cos(rad);
                float sn = Mathf.Sin(rad);
                aim = new Vector2(aim.x * cs - aim.y * sn, aim.x * sn + aim.y * cs).normalized;
            }

            float vh;
            float vy;
            float topspin;

            switch (resolved)
            {
                case ShotType.Serve:
                    vh = 13.0f + 15.0f * power;
                    vy = 2.5f + 0.8f * power + (Mathf.Clamp01(tossHeightNorm) - 0.5f) * 0.4f;
                    topspin = 0.25f + 0.65f * Mathf.Clamp01(power);
                    if (tossHeightNorm >= 0.90f)
                    {
                        // Apex Sweet-Spot Serve: extra head speed + heavy topspin dip inside 6.40m box.
                        vh *= 1.11f;
                        vy = 2.4f + 0.72f * power;
                        topspin += 0.48f;
                    }
                    if (requestedType == ShotType.Slice)
                    {
                        // Spin/slice serve: slightly slower, dips safer with side/back comfort.
                        vh *= 0.90f;
                        vy += 0.35f;
                        topspin = Mathf.Max(topspin, 0.55f + 0.45f * Mathf.Clamp01(power));
                    }
                    else if (quality == HitQuality.Perfect)
                    {
                        topspin += 0.12f;
                    }
                    break;

                case ShotType.Slice:
                    float distFactor = Mathf.InverseLerp(8.5f, 3.0f, Mathf.Abs(contactPos.z));
                    float dropBlend = Mathf.Clamp01(Mathf.InverseLerp(0.48f, 0.20f, power)) * (0.35f + 0.65f * distFactor);
                    vh = Mathf.Lerp(9.2f + 15.2f * power, 7.6f + 6.5f * power, dropBlend);
                    vy = Mathf.Lerp(4.6f + 1.45f * power, 3.9f + 1.1f * power, dropBlend) - (contactPos.y - 1.0f) * 1.2f;
                    topspin = Mathf.Lerp(-0.78f, -1.18f, dropBlend);
                    break;

                case ShotType.Lob:
                    vh = 7.5f + 12.5f * power;
                    vy = 9.2f + 3.2f * power - Mathf.Clamp(contactPos.y - 1.0f, -0.4f, 1.0f) * 0.5f;
                    topspin = 0.25f;
                    break;

                case ShotType.Smash:
                    vh = 15.0f + 20.0f * power;
                    vy = 3.5f + 1.0f * power - (contactPos.y - 1.0f) * 2.0f;
                    topspin = Mathf.Lerp(0.35f, 1.10f, Mathf.Clamp01(power));
                    break;

                default: // Drive
                    vh = 11.0f + 21.0f * power;
                    vy = 5.4f + 1.85f * power - (contactPos.y - 1.0f) * 1.6f;
                    topspin = Mathf.Lerp(0.15f, 1.05f, Mathf.Clamp01(power));
                    if (quality == HitQuality.Perfect)
                    {
                        topspin += 0.18f;
                    }
                    else
                    {
                        topspin = Mathf.Max(0.05f, topspin - 0.10f);
                    }
                    break;
            }

            Vector3 vel = new Vector3(aim.x * vh, vy, aim.y * vh);
            return new ShotCalculationResult
            {
                launchVelocity = vel,
                topspin = topspin,
                quality = quality,
                resolvedType = resolved,
                speedKmh = vel.magnitude * 3.6f,
                aimAngleDeg = aimAngleDeg
            };
        }

        public static HitQuality EvaluateHitQuality(
            Vector3 contactPos,
            Vector3 playerPos,
            bool isServe,
            float tossHeightNorm)
        {
            if (isServe)
            {
                if (tossHeightNorm >= 0.35f && tossHeightNorm <= 1.0f) return HitQuality.Perfect;
                return tossHeightNorm < 0.35f ? HitQuality.Early : HitQuality.Late;
            }

            float horizDist = Vector2.Distance(
                new Vector2(contactPos.x, contactPos.z),
                new Vector2(playerPos.x, playerPos.z));
            bool goodHeight = contactPos.y >= 0.65f && contactPos.y <= 1.75f;
            if (horizDist <= 1.55f && goodHeight)
            {
                return HitQuality.Perfect;
            }
            return horizDist > 2.05f ? HitQuality.Late : HitQuality.Early;
        }
    }
}

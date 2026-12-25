using System;
using AceRally.Core;
using AceRally.Physics;
using AceRally.Visuals;
using UnityEngine;

namespace AceRally.Gameplay
{
    /// <summary>
    /// Full-depth manual WASD / Arrow movement controller for both P0 (South, +Z forward)
    /// and P1 (North, -Z forward). Auto-footwork assist is OFF by default so manual depth
    /// positioning (net rush vs deep defense) feels crisp and authentic.
    /// </summary>
    public class TennisPlayerController : MonoBehaviour
    {
        public int PlayerIndex { get; private set; }
        public float SideSign => PlayerIndex == 0 ? -1f : 1f;       // -1 South, +1 North
        public float ForwardZSign => PlayerIndex == 0 ? 1f : -1f;   // +1 attacks North, -1 attacks South
        public Vector3 Position { get; private set; }
        public Vector3 Velocity { get; private set; }
        public bool IsCharging { get; set; }
        public bool IsServingTossPose { get; set; }
        public ShotType ChargeShotType { get; set; } = ShotType.Drive;
        public float ChargePowerNorm { get; set; }
        public bool AutoFootworkEnabled { get; set; } = false; // Primary manual WASD!
        public bool IsRemoteControlled { get; set; }
        public bool UseVirtualMove { get; set; }
        public Vector2 VirtualMoveWASD { get; set; }
        public bool VirtualSlideRequested { get; set; }
        public bool IsSliding => _slideTimer > 0f || _remoteSliding;
        public bool IsSlideRecovering => _slideRecoveryTimer > 0f;
        public float SlideCooldownRemaining => Mathf.Max(0f, _slideCooldownTimer);
        public bool IsRemoteSliding => _remoteSliding;
        public StylizedCharacterVisual Visual { get; private set; }

        public event Action<Vector3> OnSlideStarted;

        private Vector3 _targetRemotePos;
        private Vector3 _targetRemoteVel;
        private bool _remoteInitialized;
        private bool _remoteSliding;
        private bool _isCelebrating;
        private float _slideTimer;
        private float _slideRecoveryTimer;
        private float _slideCooldownTimer;
        private Vector3 _slideDir = Vector3.right;

        public void Initialize(int playerIndex, StylizedCharacterVisual visual)
        {
            PlayerIndex = playerIndex;
            Visual = visual;
            ResetToBaseline();
        }

        public void ResetToBaseline()
        {
            Position = new Vector3(0f, 0f, SideSign * CourtConstants.PlayerBaselineZ);
            Velocity = Vector3.zero;
            _targetRemotePos = Position;
            _targetRemoteVel = Vector3.zero;
            _remoteInitialized = true;
            IsCharging = false;
            _isCelebrating = false;
            _remoteSliding = false;
            _slideTimer = 0f;
            _slideRecoveryTimer = 0f;
            _slideCooldownTimer = 0f;
            VirtualSlideRequested = false;
            transform.position = Position;
            Visual?.SetWorldPose(Position, ForwardZSign, Velocity, false, false, false);
        }

        public void PlaceAt(Vector3 pos)
        {
            Position = ClampCourtPosition(pos, SideSign);
            Velocity = Vector3.zero;
            _targetRemotePos = Position;
            _targetRemoteVel = Vector3.zero;
            _remoteInitialized = true;
            _remoteSliding = false;
            _slideTimer = 0f;
            _slideRecoveryTimer = 0f;
            _slideCooldownTimer = 0f;
            VirtualSlideRequested = false;
            transform.position = Position;
        }

        public void SetCelebrating(bool celebrating)
        {
            _isCelebrating = celebrating;
        }

        public void ApplyRemoteTarget(Vector3 pos, Vector3 vel, bool charging, bool sliding = false)
        {
            if (!_remoteInitialized)
            {
                PlaceAt(pos);
            }
            bool wasSliding = _remoteSliding;
            _targetRemotePos = pos;
            _targetRemoteVel = vel;
            IsCharging = charging;
            _remoteSliding = sliding;
            if (sliding && !wasSliding)
            {
                OnSlideStarted?.Invoke(pos);
            }
        }

        public void TriggerSwingVisual(bool isForehand, bool isServe, ShotType shotType, float powerNorm = 0.7f)
        {
            Visual?.TriggerSwing(isForehand, isServe, shotType, powerNorm);
        }

        public void UpdateLocalMovement(
            float dt,
            Camera cam,
            BallPhysics ball,
            bool isServeReadyAsServer,
            bool isDeuceSide,
            bool canMoveInPhase,
            bool ballIncomingToMe)
        {
            if (_slideCooldownTimer > 0f) _slideCooldownTimer -= dt;
            if (_slideRecoveryTimer > 0f) _slideRecoveryTimer -= dt;

            if (!canMoveInPhase)
            {
                _slideTimer = 0f;
                _slideRecoveryTimer = 0f;
                VirtualSlideRequested = false;
                Velocity = Vector3.MoveTowards(Velocity, Vector3.zero, CourtConstants.PlayerDeceleration * dt);
                UpdateVisual(dt, ball, false);
                return;
            }

            Vector2 manualInput;
            if (UseVirtualMove)
            {
                manualInput = VirtualMoveWASD;
            }
            else
            {
                float moveH = 0f;
                float moveV = 0f;
                if (UnityEngine.Input.GetKey(KeyCode.A) || UnityEngine.Input.GetKey(KeyCode.LeftArrow)) moveH -= 1f;
                if (UnityEngine.Input.GetKey(KeyCode.D) || UnityEngine.Input.GetKey(KeyCode.RightArrow)) moveH += 1f;
                if (UnityEngine.Input.GetKey(KeyCode.W) || UnityEngine.Input.GetKey(KeyCode.UpArrow)) moveV += 1f;
                if (UnityEngine.Input.GetKey(KeyCode.S) || UnityEngine.Input.GetKey(KeyCode.DownArrow)) moveV -= 1f;
                manualInput = new Vector2(moveH, moveV);
            }
            if (manualInput.sqrMagnitude > 1f) manualInput.Normalize();

            Vector3 desiredVel = Vector3.zero;

            if (isServeReadyAsServer)
            {
                _slideTimer = 0f;
                VirtualSlideRequested = false;
                // Allow lateral A/D positioning within legal serving half behind baseline.
                float screenRightX = ForwardZSign >= 0f ? 1f : -1f;
                desiredVel = new Vector3(manualInput.x * screenRightX * (CourtConstants.PlayerMoveSpeed * 0.72f), 0f, 0f);
                float nextVelX = Mathf.MoveTowards(Velocity.x, desiredVel.x, CourtConstants.PlayerAcceleration * dt);
                Velocity = new Vector3(nextVelX, 0f, 0f);

                Vector3 nextPos = Position + Velocity * dt;
                nextPos = ClampServePosition(nextPos, PlayerIndex, isDeuceSide);
                Position = nextPos;
                transform.position = Position;
                UpdateVisual(dt, ball, false);
                return;
            }

            // Space: Clay Slide Lunge during active rally when off cooldown.
            bool slideRequested = VirtualSlideRequested || (!UseVirtualMove && UnityEngine.Input.GetKeyDown(KeyCode.Space));
            VirtualSlideRequested = false;
            if (slideRequested && !IsServingTossPose && ball != null && ball.IsActive &&
                _slideTimer <= 0f && _slideRecoveryTimer <= 0f && _slideCooldownTimer <= 0f)
            {
                Vector3 slideDir = Vector3.zero;
                if (manualInput.sqrMagnitude > 0.01f)
                {
                    Vector3 sFwd = cam != null ? cam.transform.forward : new Vector3(0f, 0f, ForwardZSign);
                    sFwd.y = 0f;
                    if (sFwd.sqrMagnitude < 1e-4f) sFwd = new Vector3(0f, 0f, ForwardZSign);
                    sFwd.Normalize();

                    Vector3 sRight = cam != null ? cam.transform.right : new Vector3(ForwardZSign, 0f, 0f);
                    sRight.y = 0f;
                    if (sRight.sqrMagnitude < 1e-4f) sRight = new Vector3(ForwardZSign, 0f, 0f);
                    sRight.Normalize();

                    slideDir = sRight * manualInput.x + sFwd * manualInput.y;
                }
                else if (ball != null && ball.IsActive)
                {
                    Vector3 intercept = ball.PredictInterceptOnSide(SideSign, Position.z);
                    slideDir = new Vector3(intercept.x - Position.x, 0f, intercept.z - Position.z);
                }
                if (slideDir.sqrMagnitude < 1e-4f) slideDir = new Vector3(0f, 0f, ForwardZSign);
                _slideDir = slideDir.normalized;
                _slideTimer = CourtConstants.SlideDuration;
                _slideCooldownTimer = CourtConstants.SlideCooldown;
                Velocity = _slideDir * CourtConstants.SlideInitialSpeed;
                OnSlideStarted?.Invoke(Position);
            }

            if (_slideTimer > 0f)
            {
                _slideTimer -= dt;
                float u = 1f - Mathf.Clamp01(_slideTimer / CourtConstants.SlideDuration);
                float slideSpd = Mathf.Lerp(CourtConstants.SlideInitialSpeed, CourtConstants.SlideEndSpeed, u);
                Velocity = _slideDir * slideSpd;
                Position = ClampCourtPosition(Position + Velocity * dt, SideSign);
                transform.position = Position;
                if (_slideTimer <= 0f)
                {
                    _slideTimer = 0f;
                    _slideRecoveryTimer = CourtConstants.SlideRecoveryDuration;
                }
                bool slideHittable = ball != null && IsBallInReach(ball.Position, Position, CourtConstants.SlideReachBonus);
                UpdateVisual(dt, ball, slideHittable);
                return;
            }

            if (manualInput.sqrMagnitude > 0.01f)
            {
                // Camera-relative full-depth movement so both Host (+Z) and Client (-Z) feel 1:1.
                Vector3 camFwd = cam != null ? cam.transform.forward : new Vector3(0f, 0f, ForwardZSign);
                camFwd.y = 0f;
                if (camFwd.sqrMagnitude < 1e-4f) camFwd = new Vector3(0f, 0f, ForwardZSign);
                camFwd.Normalize();

                Vector3 camRight = cam != null ? cam.transform.right : new Vector3(ForwardZSign, 0f, 0f);
                camRight.y = 0f;
                if (camRight.sqrMagnitude < 1e-4f) camRight = new Vector3(ForwardZSign, 0f, 0f);
                camRight.Normalize();

                Vector3 dirWorld = camRight * manualInput.x + camFwd * manualInput.y;
                if (dirWorld.sqrMagnitude > 1e-4f) dirWorld.Normalize();
                float maxSpd = CourtConstants.PlayerMoveSpeed * (IsCharging ? CourtConstants.PlayerChargeMoveMultiplier : 1f);
                desiredVel = dirWorld * maxSpd;
            }
            else if (AutoFootworkEnabled && ball != null && ball.IsActive && ballIncomingToMe)
            {
                Vector3 intercept = ball.PredictInterceptOnSide(SideSign, SideSign * CourtConstants.PlayerBaselineZ);
                Vector3 toTarget = new Vector3(intercept.x - Position.x, 0f, intercept.z - Position.z);
                if (toTarget.magnitude > 0.25f)
                {
                    float spd = CourtConstants.AutoAssistMoveSpeed * (IsCharging ? CourtConstants.PlayerChargeMoveMultiplier : 1f);
                    desiredVel = toTarget.normalized * spd;
                }
            }

            if (_slideRecoveryTimer > 0f)
            {
                desiredVel *= 0.45f;
            }

            float accel = desiredVel.sqrMagnitude > 0.01f ? CourtConstants.PlayerAcceleration : CourtConstants.PlayerDeceleration;
            Velocity = Vector3.MoveTowards(Velocity, desiredVel, accel * dt);
            Position = ClampCourtPosition(Position + Velocity * dt, SideSign);
            transform.position = Position;

            bool hittable = ball != null && IsBallInReach(ball.Position, Position, IsSliding ? CourtConstants.SlideReachBonus : 0f);
            UpdateVisual(dt, ball, hittable);
        }

        public void UpdateRemoteSmoothing(float dt, BallPhysics ball)
        {
            Position = Vector3.Lerp(Position, _targetRemotePos, 1f - Mathf.Exp(-18f * dt));
            Velocity = Vector3.Lerp(Velocity, _targetRemoteVel, 1f - Mathf.Exp(-16f * dt));
            transform.position = Position;
            UpdateVisual(dt, ball, false);
        }

        public void UpdateAIMovement(float dt, Vector3 targetPos, float speedCap, BallPhysics ball)
        {
            Vector3 clampedTarget = ClampCourtPosition(targetPos, SideSign);
            Vector3 delta = new Vector3(clampedTarget.x - Position.x, 0f, clampedTarget.z - Position.z);
            Vector3 desiredVel = Vector3.zero;
            if (delta.magnitude > 0.12f)
            {
                desiredVel = delta.normalized * Mathf.Min(speedCap, delta.magnitude * 6f);
            }
            Velocity = Vector3.MoveTowards(Velocity, desiredVel, CourtConstants.PlayerAcceleration * dt);
            Position = ClampCourtPosition(Position + Velocity * dt, SideSign);
            transform.position = Position;
            UpdateVisual(dt, ball, false);
        }

        private void UpdateVisual(float dt, BallPhysics ball, bool showReachHighlight)
        {
            Vector3 bPos = ball != null ? ball.Position : (Position + new Vector3(0f, 1.2f, ForwardZSign * 8f));
            bool bActive = ball != null && ball.IsActive;
            float rightX = ForwardZSign >= 0f ? 1f : -1f;
            bool preferFH = (bPos.x - Position.x) * rightX >= -0.15f;
            Visual?.SetWorldPose(
                Position,
                ForwardZSign,
                Velocity,
                bPos,
                bActive,
                IsCharging,
                IsServingTossPose,
                preferFH,
                ChargeShotType,
                ChargePowerNorm,
                showReachHighlight,
                _isCelebrating,
                IsSliding);
        }

        public static Vector3 ClampCourtPosition(Vector3 pos, float sideSign)
        {
            float x = Mathf.Clamp(pos.x, CourtConstants.PlayerMinX, CourtConstants.PlayerMaxX);
            float z;
            if (sideSign < 0f)
            {
                z = Mathf.Clamp(pos.z, -CourtConstants.PlayerMaxZFromNet, -CourtConstants.PlayerMinZFromNet);
            }
            else
            {
                z = Mathf.Clamp(pos.z, CourtConstants.PlayerMinZFromNet, CourtConstants.PlayerMaxZFromNet);
            }
            return new Vector3(x, 0f, z);
        }

        public static Vector3 ClampServePosition(Vector3 pos, int serverIndex, bool isDeuceSide)
        {
            // Deuce side is server's RIGHT side:
            // P0 (looking +Z): right is +X.
            // P1 (looking -Z): right is -X.
            float fwdSign = serverIndex == 0 ? 1f : -1f;
            float sideDirX = (isDeuceSide ? 1f : -1f) * fwdSign;
            float minX = sideDirX > 0f ? CourtConstants.ServeMinSideX : -CourtConstants.ServeMaxSideX;
            float maxX = sideDirX > 0f ? CourtConstants.ServeMaxSideX : -CourtConstants.ServeMinSideX;

            float sideSign = serverIndex == 0 ? -1f : 1f;
            return new Vector3(
                Mathf.Clamp(pos.x, minX, maxX),
                0f,
                sideSign * CourtConstants.ServeStartZ);
        }

        public static bool IsBallInReach(Vector3 ballPos, Vector3 playerPos, float extraForgiveness)
        {
            float horiz = Vector2.Distance(
                new Vector2(ballPos.x, ballPos.z),
                new Vector2(playerPos.x, playerPos.z));
            float reach = CourtConstants.HitReachHorizontal + extraForgiveness;
            return horiz <= reach && ballPos.y >= 0.05f && ballPos.y <= CourtConstants.HitReachVerticalMax + extraForgiveness * 0.4f;
        }
    }
}

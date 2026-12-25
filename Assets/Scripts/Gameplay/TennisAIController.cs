using AceRally.Core;
using AceRally.Physics;
using UnityEngine;

namespace AceRally.Gameplay
{
    /// <summary>
    /// Practice AI opponent for OfflineAI mode ("立即开打 (vs AI)").
    /// Uses the exact same SwipeShotCalculator + BallPhysics rules as human players
    /// and includes realistic pace-dependent errors so rallies feel organic and fun.
    /// </summary>
    public class TennisAIController : MonoBehaviour
    {
        private float _serveDelayTimer;
        private bool _tossStarted;
        private float _hitCooldown;
        private System.Random _rng = new System.Random();

        public void ResetForPoint()
        {
            _serveDelayTimer = 0.85f;
            _tossStarted = false;
            _hitCooldown = 0f;
        }

        public void Tick(
            float dt,
            MatchPhase phase,
            MatchScoreState score,
            TennisPlayerController aiPlayer,
            TennisPlayerController humanPlayer,
            BallPhysics ball,
            System.Action<ShotType> onStartServeToss,
            System.Action<SwipeShotCommand> onSwing)
        {
            if (aiPlayer == null || ball == null) return;
            if (_hitCooldown > 0f) _hitCooldown -= dt;

            // Serve logic
            if ((phase == MatchPhase.ServeReady || phase == MatchPhase.ServeToss) && score.serverIndex == aiPlayer.PlayerIndex)
            {
                aiPlayer.IsCharging = _tossStarted;
                _serveDelayTimer -= dt;
                if (!_tossStarted && _serveDelayTimer <= 0.35f)
                {
                    _tossStarted = true;
                    onStartServeToss?.Invoke(ShotType.Serve);
                }
                if (_serveDelayTimer <= 0f)
                {
                    _tossStarted = false;
                    _serveDelayTimer = 1.1f;

                    // Target opponent's diagonal service box.
                    float fwdSign = aiPlayer.ForwardZSign; // -1 for P1
                    float targetSideX = (score.isDeuceSide ? -1f : 1f) * fwdSign;
                    float targetX = targetSideX * Mathf.Lerp(1.1f, 3.2f, (float)_rng.NextDouble());
                    float targetZ = fwdSign * Mathf.Lerp(3.2f, 5.4f, (float)_rng.NextDouble());
                    Vector2 aim = new Vector2(targetX - aiPlayer.Position.x, targetZ - aiPlayer.Position.z).normalized;

                    float power = score.serveAttempt == 1
                        ? Mathf.Lerp(0.72f, 0.90f, (float)_rng.NextDouble())
                        : Mathf.Lerp(0.62f, 0.74f, (float)_rng.NextDouble());

                    onSwing?.Invoke(new SwipeShotCommand
                    {
                        worldAimDirXZ = aim,
                        rawPower = power,
                        shotType = ShotType.Serve,
                        tossHeightNorm = 0.60f
                    });
                }
                return;
            }

            if (phase != MatchPhase.InRally)
            {
                aiPlayer.IsCharging = false;
                return;
            }

            bool incomingToAI = ball.IsActive && ball.LastHitterIndex != aiPlayer.PlayerIndex;
            Vector3 desiredPos;
            if (incomingToAI)
            {
                desiredPos = ball.PredictInterceptOnSide(aiPlayer.SideSign, aiPlayer.SideSign * 10.8f);
            }
            else
            {
                // Recover smoothly toward center baseline depth.
                desiredPos = new Vector3(Mathf.Clamp((humanPlayer != null ? -humanPlayer.Position.x * 0.25f : 0f), -1.8f, 1.8f), 0f, aiPlayer.SideSign * 10.8f);
            }

            // Realistic speed cap slightly below max human speed so sharp winners can beat AI.
            aiPlayer.UpdateAIMovement(dt, desiredPos, 6.25f, ball);

            if (incomingToAI && _hitCooldown <= 0f)
            {
                bool onMySide = ball.Position.z * aiPlayer.SideSign > 0.2f;
                bool inReach = TennisPlayerController.IsBallInReach(ball.Position, aiPlayer.Position, 0.1f);
                aiPlayer.IsCharging = onMySide && Vector3.Distance(ball.Position, aiPlayer.Position) < 4.8f;

                // Wait until ball has bounced once (or volley if ball is high/close to net).
                bool readyHeight = ball.BouncesSinceHit >= 1 || (ball.Position.z * aiPlayer.SideSign < 4.5f && ball.Position.y > 0.95f && ball.Position.y < 2.2f);
                if (onMySide && inReach && readyHeight)
                {
                    _hitCooldown = 0.45f;
                    aiPlayer.IsCharging = false;

                    float fwdSign = aiPlayer.ForwardZSign; // -1
                    float oppX = humanPlayer != null ? humanPlayer.Position.x : 0f;
                    // Hit away from human slightly with occasional neutral center rallies.
                    float targetX;
                    if (_rng.NextDouble() < 0.55)
                    {
                        targetX = oppX > 0f ? Mathf.Lerp(-3.3f, -1.0f, (float)_rng.NextDouble()) : Mathf.Lerp(1.0f, 3.3f, (float)_rng.NextDouble());
                    }
                    else
                    {
                        targetX = Mathf.Lerp(-2.6f, 2.6f, (float)_rng.NextDouble());
                    }

                    // Small realistic unforced-error chance under heavy ball speed.
                    if (ball.Velocity.magnitude > 24f && _rng.NextDouble() < 0.16)
                    {
                        targetX += (targetX >= 0f ? 1f : -1f) * 2.1f;
                    }

                    float targetZ = fwdSign * 8.5f;
                    Vector2 aim = new Vector2(targetX - ball.Position.x, targetZ - ball.Position.z).normalized;

                    ShotType chosen = ShotType.Drive;
                    float power = Mathf.Lerp(0.56f, 0.80f, (float)_rng.NextDouble());
                    if (humanPlayer != null && Mathf.Abs(humanPlayer.Position.z) < 4.8f && _rng.NextDouble() < 0.35)
                    {
                        chosen = ShotType.Lob;
                        power = Mathf.Lerp(0.58f, 0.78f, (float)_rng.NextDouble());
                    }
                    else if (_rng.NextDouble() < 0.18)
                    {
                        chosen = ShotType.Slice;
                        power = Mathf.Lerp(0.52f, 0.74f, (float)_rng.NextDouble());
                    }

                    onSwing?.Invoke(new SwipeShotCommand
                    {
                        worldAimDirXZ = aim,
                        rawPower = power,
                        shotType = chosen,
                        tossHeightNorm = 0.5f
                    });
                }
            }
            else
            {
                aiPlayer.IsCharging = false;
            }
        }
    }
}

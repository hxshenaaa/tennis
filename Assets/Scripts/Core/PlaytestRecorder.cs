using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using AceRally.Gameplay;
using AceRally.InputSystemLocal;
using AceRally.Network;
using AceRally.Physics;
using AceRally.UI;
using UnityEngine;

namespace AceRally.Core
{
    public enum PlaytestMode
    {
        OfflineShowcase = 0,
        LanHostTest = 1,
        LanClientTest = 2,
        StartScreenDemo = 3
    }

    /// <summary>
    /// CLI-gated automated live playtest & 30fps frame recorder.
    /// Zero overhead during normal gameplay. Supports:
    /// - `--playtest-record <dir>` (22s OfflineAI showcase)
    /// - `--lan-host-test <dir>` (18s real Host match over TCP 47778 + UDP broadcast)
    /// - `--lan-client-test <dir>` (18s real Client match joining via UDP auto-discovery!)
    /// </summary>
    public class PlaytestRecorder : MonoBehaviour
    {
        private const int TargetFps = 30;

        private PlaytestMode _mode;
        private int _totalFrames = 660;
        private float _maxWallSeconds = 35f;

        private TennisMatchManager _match;
        private SwipeInputController _input;
        private TennisPlayerController _p0;
        private TennisPlayerController _p1;
        private BallPhysics _ball;
        private Camera _cam;
        private LanDiscovery _discovery;
        private LanNetworkManager _net;
        private GameHUD _hud;
        private string _outDir;
        private int _demoStep;

        private int _frameIndex;
        private bool _startedMatch;
        private bool _lanCaptureArmed;
        private float _captureAccum;
        private float _wallElapsed;
        private float _waitStartTime;
        private int _localShotsTaken;
        private float _servePrepTimer;
        private int _activeChargeBtn = -1;
        private bool _rallyWaitingRelease;
        private string _lastLoggedCallout = string.Empty;
        private MatchPhase _lastPhase = MatchPhase.ReadyOverlay;
        private int _lastHitterSeen = -1;
        private bool _shotReleasedThisExchange;
        private bool _slidThisExchange;
        private int _serveReadyResets;

        private readonly List<string> _logLines = new List<string>();

        public static bool TryGetCliMode(out PlaytestMode mode, out string outDir)
        {
            mode = PlaytestMode.OfflineShowcase;
            outDir = null;
            string[] args = Environment.GetCommandLineArgs();
            for (int i = 0; i < args.Length - 1; i++)
            {
                if (string.Equals(args[i], "--playtest-record", StringComparison.OrdinalIgnoreCase))
                {
                    mode = PlaytestMode.OfflineShowcase;
                    outDir = args[i + 1];
                    return true;
                }
                if (string.Equals(args[i], "--lan-host-test", StringComparison.OrdinalIgnoreCase))
                {
                    mode = PlaytestMode.LanHostTest;
                    outDir = args[i + 1];
                    return true;
                }
                if (string.Equals(args[i], "--lan-client-test", StringComparison.OrdinalIgnoreCase))
                {
                    mode = PlaytestMode.LanClientTest;
                    outDir = args[i + 1];
                    return true;
                }
                if (string.Equals(args[i], "--start-screen-demo", StringComparison.OrdinalIgnoreCase))
                {
                    mode = PlaytestMode.StartScreenDemo;
                    outDir = args[i + 1];
                    return true;
                }
            }
            return false;
        }

        public void Initialize(
            PlaytestMode mode,
            TennisMatchManager match,
            SwipeInputController input,
            TennisPlayerController p0,
            TennisPlayerController p1,
            BallPhysics ball,
            Camera cam,
            LanDiscovery discovery,
            LanNetworkManager net,
            string outDir,
            GameHUD hud = null)
        {
            _mode = mode;
            _match = match;
            _input = input;
            _p0 = p0;
            _p1 = p1;
            _ball = ball;
            _cam = cam;
            _discovery = discovery;
            _net = net;
            _outDir = outDir;
            _hud = hud != null ? hud : FindObjectOfType<GameHUD>();

            Directory.CreateDirectory(_outDir);
            _input.UseVirtualInput = true;
            _waitStartTime = Time.realtimeSinceStartup;

            if (_mode == PlaytestMode.StartScreenDemo)
            {
                _totalFrames = 300;
                Time.captureFramerate = TargetFps;
                _p0.UseVirtualMove = true;
                _p0.AutoFootworkEnabled = false;
                _lanCaptureArmed = true;
                LogEvent($"StartScreen demo started -> outDir={_outDir}, targetFrames={_totalFrames}");
                StartCoroutine(OfflineCaptureLoop());
            }
            else if (_mode == PlaytestMode.OfflineShowcase)
            {
                _totalFrames = 660;
                Time.captureFramerate = TargetFps;
                _p0.UseVirtualMove = true;
                _p0.AutoFootworkEnabled = false;
                _lanCaptureArmed = true;
                LogEvent($"Offline playtest started -> outDir={_outDir}, targetFrames={_totalFrames}");
                StartCoroutine(OfflineCaptureLoop());
            }
            else
            {
                // Real-time wall-clock networking (never lock captureFramerate across two live OS processes!).
                _totalFrames = 540; // ~18s at 30fps
                _maxWallSeconds = 30f;
                if (_mode == PlaytestMode.LanHostTest)
                {
                    _p0.UseVirtualMove = true;
                    _p0.AutoFootworkEnabled = false;
                    LogEvent($"LAN HOST test started -> outDir={_outDir}");
                    _match.StartLanHost("LAN实测房间");
                }
                else
                {
                    _p1.UseVirtualMove = true;
                    _p1.AutoFootworkEnabled = false;
                    LogEvent($"LAN CLIENT test started -> listening for UDP discovery -> outDir={_outDir}");
                    _match.OpenJoinPanel();
                }
                StartCoroutine(RealtimeLanCaptureLoop());
            }
        }

        private void Update()
        {
            if (_match == null || _input == null || _ball == null) return;

            var local = _match.GetLocalPlayer();
            var opp = _match.GetRemotePlayer();
            if (local == null) return;

            // Client auto-join via real UDP LanDiscovery!
            if (_mode == PlaytestMode.LanClientTest && !_startedMatch)
            {
                if (_discovery != null && _discovery.DiscoveredRooms.Count > 0)
                {
                    var room = _discovery.DiscoveredRooms[0];
                    _startedMatch = true;
                    LogEvent($"UDP DISCOVERY FOUND ROOM: {room.roomName} at {room.hostIp}:{room.port} [{room.format}]");
                    _match.JoinLanRoom(room.hostIp, room.port);
                }
                return;
            }

            if (_mode == PlaytestMode.LanHostTest && !_startedMatch)
            {
                if (_net != null && _net.IsConnected)
                {
                    _startedMatch = true;
                    LogEvent($"LAN HOST: Client connected! Starting match.");
                }
                return;
            }

            if (_match.Phase != _lastPhase)
            {
                _lastPhase = _match.Phase;
                LogEvent($"Phase -> {_lastPhase} (score {_match.Score.p0Points}-{_match.Score.p1Points}, serveAttempt={_match.Score.serveAttempt}, server={_match.Score.serverIndex}, localPos={local.Position}, ping={(_net != null ? _net.PingMs : 0)}ms)");
                if (_lastPhase == MatchPhase.Countdown || _lastPhase == MatchPhase.ServeReady)
                {
                    if (_mode != PlaytestMode.OfflineShowcase && !_lanCaptureArmed)
                    {
                        _lanCaptureArmed = true;
                        _wallElapsed = 0f;
                        LogEvent($"LAN capture armed at {_lastPhase}!");
                    }
                }
                if (_lastPhase == MatchPhase.ServeReady)
                {
                    _serveReadyResets++;
                    _servePrepTimer = 0f;
                    _activeChargeBtn = -1;
                    _rallyWaitingRelease = false;
                    _shotReleasedThisExchange = false;
                    _slidThisExchange = false;
                    LogEvent($"ServeReady reset #{_serveReadyResets}: localPos={local.Position}, isServer={_match.IsLocalServer()}");
                }
            }

            if (!string.IsNullOrEmpty(_match.ActiveCallout) && _match.ActiveCallout != _lastLoggedCallout)
            {
                _lastLoggedCallout = _match.ActiveCallout;
                LogEvent($"Callout: {_lastLoggedCallout}");
            }

            if (_ball.LastHitterIndex != _lastHitterSeen)
            {
                _lastHitterSeen = _ball.LastHitterIndex;
                if (_lastHitterSeen == opp.PlayerIndex)
                {
                    _shotReleasedThisExchange = false;
                    _slidThisExchange = false;
                }
            }

            // Start Screen Demo choreography (orbiting main view -> Controls modal -> Join LAN panel -> camera swoop into match!)
            if (_mode == PlaytestMode.StartScreenDemo)
            {
                local.VirtualMoveWASD = Vector2.zero;
                if (_frameIndex >= 105 && _demoStep == 0)
                {
                    _demoStep = 1;
                    _hud?.OpenControlsPanel();
                    LogEvent("Demo step 1: Opened Controls Guide modal");
                }
                else if (_frameIndex >= 165 && _demoStep == 1)
                {
                    _demoStep = 2;
                    _hud?.OpenJoinPanelForDemo();
                    LogEvent("Demo step 2: Opened Join LAN panel");
                }
                else if (_frameIndex >= 225 && _demoStep == 2)
                {
                    _demoStep = 3;
                    _hud?.CloseSubPanels();
                    _startedMatch = true;
                    _match.StartOfflineAI();
                    LogEvent("Demo step 3: Started OfflineAI match (camera swoop!)");
                }
                return;
            }

            // Offline frames 0..65 showcase live sunset court & menu card.
            if (_mode == PlaytestMode.OfflineShowcase && !_startedMatch)
            {
                local.VirtualMoveWASD = Vector2.zero;
                if (_frameIndex >= 66)
                {
                    _startedMatch = true;
                    LogEvent("Starting OfflineAI match");
                    _match.StartOfflineAI();
                }
                return;
            }

            if (_match.Phase == MatchPhase.ServeReady || _match.Phase == MatchPhase.ServeToss)
            {
                DriveServe(local);
            }
            else if (_match.Phase == MatchPhase.InRally)
            {
                DriveRally(local, opp);
            }
            else
            {
                local.VirtualMoveWASD = Vector2.zero;
                if (_activeChargeBtn >= 0)
                {
                    _input.TriggerVirtualButton(_activeChargeBtn, false, true);
                    _activeChargeBtn = -1;
                }
            }
        }

        private void DriveServe(TennisPlayerController local)
        {
            if (!_match.IsLocalServer())
            {
                local.VirtualMoveWASD = Vector2.zero;
                return;
            }

            _servePrepTimer += Time.deltaTime;
            bool isDeuce = _match.Score.isDeuceSide;
            float fwdSign = local.ForwardZSign;

            // Showcase lateral A/D serve positioning during first 0.40s (in server's camera view!).
            if (_servePrepTimer < 0.40f)
            {
                local.VirtualMoveWASD = new Vector2(isDeuce ? 0.8f : -0.8f, 0f);
            }
            else
            {
                local.VirtualMoveWASD = Vector2.zero;
            }

            // Aim dead-center into opponent's valid diagonal service box:
            // P0 (fwd=+1): Deuce targets (-X, +Z), Ad targets (+X, +Z)
            // P1 (fwd=-1): Deuce targets (+X, -Z), Ad targets (-X, -Z)
            float targetBoxSideX = (isDeuce ? -1f : 1f) * fwdSign;
            Vector3 targetBox = new Vector3(targetBoxSideX * 2.15f, 0f, fwdSign * 4.25f);
            AimMouseAtWorld(targetBox, false);

            if (_activeChargeBtn < 0 && _servePrepTimer >= 0.48f)
            {
                _activeChargeBtn = 0;
                _input.TriggerVirtualButton(0, true, false);
                LogEvent($"Serve charge started (idx={local.PlayerIndex}, deuce={isDeuce}, attempt={_match.Score.serveAttempt}, pos={local.Position})");
            }
            else if (_activeChargeBtn >= 0)
            {
                bool inApexSweetSpot = _ball.IsActive && _ball.Position.y >= 2.72f && Mathf.Abs(_ball.Velocity.y) <= 2.35f;
                bool releaseNow = _mode == PlaytestMode.OfflineShowcase
                    ? ((_input.CurrentChargePower >= 0.72f && inApexSweetSpot) || _input.CurrentChargePower >= 0.84f)
                    : (_input.CurrentChargePower >= 0.72f);
                if (releaseNow)
                {
                    float p = _input.CurrentChargePower;
                    float by = _ball.Position.y;
                    float bvy = _ball.Velocity.y;
                    _input.TriggerVirtualButton(_activeChargeBtn, false, true);
                    _activeChargeBtn = -1;
                    LogEvent($"Serve released! (idx={local.PlayerIndex}, power={p:F2}, apex={inApexSweetSpot}, ballY={by:F2}, ballVy={bvy:F2}, target={targetBox})");
                }
            }
        }

        private void DriveRally(TennisPlayerController local, TennisPlayerController opp)
        {
            bool incomingToMe = _ball.IsActive && _ball.LastHitterIndex != local.PlayerIndex;
            float fwdSign = local.ForwardZSign;
            float sideSign = local.SideSign;

            if (!incomingToMe || _shotReleasedThisExchange)
            {
                Vector3 recover = new Vector3(0f, 0f, sideSign * 10.6f);
                SteerVirtualWASD(local, recover);
                if (_activeChargeBtn >= 0)
                {
                    _input.TriggerVirtualButton(_activeChargeBtn, false, true);
                    _activeChargeBtn = -1;
                    _rallyWaitingRelease = false;
                }
                return;
            }

            int shotPlan = _localShotsTaken;
            float desiredDepthZ = (_mode == PlaytestMode.OfflineShowcase && (shotPlan == 1 || shotPlan == 4))
                ? sideSign * 6.0f
                : sideSign * 10.4f;
            Vector3 intercept = _ball.PredictInterceptOnSide(sideSign, desiredDepthZ);
            SteerVirtualWASD(local, intercept);

            // Showcase Space Clay Slide lunge save on Offline showcase!
            if (_mode == PlaytestMode.OfflineShowcase && !_slidThisExchange && _ball.HasCrossedNetSinceHit)
            {
                float horizToIntercept = Vector2.Distance(
                    new Vector2(intercept.x, intercept.z),
                    new Vector2(local.Position.x, local.Position.z));
                float dzBall = Mathf.Abs(_ball.Position.z - local.Position.z);
                if (horizToIntercept > 1.25f && dzBall < 9.5f && local.SlideCooldownRemaining <= 0f)
                {
                    local.VirtualSlideRequested = true;
                    _slidThisExchange = true;
                    LogEvent($"Clay slide requested! (shotPlan={shotPlan}, dist={horizToIntercept:F2}, localPos={local.Position}, intercept={intercept})");
                }
            }

            Vector3 aimWorld;
            int btn;
            float targetPower;
            string planLabel;
            float oppX = opp != null ? opp.Position.x : 0f;

            if (_mode == PlaytestMode.OfflineShowcase)
            {
                if (shotPlan == 0)
                {
                    aimWorld = new Vector3(oppX > 0f ? -2.9f : 2.9f, 0f, fwdSign * 8.4f);
                    btn = 0; targetPower = 0.70f; planLabel = "Drive_IN_Crosscourt";
                }
                else if (shotPlan == 1)
                {
                    aimWorld = new Vector3(oppX > 0f ? -2.6f : 2.6f, 0f, fwdSign * 4.2f);
                    btn = 1; targetPower = 0.26f; planLabel = "DropShot_Slice_RMB";
                }
                else if (shotPlan == 2)
                {
                    aimWorld = new Vector3(oppX > 0f ? -3.0f : 3.0f, 0f, fwdSign * 8.2f);
                    btn = 0; targetPower = 0.72f; planLabel = "Drive_Gold";
                }
                else if (shotPlan == 3)
                {
                    aimWorld = new Vector3(0f, 0f, fwdSign * 10.5f);
                    btn = 0; targetPower = 1.18f; planLabel = "Drive_OVERCHARGE_OUT_LONG";
                }
                else if (shotPlan == 4)
                {
                    aimWorld = new Vector3(oppX > 0f ? -2.5f : 2.5f, 0f, fwdSign * 4.2f);
                    btn = 1; targetPower = 0.26f; planLabel = "DropShot_Slice_RMB";
                }
                else
                {
                    aimWorld = new Vector3(oppX > 0f ? -3.0f : 3.0f, 0f, fwdSign * 8.4f);
                    btn = 0; targetPower = 0.72f; planLabel = "Drive_Gold";
                }
            }
            else
            {
                // LAN Dual-Process test: lively crosscourt rallies + occasional deep winner & slice!
                if (shotPlan % 4 == 2)
                {
                    aimWorld = new Vector3(oppX > 0f ? -2.8f : 2.8f, 0f, fwdSign * 6.0f);
                    btn = 1; targetPower = 0.48f; planLabel = "LAN_Slice";
                }
                else
                {
                    aimWorld = new Vector3(oppX > 0f ? -3.1f : 3.1f, 0f, fwdSign * 8.4f);
                    btn = 0; targetPower = 0.66f; planLabel = "LAN_Drive";
                }
            }

            AimMouseAtWorld(aimWorld, false);

            // Approach speed toward local player's end: velocity dot along sideSign > 0.
            float dz = Mathf.Abs(_ball.Position.z - local.Position.z);
            float approachSpd = Mathf.Max(4.5f, _ball.Velocity.z * sideSign);
            float estArrivalSec = dz / approachSpd;
            float neededChargeSec = (targetPower - CourtConstants.ChargeMinPower) / CourtConstants.ChargeRatePerSec;

            if (_activeChargeBtn < 0 && _ball.HasCrossedNetSinceHit && estArrivalSec <= neededChargeSec + 0.14f)
            {
                _activeChargeBtn = btn;
                _rallyWaitingRelease = true;
                _input.TriggerVirtualButton(btn, true, false);
            }

            if (_rallyWaitingRelease && _activeChargeBtn >= 0)
            {
                bool inReach = TennisPlayerController.IsBallInReach(_ball.Position, local.Position, 0.0f);
                bool ballNearlyPassed = (_ball.Position.z - local.Position.z) * sideSign >= -0.65f && _ball.Velocity.z * sideSign > 0f;
                bool powerReady = _input.CurrentChargePower >= targetPower - 0.05f;
                bool readyToSwing = (inReach && (powerReady || ballNearlyPassed || (_ball.BouncesSinceHit >= 1 && _ball.Velocity.y < 0f)))
                                    || (ballNearlyPassed && Mathf.Abs(_ball.Position.z) < 15f);

                if (readyToSwing)
                {
                    float releasedPower = _input.CurrentChargePower;
                    _input.TriggerVirtualButton(_activeChargeBtn, false, true);
                    _activeChargeBtn = -1;
                    _rallyWaitingRelease = false;
                    _shotReleasedThisExchange = true;
                    _localShotsTaken++;
                    LogEvent($"Shot #{_localShotsTaken} (idx={local.PlayerIndex}): plan={planLabel}, power={releasedPower:F2}, aim={aimWorld}, ballPos={_ball.Position}, ping={(_net != null ? _net.PingMs : 0)}ms");
                }
            }
        }

        private static void SteerVirtualWASD(TennisPlayerController local, Vector3 targetWorld)
        {
            Vector3 delta = targetWorld - local.Position;
            delta.y = 0f;
            if (delta.magnitude < 0.25f)
            {
                local.VirtualMoveWASD = Vector2.zero;
                return;
            }
            // Camera-relative WASD: screen-right is +X for P0 (fwd=+1) and -X for P1 (fwd=-1).
            float fwdSign = local.ForwardZSign;
            Vector2 wasd = new Vector2(delta.x * fwdSign, delta.z * fwdSign);
            if (wasd.magnitude > 1f) wasd.Normalize();
            local.VirtualMoveWASD = wasd;
        }

        private void AimMouseAtWorld(Vector3 worldPos, bool shiftHeld)
        {
            if (_cam == null) return;
            Vector3 sp = _cam.WorldToScreenPoint(worldPos);
            _input.SetVirtualMouse(new Vector2(sp.x, sp.y), shiftHeld);
        }

        private IEnumerator OfflineCaptureLoop()
        {
            while (_frameIndex < _totalFrames)
            {
                yield return new WaitForEndOfFrame();
                CaptureOneFrame();
            }
            FinishAndQuit("playtest_summary.txt");
        }

        private IEnumerator RealtimeLanCaptureLoop()
        {
            float frameInterval = 1f / TargetFps;
            while (true)
            {
                yield return new WaitForEndOfFrame();
                float totalWait = Time.realtimeSinceStartup - _waitStartTime;
                if (totalWait > _maxWallSeconds)
                {
                    LogEvent($"Wall-clock cap reached ({totalWait:F1}s). Stopping.");
                    break;
                }
                if (!_lanCaptureArmed) continue;

                _wallElapsed += Time.unscaledDeltaTime;
                _captureAccum += Time.unscaledDeltaTime;
                if (_captureAccum >= frameInterval)
                {
                    _captureAccum -= frameInterval;
                    CaptureOneFrame();
                }

                if (_frameIndex >= _totalFrames || _wallElapsed >= 18.5f)
                {
                    break;
                }
            }

            string summaryName = _mode == PlaytestMode.LanHostTest ? "lan_host_summary.txt" : "lan_client_summary.txt";
            FinishAndQuit(summaryName);
        }

        private void CaptureOneFrame()
        {
            Texture2D tex = ScreenCapture.CaptureScreenshotAsTexture();
            if (tex != null)
            {
                byte[] png = tex.EncodeToPNG();
                string file = Path.Combine(_outDir, $"frame_{_frameIndex:D5}.png");
                File.WriteAllBytes(file, png);
                Destroy(tex);
            }
            _frameIndex++;
        }

        private void FinishAndQuit(string summaryFile)
        {
            LogEvent($"Finished: frames={_frameIndex}, score={_match.Score.p0Points}-{_match.Score.p1Points}, shotsTaken={_localShotsTaken}, serveReadyResets={_serveReadyResets}, ping={(_net != null ? _net.PingMs : 0)}ms");
            File.WriteAllLines(Path.Combine(_outDir, summaryFile), _logLines);
            Application.Quit();
        }

        private void LogEvent(string msg)
        {
            string line = $"[F{_frameIndex:D4} t={Time.realtimeSinceStartup - _waitStartTime:F2}s] {msg}";
            _logLines.Add(line);
            Debug.Log($"[PLAYTEST] {line}");
        }
    }
}

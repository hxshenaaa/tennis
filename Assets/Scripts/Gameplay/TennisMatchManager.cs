using System;
using System.IO;
using AceRally.Audio;
using AceRally.Core;
using AceRally.InputSystemLocal;
using AceRally.Network;
using AceRally.Physics;
using AceRally.Visuals;
using UnityEngine;

namespace AceRally.Gameplay
{
    /// <summary>
    /// Host-authoritative tennis match manager with full ITF rules (serve box diagonal check,
    /// 1st/2nd serve, fault/let/double fault, rally IN/OUT_LONG/OUT_WIDE/HIT_NET/double bounce,
    /// volleys forbidden on serve return, Tiebreak 7 & Standard Best-of-3 Games).
    /// Client runs local zero-latency WASD movement + deterministic ball extrapolation with
    /// gentle drift correction and exact event snaps from Host.
    /// </summary>
    public class TennisMatchManager : MonoBehaviour
    {
        public NetworkRole Role { get; private set; } = NetworkRole.OfflineAI;
        public MatchPhase Phase { get; private set; } = MatchPhase.ReadyOverlay;
        public MatchFormat SelectedFormat { get; private set; } = MatchFormat.Tiebreak7;
        public MatchScoreState Score => _score;
        public int LocalPlayerIndex => Role == NetworkRole.LanClient ? 1 : 0;
        public ShotTelemetry LastTelemetry => _lastTelemetry;
        public string ActiveCallout { get; private set; } = string.Empty;
        public Color ActiveCalloutColor { get; private set; } = Color.white;
        public float CalloutTimer { get; private set; }
        public bool RematchRequestedByLocal { get; private set; }
        public int RallyHitCount => _rallyHitCount;
        public float CountdownRemaining => _phaseTimer;

        public event Action<string> OnConnectionError;
        public event Action OnStateChanged;

        private BallPhysics _ball;
        private BallVisualController _ballVisual;
        private CourtSceneBuilder _court;
        private CameraController _cameraCtrl;
        private TennisPlayerController _p0;
        private TennisPlayerController _p1;
        private TennisAIController _ai;
        private SwipeInputController _input;
        private LanDiscovery _discovery;
        private LanNetworkManager _net;
        private ProceduralTennisAudio _audio;

        private MatchScoreState _score;
        private float _phaseTimer;
        private float _snapshotTimer;
        private float _clientInputTimer;
        private int _tick;
        private int _rallyHitCount;
        private bool _pointEndedDuringFlight;
        private bool _serveReturnPending;
        private bool _firstBounceJudgedForShot;
        private bool _isLocalTossing;
        private bool _clientIsServingToss;
        private bool _clientIsCharging;
        private float _hostServeResetGraceTimer;
        private float _clientTossGraceTimer;
        private float _clientServeReleaseCooldown;
        private Vector3 _lastServeFirstBouncePos;
        private float _lastServeSpeedKmh;

        // Input buffer for releasing mouse button slightly before ball enters reach.
        private bool _hasBufferedShot;
        private SwipeShotCommand _bufferedShot;
        private float _bufferedShotTimer;

        // Last shot telemetry
        private ShotTelemetry _lastTelemetry;
        private string _hostRoomName = "Ace Rally 局域网房间";

        // Title screen silent warmup rally state
        private float _titleWarmupResetTimer;
        private float _titleHitCooldown0;
        private float _titleHitCooldown1;
        private readonly System.Random _titleRng = new System.Random(1337);

        public void Initialize(
            BallPhysics ball,
            BallVisualController ballVisual,
            CourtSceneBuilder court,
            CameraController cameraCtrl,
            TennisPlayerController p0,
            TennisPlayerController p1,
            TennisAIController ai,
            SwipeInputController input,
            LanDiscovery discovery,
            LanNetworkManager net,
            ProceduralTennisAudio audio)
        {
            _ball = ball;
            _ballVisual = ballVisual;
            _court = court;
            _cameraCtrl = cameraCtrl;
            _p0 = p0;
            _p1 = p1;
            _ai = ai;
            _input = input;
            _discovery = discovery;
            _net = net;
            _audio = audio;

            _score.Reset(SelectedFormat, 0);

            _ball.OnGroundBounce += HandleBallBounce;
            _ball.OnNetHit += HandleBallNetHit;

            _input.OnServeTossStarted += HandleLocalServeTossStarted;
            _input.OnShotReleased += HandleLocalShotReleased;
            _input.SetServeTossApexEvaluator(EvaluateServeApexNorm);

            _p0.OnSlideStarted += _ => _audio?.PlayClaySlide();
            _p1.OnSlideStarted += _ => _audio?.PlayClaySlide();

            _net.OnPeerConnected += HandlePeerConnected;
            _net.OnPeerDisconnected += HandlePeerDisconnected;
            _net.OnConnectFailed += HandleConnectFailed;
            _net.OnPacketReceived += HandlePacketReceived;

            EnterReadyOverlay();
            UpdateLocalPlayerVisualRings();
        }

        private void UpdateLocalPlayerVisualRings()
        {
            _p0?.Visual?.SetReachRingVisible(LocalPlayerIndex == 0);
            _p1?.Visual?.SetReachRingVisible(LocalPlayerIndex == 1);
        }

        public void SetFormat(MatchFormat format)
        {
            SelectedFormat = format;
            if (Phase == MatchPhase.ReadyOverlay)
            {
                _score.Reset(format, 0);
            }
            OnStateChanged?.Invoke();
        }

        public void StartOfflineAI()
        {
            CleanupNetwork();
            Role = NetworkRole.OfflineAI;
            UpdateLocalPlayerVisualRings();
            _cameraCtrl?.SetSide(0, false); // Smooth swoop from scenic title orbit into broadcast view!
            _input?.SetCamera(_cameraCtrl != null ? _cameraCtrl.Cam : Camera.main);
            BeginNewMatch();
        }

        public void StartLanHost(string roomName = "Ace Rally 局域网房间")
        {
            CleanupNetwork();
            Role = NetworkRole.LanHost;
            UpdateLocalPlayerVisualRings();
            _hostRoomName = string.IsNullOrWhiteSpace(roomName) ? "Ace Rally 局域网房间" : roomName.Trim();
            _cameraCtrl?.SetSide(0);
            _input?.SetCamera(_cameraCtrl != null ? _cameraCtrl.Cam : Camera.main);

            Phase = MatchPhase.WaitingForOpponent;
            _score.Reset(SelectedFormat, 0);
            PositionPlayersForServe();
            HoldBallForServer();
            UpdateServiceBoxVisual();

            _net.StartHost(CourtConstants.GameTcpPort);
            _discovery.StartBroadcasting(CourtConstants.GameTcpPort, SelectedFormat, _hostRoomName);
            _discovery.StopListening();
            ShowCallout("等待好友加入...", new Color(1f, 0.92f, 0.55f), 2.5f);
            OnStateChanged?.Invoke();
        }

        public void OpenJoinPanel()
        {
            _discovery.StartListening();
            OnStateChanged?.Invoke();
        }

        public void CloseJoinPanel()
        {
            if (Role != NetworkRole.LanClient || (!_net.IsConnecting && !_net.IsConnected))
            {
                _discovery.StopListening();
            }
        }

        public void JoinLanRoom(string ip, int port = CourtConstants.GameTcpPort)
        {
            CleanupNetwork();
            Role = NetworkRole.LanClient;
            UpdateLocalPlayerVisualRings();
            _cameraCtrl?.SetSide(1);
            _input?.SetCamera(_cameraCtrl != null ? _cameraCtrl.Cam : Camera.main);
            _discovery.StopListening();
            _net.ConnectToHost(ip, port);
            Phase = MatchPhase.WaitingForOpponent;
            ShowCallout($"正在连接 {ip}...", new Color(0.75f, 0.92f, 1f), 4f);
            OnStateChanged?.Invoke();
        }

        public void ReturnToMenu()
        {
            CleanupNetwork();
            Role = NetworkRole.OfflineAI;
            _cameraCtrl?.SetSide(0);
            _input?.SetCamera(_cameraCtrl != null ? _cameraCtrl.Cam : Camera.main);
            EnterReadyOverlay();
            UpdateLocalPlayerVisualRings();
        }

        public void RequestRematch()
        {
            if (Role == NetworkRole.LanClient)
            {
                RematchRequestedByLocal = true;
                _net.SendRaw(NetProtocol.EncodeRematchRequest());
                ShowCallout("已发送重开请求", new Color(0.7f, 0.95f, 1f), 2f);
                return;
            }

            if (Role == NetworkRole.LanHost && _net.IsConnected)
            {
                _net.SendRaw(NetProtocol.EncodeMatchStart(new MatchStartMessage
                {
                    format = SelectedFormat,
                    initialServer = 0,
                    roomName = _hostRoomName
                }));
            }
            BeginNewMatch();
        }

        public void ToggleAutoFootwork()
        {
            var local = GetLocalPlayer();
            if (local != null)
            {
                local.AutoFootworkEnabled = !local.AutoFootworkEnabled;
                ShowCallout(local.AutoFootworkEnabled ? "辅助跑位: 已开启" : "辅助跑位: 已关闭 (纯WASD)", new Color(0.95f, 0.95f, 0.85f), 1.5f);
                OnStateChanged?.Invoke();
            }
        }

        public TennisPlayerController GetLocalPlayer() => LocalPlayerIndex == 0 ? _p0 : _p1;
        public TennisPlayerController GetRemotePlayer() => LocalPlayerIndex == 0 ? _p1 : _p0;
        public bool IsLocalServer() => _score.serverIndex == LocalPlayerIndex;
        public bool CanLocalSwingInput() =>
            Phase == MatchPhase.InRally ||
            ((Phase == MatchPhase.ServeReady || Phase == MatchPhase.ServeToss) && IsLocalServer() && _clientServeReleaseCooldown <= 0f);

        private float EvaluateServeApexNorm()
        {
            if (Phase != MatchPhase.ServeToss || !_ball.IsActive) return 0.55f;
            if (_ball.Position.y >= 2.72f && Mathf.Abs(_ball.Velocity.y) <= 2.35f)
            {
                return 1.0f;
            }
            float hNorm = Mathf.InverseLerp(CourtConstants.ServeMinTossY, CourtConstants.ServeMaxTossY, _ball.Position.y);
            return Mathf.Clamp(hNorm, 0.25f, 0.80f);
        }

        private void CleanupNetwork()
        {
            _discovery?.StopBroadcasting();
            _discovery?.StopListening();
            _net?.Disconnect(false);
            _input?.CancelCharge();
            _hasBufferedShot = false;
            RematchRequestedByLocal = false;
            _isLocalTossing = false;
            _clientIsServingToss = false;
            _clientServeReleaseCooldown = 0f;
        }

        private void EnterReadyOverlay()
        {
            Phase = MatchPhase.ReadyOverlay;
            _score.Reset(SelectedFormat, 0);
            _p0.ResetToBaseline();
            _p1.ResetToBaseline();
            _p0?.Visual?.SetReachRingVisible(false);
            _p1?.Visual?.SetReachRingVisible(false);
            _ballVisual?.ClearMarks();
            _ballVisual?.SetPredictorVisible(false, Vector3.zero, false);
            _ballVisual?.SetServeApexGlow(false, Vector3.zero, 0f);
            _court?.SetTargetServiceBox(false, 1, true, 0);
            _court?.SetAimVisualVisible(false, Vector3.zero, Vector3.zero, 0f, ShotType.Drive);
            _lastTelemetry = default;
            ActiveCallout = string.Empty;
            StartTitleWarmupRally();
            OnStateChanged?.Invoke();
        }

        private void StartTitleWarmupRally()
        {
            _p0.PlaceAt(new Vector3(-1.6f, 0f, -10.8f));
            _p1.PlaceAt(new Vector3(1.6f, 0f, 10.8f));
            _p0.IsCharging = false;
            _p1.IsCharging = false;
            _p0.IsServingTossPose = false;
            _p1.IsServingTossPose = false;
            _titleHitCooldown0 = 0.4f;
            _titleHitCooldown1 = 0.25f;
            _titleWarmupResetTimer = 0.55f;

            Vector3 startPos = new Vector3(-1.35f, 1.15f, -10.4f);
            Vector2 aim = new Vector2(2.2f - startPos.x, 7.8f - startPos.z).normalized;
            var shot = SwipeShotCalculator.CalculateShot(startPos, _p0.Position, 1f, aim, 0.62f, ShotType.Drive, isServe: false);
            _ball.Launch(startPos, shot.launchVelocity, shot.topspin, 0, shot.resolvedType);
        }

        private void TryTitleWarmupHit(TennisPlayerController player, ref float cooldown)
        {
            if (cooldown > 0f || !_ball.IsActive) return;
            if (_ball.LastHitterIndex == player.PlayerIndex || !_ball.HasCrossedNetSinceHit) return;
            if (_ball.BouncesSinceHit < 1) return;
            if (!TennisPlayerController.IsBallInReach(_ball.Position, player.Position, 0.45f)) return;

            cooldown = 0.45f;
            float fwdSign = player.ForwardZSign;
            float targetSide = player.Position.x >= 0f ? -1f : 1f;
            float targetX = targetSide * Mathf.Lerp(1.8f, 2.8f, (float)_titleRng.NextDouble());
            float targetZ = fwdSign * Mathf.Lerp(7.4f, 8.6f, (float)_titleRng.NextDouble());
            Vector2 aim = new Vector2(targetX - _ball.Position.x, targetZ - _ball.Position.z).normalized;
            ShotType shotType = _titleRng.NextDouble() < 0.20 ? ShotType.Slice : ShotType.Drive;
            float power = Mathf.Lerp(0.60f, 0.66f, (float)_titleRng.NextDouble());

            var res = SwipeShotCalculator.CalculateShot(_ball.Position, player.Position, fwdSign, aim, power, shotType, isServe: false);
            _ball.Launch(_ball.Position, res.launchVelocity, res.topspin, player.PlayerIndex, res.resolvedType);

            bool isForehand = IsForehandSide(_ball.Position, player);
            player.TriggerSwingVisual(isForehand, false, res.resolvedType, power);
            player.Visual?.TriggerVisualHitStop(CourtConstants.VisualHitStopDuration);
            _ballVisual?.SpawnHitBurst(_ball.Position, res.quality, res.resolvedType);
            _ballVisual?.TriggerImpactJuice(_ball.Position, res.launchVelocity, res.quality, res.resolvedType);
        }

        private void BeginNewMatch()
        {
            _score.Reset(SelectedFormat, 0);
            _rallyHitCount = 0;
            _lastTelemetry = default;
            RematchRequestedByLocal = false;
            _ballVisual?.ClearMarks();
            _hasBufferedShot = false;
            _isLocalTossing = false;
            _clientIsServingToss = false;

            PrepareNextPoint(resetPlayers: true);
            Phase = MatchPhase.Countdown;
            _phaseTimer = 1.6f;
            ShowCallout("比赛开始!", new Color(1f, 0.92f, 0.35f), 1.4f);
            _audio?.PlayCountdownTick(false);
            OnStateChanged?.Invoke();
        }

        private void PrepareNextPoint(bool resetPlayers)
        {
            _pointEndedDuringFlight = false;
            _serveReturnPending = false;
            _firstBounceJudgedForShot = false;
            _rallyHitCount = 0;
            _hasBufferedShot = false;
            _isLocalTossing = false;
            _clientIsServingToss = false;
            _clientServeReleaseCooldown = 0f;
            _input?.CancelCharge();

            if (resetPlayers)
            {
                PositionPlayersForServe();
                _hostServeResetGraceTimer = 0.18f;
            }
            _p0.SetCelebrating(false);
            _p1.SetCelebrating(false);
            _ai?.ResetForPoint();
            HoldBallForServer();
            UpdateServiceBoxVisual();
        }

        private void PositionPlayersForServe()
        {
            int server = _score.serverIndex;
            float serverFwd = server == 0 ? 1f : -1f;
            float serverSideX = (_score.isDeuceSide ? 1f : -1f) * serverFwd;
            float serverSideSign = server == 0 ? -1f : 1f;
            float recvSideSign = -serverSideSign;

            Vector3 serverPos = new Vector3(
                serverSideX * CourtConstants.ServeStartX,
                0f,
                serverSideSign * CourtConstants.ServeStartZ);
            // Receiver waits diagonally opposite near baseline.
            Vector3 recvPos = new Vector3(
                -serverSideX * 2.55f,
                0f,
                recvSideSign * (CourtConstants.PlayerBaselineZ + 0.1f));

            if (server == 0)
            {
                _p0.PlaceAt(serverPos);
                _p1.PlaceAt(recvPos);
            }
            else
            {
                _p1.PlaceAt(serverPos);
                _p0.PlaceAt(recvPos);
            }
        }

        private void HoldBallForServer()
        {
            TennisPlayerController server = _score.serverIndex == 0 ? _p0 : _p1;
            Vector3 holdPos = new Vector3(
                server.Position.x + server.ForwardZSign * 0.35f,
                1.12f,
                server.Position.z + server.ForwardZSign * 0.42f);
            _ball.SetHeldState(holdPos, _score.serverIndex);
        }

        private void UpdateServiceBoxVisual()
        {
            bool showBox = Phase == MatchPhase.ServeReady || Phase == MatchPhase.ServeToss || Phase == MatchPhase.Countdown;
            if (showBox)
            {
                int recvSideSign = _score.serverIndex == 0 ? 1 : -1;
                _court?.SetTargetServiceBox(true, recvSideSign, _score.isDeuceSide, _score.serverIndex);
            }
            else
            {
                _court?.SetTargetServiceBox(false, 1, true, 0);
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            if (_clientTossGraceTimer > 0f) _clientTossGraceTimer -= dt;
            if (_clientServeReleaseCooldown > 0f) _clientServeReleaseCooldown -= dt;

            // Live silent warmup rally + scenic orbiting camera on Start Screen!
            if (Phase == MatchPhase.ReadyOverlay)
            {
                _court?.UpdateCrowd(dt, _ball.Position, _ball.IsActive);

                bool toP0 = _ball.IsActive && _ball.LastHitterIndex != 0;
                bool toP1 = _ball.IsActive && _ball.LastHitterIndex != 1;
                Vector3 p0Target = toP0 ? _ball.PredictInterceptOnSide(-1f, -10.6f) : new Vector3(0f, 0f, -10.6f);
                Vector3 p1Target = toP1 ? _ball.PredictInterceptOnSide(1f, 10.6f) : new Vector3(0f, 0f, 10.6f);
                _p0.UpdateAIMovement(dt, p0Target, 6.4f, _ball);
                _p1.UpdateAIMovement(dt, p1Target, 6.4f, _ball);

                _court?.SetAimVisualVisible(false, Vector3.zero, Vector3.zero, 0f, ShotType.Drive);
                _ballVisual?.SetPredictorVisible(false, Vector3.zero, false);
                _ballVisual?.SetServeApexGlow(false, Vector3.zero, 0f);
                _cameraCtrl?.UpdateTitleCamera(dt, _ball.Position);
                _ballVisual?.UpdateVisual(dt, _ball.Position, _ball.Velocity, _ball.IsActive, _ball.LastShotType, _ball.Topspin);
                return;
            }

            if (CalloutTimer > 0f)
            {
                CalloutTimer -= dt;
                if (CalloutTimer <= 0f)
                {
                    ActiveCallout = string.Empty;
                }
            }

            if (UnityEngine.Input.GetKeyDown(KeyCode.Tab) &&
                Phase != MatchPhase.ReadyOverlay &&
                Phase != MatchPhase.WaitingForOpponent)
            {
                ToggleAutoFootwork();
            }

            // Local player movement (zero latency on BOTH Host and Client!)
            TennisPlayerController local = GetLocalPlayer();
            TennisPlayerController remote = GetRemotePlayer();

            bool canMove = Phase == MatchPhase.ServeReady || Phase == MatchPhase.InRally || Phase == MatchPhase.Countdown;
            bool localServingReady = Phase == MatchPhase.ServeReady && IsLocalServer();
            bool ballIncomingToLocal = _ball.IsActive && _ball.LastHitterIndex != LocalPlayerIndex;
            local.IsCharging = _input.IsCharging;
            local.IsServingTossPose = (Phase == MatchPhase.ServeToss && IsLocalServer());
            local.ChargeShotType = _input.CurrentShotType;
            local.ChargePowerNorm = _input.CurrentChargePower;
            local.UpdateLocalMovement(
                dt,
                _cameraCtrl != null ? _cameraCtrl.Cam : Camera.main,
                _ball,
                localServingReady,
                _score.isDeuceSide,
                canMove,
                ballIncomingToLocal);

            // Smooth remote player visuals (in LAN mode).
            if (Role == NetworkRole.LanHost || Role == NetworkRole.LanClient)
            {
                remote.IsServingTossPose = (Phase == MatchPhase.ServeToss && !IsLocalServer());
                remote.UpdateRemoteSmoothing(dt, _ball);
            }
            else if (Role == NetworkRole.OfflineAI)
            {
                _p1.IsServingTossPose = (Phase == MatchPhase.ServeToss && _score.serverIndex == 1);
            }

            // Alive spectator crowd tracking & cheering!
            _court?.UpdateCrowd(dt, _ball.Position, _ball.IsActive);

            // Keep held ball attached to server hand when not tossing / flying.
            if ((Phase == MatchPhase.ServeReady || Phase == MatchPhase.Countdown || Phase == MatchPhase.WaitingForOpponent) &&
                !_ball.IsActive)
            {
                HoldBallForServer();
            }

            // Update 3D ground aim line for Scheme A.
            bool showAim = Phase == MatchPhase.InRally || (Phase == MatchPhase.ServeReady && IsLocalServer()) || (Phase == MatchPhase.ServeToss && IsLocalServer());
            _court?.SetAimVisualVisible(
                showAim,
                local.Position + new Vector3(0f, 0.05f, 0f),
                _input.CurrentGroundTargetPoint,
                _input.IsCharging ? _input.CurrentChargePower : 0f,
                _input.CurrentShotType);

            // Update incoming ball depth predictor ring on local player's half.
            UpdateBounceDepthPredictor();

            // Serve apex sweet-spot golden halo while local server tosses ball.
            bool showApexHalo = Phase == MatchPhase.ServeToss && IsLocalServer() && _ball.IsActive;
            _ballVisual?.SetServeApexGlow(showApexHalo, _ball.Position, showApexHalo ? EvaluateServeApexNorm() : 0f);

            // Buffered shot window check.
            if (_hasBufferedShot)
            {
                _bufferedShotTimer -= dt;
                if (_bufferedShotTimer <= 0f)
                {
                    _hasBufferedShot = false;
                }
                else if (Phase == MatchPhase.InRally)
                {
                    if (Role == NetworkRole.LanClient)
                    {
                        float clientForgiveness = CourtConstants.ClientLatencyReachForgiveness + (local.IsSliding ? CourtConstants.SlideReachBonus : 0f);
                        if (TennisPlayerController.IsBallInReach(_ball.Position, local.Position, clientForgiveness))
                        {
                            _hasBufferedShot = false;
                            local.TriggerSwingVisual(IsForehandSide(_ball.Position, local), false, _bufferedShot.shotType, Mathf.Clamp01(_bufferedShot.rawPower));
                            _net.SendRaw(NetProtocol.EncodeClientSwipe(_bufferedShot));
                        }
                    }
                    else
                    {
                        if (TryExecuteAuthoritativeShot(LocalPlayerIndex, _bufferedShot, isRemoteClient: false))
                        {
                            _hasBufferedShot = false;
                        }
                    }
                }
            }

            // Client sends local movement input at 50 Hz.
            if (Role == NetworkRole.LanClient && _net.IsConnected)
            {
                _clientInputTimer += dt;
                if (_clientInputTimer >= CourtConstants.SnapshotSendInterval)
                {
                    _clientInputTimer = 0f;
                    _net.SendRaw(NetProtocol.EncodeClientInput(new ClientInputMessage
                    {
                        posX = local.Position.x,
                        posZ = local.Position.z,
                        velX = local.Velocity.x,
                        velZ = local.Velocity.z,
                        isCharging = _input.IsCharging,
                        isServingToss = _isLocalTossing,
                        isSliding = local.IsSliding
                    }));
                }
            }

            // Camera tracks local player X and Z depth smoothly.
            _cameraCtrl?.UpdateCamera(dt, local.Position);

            // Update ball visual transform.
            _ballVisual?.UpdateVisual(dt, _ball.Position, _ball.Velocity, _ball.IsActive, _ball.LastShotType, _ball.Topspin);
        }

        private void FixedUpdate()
        {
            float dt = Time.fixedDeltaTime;

            if (Phase == MatchPhase.ReadyOverlay)
            {
                if (_titleHitCooldown0 > 0f) _titleHitCooldown0 -= dt;
                if (_titleHitCooldown1 > 0f) _titleHitCooldown1 -= dt;

                if (_ball.IsActive)
                {
                    _ball.StepSimulation(dt);
                    TryTitleWarmupHit(_p0, ref _titleHitCooldown0);
                    TryTitleWarmupHit(_p1, ref _titleHitCooldown1);
                }

                if (!_ball.IsActive || _ball.BouncesSinceHit >= 2 || Mathf.Abs(_ball.Position.z) > 14.5f)
                {
                    _titleWarmupResetTimer -= dt;
                    if (_titleWarmupResetTimer <= 0f)
                    {
                        StartTitleWarmupRally();
                    }
                }
                return;
            }

            if (Role == NetworkRole.LanClient)
            {
                // Client runs deterministic ball physics locally between snapshots for silky smoothness.
                if (_ball.IsActive)
                {
                    _ball.StepSimulation(dt);
                }
                return;
            }

            // Authoritative tick (Host or OfflineAI).
            if (_hostServeResetGraceTimer > 0f) _hostServeResetGraceTimer -= dt;
            _tick++;

            switch (Phase)
            {
                case MatchPhase.Countdown:
                    _phaseTimer -= dt;
                    if (_phaseTimer <= 0f)
                    {
                        Phase = MatchPhase.ServeReady;
                        UpdateServiceBoxVisual();
                        if (IsLocalServer())
                        {
                            string srvTxt = _score.serveAttempt == 1 ? "一发 · A/D移动 · 按住左键发球" : "二发 · 小心双误!";
                            ShowCallout(srvTxt, _score.serveAttempt == 1 ? new Color(1f, 0.95f, 0.7f) : new Color(1f, 0.65f, 0.3f), 2.4f);
                        }
                        else if (Role == NetworkRole.LanHost)
                        {
                            ShowCallout(_score.serveAttempt == 1 ? "对手一发" : "对手二发", new Color(0.85f, 0.92f, 1f), 1.8f);
                        }
                        OnStateChanged?.Invoke();
                    }
                    break;

                case MatchPhase.ServeReady:
                    if (Role == NetworkRole.OfflineAI && _score.serverIndex == 1)
                    {
                        _ai?.Tick(dt, Phase, _score, _p1, _p0, _ball,
                            shot => BeginServeToss(1),
                            cmd => TryExecuteAuthoritativeShot(1, cmd, false));
                    }
                    break;

                case MatchPhase.ServeToss:
                    if (_ball.IsActive)
                    {
                        _ball.StepSimulation(dt);
                        // If toss falls back down without hitting, allow re-toss cleanly without fault penalty.
                        if (_ball.Position.y <= 1.0f && _ball.Velocity.y < 0f && !_pointEndedDuringFlight)
                        {
                            _isLocalTossing = false;
                            _clientIsServingToss = false;
                            Phase = MatchPhase.ServeReady;
                            HoldBallForServer();
                        }
                    }
                    if (Role == NetworkRole.OfflineAI && _score.serverIndex == 1)
                    {
                        _ai?.Tick(dt, Phase, _score, _p1, _p0, _ball,
                            shot => BeginServeToss(1),
                            cmd => TryExecuteAuthoritativeShot(1, cmd, false));
                    }
                    break;

                case MatchPhase.InRally:
                    if (_ball.IsActive)
                    {
                        _ball.StepSimulation(dt);
                    }
                    else if (!_pointEndedDuringFlight)
                    {
                        // Ball stopped naturally after legal bounce -> ACE or double-bounce winner.
                        if (_ball.WasServeShot && _ball.HasCrossedNetSinceHit && _ball.BouncesSinceHit >= 1)
                        {
                            AwardPoint(_ball.LastHitterIndex, PointEndReason.ServeAce, $"ACE! {_lastServeSpeedKmh:F0} km/h", new Color(1f, 0.90f, 0.18f), _lastServeFirstBouncePos);
                        }
                        else
                        {
                            AwardPoint(_ball.LastHitterIndex, PointEndReason.WinnerDoubleBounce, "制胜分!", new Color(0.35f, 1f, 0.55f), _ball.Position);
                        }
                    }

                    if (Role == NetworkRole.OfflineAI)
                    {
                        _ai?.Tick(dt, Phase, _score, _p1, _p0, _ball,
                            shot => BeginServeToss(1),
                            cmd => TryExecuteAuthoritativeShot(1, cmd, false));
                    }
                    break;

                case MatchPhase.PointOver:
                    if (_ball.IsActive)
                    {
                        _ball.StepSimulation(dt);
                    }
                    _phaseTimer -= dt;
                    if (_phaseTimer <= 0f)
                    {
                        if (_score.winnerIndex >= 0)
                        {
                            Phase = MatchPhase.MatchOver;
                            bool localWon = _score.winnerIndex == LocalPlayerIndex;
                            ShowCallout(localWon ? "比赛胜利!" : "惜败! 再来一局", localWon ? new Color(1f, 0.9f, 0.25f) : new Color(1f, 0.55f, 0.45f), 10f);
                            (_score.winnerIndex == 0 ? _p0 : _p1).SetCelebrating(true);
                            _audio?.PlayPointWon(localWon);
                        }
                        else
                        {
                            PrepareNextPoint(resetPlayers: true);
                            Phase = MatchPhase.ServeReady;
                            if (_score.IsMatchPointFor(0) || _score.IsMatchPointFor(1))
                            {
                                ShowCallout("赛点!", new Color(1f, 0.85f, 0.2f), 2.2f);
                            }
                            else if (_score.serveAttempt == 2)
                            {
                                ShowCallout("二发!", new Color(1f, 0.62f, 0.28f), 1.8f);
                            }
                        }
                        OnStateChanged?.Invoke();
                    }
                    break;
            }

            // Host broadcasts 50 Hz snapshot.
            if (Role == NetworkRole.LanHost && _net.IsConnected)
            {
                _snapshotTimer += dt;
                if (_snapshotTimer >= CourtConstants.SnapshotSendInterval)
                {
                    _snapshotTimer = 0f;
                    _net.SendRaw(NetProtocol.EncodeStateSnapshot(new StateSnapshotMessage
                    {
                        tick = _tick,
                        phase = Phase,
                        phaseTimer = _phaseTimer,
                        p0Pos = _p0.Position,
                        p0Vel = _p0.Velocity,
                        p0Charging = _p0.IsCharging,
                        p0Sliding = _p0.IsSliding,
                        p1Pos = _p1.Position,
                        p1Vel = _p1.Velocity,
                        p1Charging = _p1.IsCharging,
                        p1Sliding = _p1.IsSliding,
                        ballPos = _ball.Position,
                        ballVel = _ball.Velocity,
                        ballTopspin = _ball.Topspin,
                        ballActive = _ball.IsActive,
                        ballLastHitter = _ball.LastHitterIndex,
                        score = _score,
                        rallyHitCount = _rallyHitCount
                    }));
                }
            }
        }

        private void UpdateBounceDepthPredictor()
        {
            if (Phase != MatchPhase.InRally || !_ball.IsActive || _ball.LastHitterIndex == LocalPlayerIndex || _ball.BouncesSinceHit >= 1)
            {
                _ballVisual?.SetPredictorVisible(false, Vector3.zero, false);
                return;
            }

            if (BallPhysics.SimulateUntilFirstBounceOrNet(
                    _ball.Position, _ball.Velocity, _ball.Topspin,
                    out Vector3 landPos, out bool hitNet, out _, 3.2f))
            {
                if (!hitNet && landPos.z * GetLocalPlayer().SideSign > 0.1f)
                {
                    bool inSingles = Mathf.Abs(landPos.x) <= CourtConstants.SinglesHalfWidth + CourtConstants.LineCallGenerosity
                                  && Mathf.Abs(landPos.z) <= CourtConstants.CourtHalfLength + CourtConstants.LineCallGenerosity;
                    _ballVisual?.SetPredictorVisible(true, landPos, inSingles);
                    return;
                }
            }
            _ballVisual?.SetPredictorVisible(false, Vector3.zero, false);
        }

        private void HandleLocalServeTossStarted(ShotType shotType)
        {
            if (!IsLocalServer() || Phase != MatchPhase.ServeReady) return;
            _isLocalTossing = true;
            if (Role == NetworkRole.LanClient)
            {
                // Optimistic local toss visual + immediate packet so Host starts toss right away.
                var local = GetLocalPlayer();
                Vector3 tossOrigin = local.Position + new Vector3(local.ForwardZSign * 0.30f, 1.35f, local.ForwardZSign * 0.40f);
                _ball.LaunchToss(tossOrigin, 7.2f, LocalPlayerIndex);
                _clientTossGraceTimer = 0.18f;
                if (_net != null && _net.IsConnected)
                {
                    _net.SendRaw(NetProtocol.EncodeClientInput(new ClientInputMessage
                    {
                        posX = local.Position.x,
                        posZ = local.Position.z,
                        velX = local.Velocity.x,
                        velZ = local.Velocity.z,
                        isCharging = true,
                        isServingToss = true
                    }));
                }
            }
            else
            {
                BeginServeToss(LocalPlayerIndex);
            }
        }

        private void BeginServeToss(int serverIndex)
        {
            if (Phase != MatchPhase.ServeReady || _score.serverIndex != serverIndex) return;
            TennisPlayerController server = serverIndex == 0 ? _p0 : _p1;
            Vector3 tossOrigin = server.Position + new Vector3(server.ForwardZSign * 0.30f, 1.35f, server.ForwardZSign * 0.40f);
            _ball.LaunchToss(tossOrigin, 7.2f, serverIndex);
            Phase = MatchPhase.ServeToss;
        }

        private void HandleLocalShotReleased(SwipeShotCommand cmd)
        {
            if (Role == NetworkRole.LanClient)
            {
                if ((Phase == MatchPhase.ServeReady || Phase == MatchPhase.ServeToss) && IsLocalServer())
                {
                    _isLocalTossing = false;
                    _clientServeReleaseCooldown = 0.25f;
                    GetLocalPlayer().TriggerSwingVisual(true, true, ShotType.Serve, Mathf.Clamp01(cmd.rawPower));
                    _net.SendRaw(NetProtocol.EncodeClientSwipe(cmd));
                }
                else if (Phase == MatchPhase.InRally)
                {
                    var local = GetLocalPlayer();
                    float clientForgiveness = CourtConstants.ClientLatencyReachForgiveness + (local.IsSliding ? CourtConstants.SlideReachBonus : 0f);
                    if (_ball.IsActive && _ball.LastHitterIndex != LocalPlayerIndex &&
                        TennisPlayerController.IsBallInReach(_ball.Position, local.Position, clientForgiveness))
                    {
                        local.TriggerSwingVisual(IsForehandSide(_ball.Position, local), false, cmd.shotType, Mathf.Clamp01(cmd.rawPower));
                        _net.SendRaw(NetProtocol.EncodeClientSwipe(cmd));
                    }
                    else
                    {
                        _hasBufferedShot = true;
                        _bufferedShot = cmd;
                        _bufferedShotTimer = CourtConstants.SwingBufferSeconds;
                    }
                }
                return;
            }

            if (!TryExecuteAuthoritativeShot(LocalPlayerIndex, cmd, isRemoteClient: false))
            {
                if (Phase == MatchPhase.InRally)
                {
                    _hasBufferedShot = true;
                    _bufferedShot = cmd;
                    _bufferedShotTimer = CourtConstants.SwingBufferSeconds;
                }
            }
        }

        private bool TryExecuteAuthoritativeShot(int playerIndex, SwipeShotCommand cmd, bool isRemoteClient)
        {
            TennisPlayerController hitter = playerIndex == 0 ? _p0 : _p1;

            // Serving
            if ((Phase == MatchPhase.ServeReady || Phase == MatchPhase.ServeToss) && _score.serverIndex == playerIndex)
            {
                float tossY = Mathf.Lerp(CourtConstants.ServeMinTossY, CourtConstants.ServeMaxTossY, Mathf.Clamp01(cmd.tossHeightNorm));
                Vector3 contactPos = new Vector3(
                    hitter.Position.x + hitter.ForwardZSign * 0.25f,
                    Mathf.Clamp(Phase == MatchPhase.ServeToss ? Mathf.Max(_ball.Position.y, 2.25f) : tossY, 2.15f, 3.05f),
                    hitter.Position.z + hitter.ForwardZSign * 0.35f);

                var res = SwipeShotCalculator.CalculateShot(
                    contactPos, hitter.Position, hitter.ForwardZSign,
                    cmd.worldAimDirXZ, cmd.rawPower, cmd.shotType == ShotType.Slice ? ShotType.Slice : ShotType.Serve,
                    isServe: true, tossHeightNorm: cmd.tossHeightNorm);

                _ball.Launch(contactPos, res.launchVelocity, res.topspin, playerIndex, ShotType.Serve);
                _lastServeSpeedKmh = res.speedKmh;
                _lastServeFirstBouncePos = new Vector3(0f, 0.04f, hitter.ForwardZSign * 4.2f);
                Phase = MatchPhase.InRally;
                _pointEndedDuringFlight = false;
                _serveReturnPending = true;
                _firstBounceJudgedForShot = false;
                _rallyHitCount = 1;
                _isLocalTossing = false;
                _clientIsServingToss = false;
                UpdateServiceBoxVisual();

                hitter.TriggerSwingVisual(true, true, ShotType.Serve, Mathf.Clamp01(cmd.rawPower));
                hitter.Visual?.TriggerVisualHitStop(CourtConstants.VisualHitStopDuration);
                _ballVisual?.SpawnHitBurst(contactPos, res.quality, ShotType.Serve);
                _ballVisual?.TriggerImpactJuice(contactPos, res.launchVelocity, res.quality, ShotType.Serve);
                _audio?.PlayRacketHit(res.quality, ShotType.Serve);
                if (cmd.tossHeightNorm >= 0.90f)
                {
                    ShowCallout("完美发球!", new Color(1f, 0.92f, 0.20f), 0.95f);
                    _cameraCtrl?.AddImpactShake(0.22f);
                }
                else if (res.quality == HitQuality.Perfect)
                {
                    _cameraCtrl?.AddImpactShake(0.14f);
                }

                RecordShotTelemetry(playerIndex, res, "飞行中...");
                if (Role == NetworkRole.LanHost && _net.IsConnected)
                {
                    BroadcastGameEvent(new GameEventMessage
                    {
                        kind = GameEventKind.Hit,
                        playerIndex = playerIndex,
                        pos = contactPos,
                        vel = res.launchVelocity,
                        topspin = res.topspin,
                        speedKmh = res.speedKmh,
                        aimAngleDeg = res.aimAngleDeg,
                        quality = res.quality,
                        shotType = ShotType.Serve,
                        flag = true,
                        flag2 = true
                    });
                }
                return true;
            }

            // Rally groundstroke / volley / smash
            if (Phase != MatchPhase.InRally || !_ball.IsActive) return false;
            if (_ball.LastHitterIndex == playerIndex) return false;
            if (!_ball.HasCrossedNetSinceHit) return false;

            // ITF rule: volley on serve return is not allowed.
            if (_serveReturnPending && _ball.BouncesSinceHit == 0)
            {
                if (playerIndex == LocalPlayerIndex)
                {
                    ShowCallout("接发球须等落地!", new Color(1f, 0.8f, 0.4f), 1.0f);
                }
                return false;
            }

            float forgiveness = (isRemoteClient ? CourtConstants.ClientLatencyReachForgiveness : 0f)
                              + (hitter.IsSliding ? CourtConstants.SlideReachBonus : 0f);
            if (!TennisPlayerController.IsBallInReach(_ball.Position, hitter.Position, forgiveness))
            {
                return false;
            }

            Vector3 ballContact = _ball.Position;
            ShotType req = cmd.shotType == ShotType.Serve ? ShotType.Drive : cmd.shotType;
            var shotRes = SwipeShotCalculator.CalculateShot(
                ballContact, hitter.Position, hitter.ForwardZSign,
                cmd.worldAimDirXZ, cmd.rawPower, req, isServe: false);

            _ball.Launch(ballContact, shotRes.launchVelocity, shotRes.topspin, playerIndex, shotRes.resolvedType);
            _serveReturnPending = false;
            _firstBounceJudgedForShot = false;
            _rallyHitCount++;

            bool isForehand = IsForehandSide(ballContact, hitter);
            hitter.TriggerSwingVisual(isForehand, false, shotRes.resolvedType, Mathf.Clamp01(cmd.rawPower));
            hitter.Visual?.TriggerVisualHitStop(CourtConstants.VisualHitStopDuration);
            _ballVisual?.SpawnHitBurst(ballContact, shotRes.quality, shotRes.resolvedType);
            _ballVisual?.TriggerImpactJuice(ballContact, shotRes.launchVelocity, shotRes.quality, shotRes.resolvedType);
            _audio?.PlayRacketHit(shotRes.quality, shotRes.resolvedType);
            if (shotRes.resolvedType == ShotType.Smash) _cameraCtrl?.AddImpactShake(0.24f);
            else if (shotRes.quality == HitQuality.Perfect) _cameraCtrl?.AddImpactShake(0.10f);

            RecordShotTelemetry(playerIndex, shotRes, "飞行中...");
            if (Role == NetworkRole.LanHost && _net.IsConnected)
            {
                BroadcastGameEvent(new GameEventMessage
                {
                    kind = GameEventKind.Hit,
                    playerIndex = playerIndex,
                    pos = ballContact,
                    vel = shotRes.launchVelocity,
                    topspin = shotRes.topspin,
                    speedKmh = shotRes.speedKmh,
                    aimAngleDeg = shotRes.aimAngleDeg,
                    quality = shotRes.quality,
                    shotType = shotRes.resolvedType,
                    flag = isForehand,
                    flag2 = false
                });
            }
            return true;
        }

        private void HandleBallNetHit(Vector3 pos, bool isCordClip)
        {
            if (Phase == MatchPhase.ReadyOverlay) return;
            _audio?.PlayNetHit(isCordClip);
            if (Role == NetworkRole.LanClient) return;

            if (Role == NetworkRole.LanHost && _net.IsConnected)
            {
                BroadcastGameEvent(new GameEventMessage
                {
                    kind = GameEventKind.NetHit,
                    pos = pos,
                    flag = isCordClip
                });
            }

            if (Phase != MatchPhase.InRally || _pointEndedDuringFlight) return;

            if (!isCordClip)
            {
                int hitter = _ball.LastHitterIndex;
                int opponent = 1 - hitter;
                if (_ball.WasServeShot)
                {
                    HandleServeFault(hitter, PointEndReason.ServeFaultNet, "发球下网");
                }
                else
                {
                    UpdateLastVerdict("下网", true);
                    AwardPoint(opponent, PointEndReason.HitNet, "下网!", new Color(1f, 0.42f, 0.38f));
                }
            }
            else if (_ball.WasServeShot)
            {
                // Cord clip during serve; will call LET if it lands inside diagonal service box.
                ShowCallout("擦网...", new Color(1f, 0.9f, 0.4f), 0.9f);
            }
        }

        private void HandleBallBounce(Vector3 pos)
        {
            if (Phase == MatchPhase.ReadyOverlay) return;
            _audio?.PlayClayBounce(_ball.Velocity.magnitude);
            if (Role == NetworkRole.LanClient) return;
            if (Phase != MatchPhase.InRally || _pointEndedDuringFlight)
            {
                _ballVisual?.SpawnBounceMark(pos, isIn: true);
                return;
            }

            int hitter = _ball.LastHitterIndex;
            int opponent = 1 - hitter;
            float expectedSideSign = hitter == 0 ? 1f : -1f;

            // Ball bounced before crossing net on hitter's own side!
            if (!_ball.HasCrossedNetSinceHit)
            {
                _ballVisual?.SpawnBounceMark(pos, isIn: false);
                EmitBounceEvent(pos, false, PointEndReason.HitNet);
                if (_ball.WasServeShot)
                {
                    HandleServeFault(hitter, PointEndReason.ServeFaultNet, "发球未过网");
                }
                else
                {
                    UpdateLastVerdict("未过网", true);
                    AwardPoint(opponent, PointEndReason.HitNet, "未过网!", new Color(1f, 0.42f, 0.38f));
                }
                return;
            }

            if (_ball.BouncesSinceHit == 1 && !_firstBounceJudgedForShot)
            {
                _firstBounceJudgedForShot = true;

                if (_ball.WasServeShot)
                {
                    bool inBox = IsPointInServiceBox(pos, _score.serverIndex, _score.isDeuceSide);
                    _ballVisual?.SpawnBounceMark(pos, inBox);
                    EmitBounceEvent(pos, inBox, inBox ? PointEndReason.None : PointEndReason.ServeFaultOut);

                    if (inBox)
                    {
                        if (_ball.HasClippedNetCordSinceHit)
                        {
                            UpdateLastVerdict("擦网重发 LET", false);
                            TriggerServeLet();
                        }
                        else
                        {
                            _lastServeFirstBouncePos = pos;
                            UpdateLastVerdict("发球界内", false);
                        }
                    }
                    else
                    {
                        HandleServeFault(hitter, PointEndReason.ServeFaultOut, "发球出界");
                    }
                    return;
                }

                // Normal rally first bounce check.
                float absX = Mathf.Abs(pos.x);
                float absZ = pos.z * expectedSideSign;
                bool wideOut = absX > CourtConstants.SinglesHalfWidth + CourtConstants.LineCallGenerosity;
                bool longOut = absZ > CourtConstants.CourtHalfLength + CourtConstants.LineCallGenerosity || absZ <= 0f;
                bool isIn = !wideOut && !longOut;

                _ballVisual?.SpawnBounceMark(pos, isIn);
                PointEndReason outReason = longOut ? PointEndReason.OutLong : (wideOut ? PointEndReason.OutWide : PointEndReason.None);
                EmitBounceEvent(pos, isIn, outReason);

                if (!isIn)
                {
                    string call = longOut ? "出界 · 长球!" : "出界 · 偏宽!";
                    UpdateLastVerdict(longOut ? "长球出界" : "偏宽出界", true);
                    AwardPoint(opponent, outReason, call, new Color(1f, 0.38f, 0.35f));
                }
                else
                {
                    UpdateLastVerdict("界内", false);
                }
            }
            else if (_ball.BouncesSinceHit >= 2)
            {
                _ballVisual?.SpawnBounceMark(pos, isIn: true);
                EmitBounceEvent(pos, true, PointEndReason.WinnerDoubleBounce);
                if (_ball.WasServeShot)
                {
                    AwardPoint(hitter, PointEndReason.ServeAce, $"ACE! {_lastServeSpeedKmh:F0} km/h", new Color(1f, 0.90f, 0.18f), _lastServeFirstBouncePos);
                }
                else
                {
                    AwardPoint(hitter, PointEndReason.WinnerDoubleBounce, "制胜分!", new Color(0.35f, 1f, 0.55f), pos);
                }
            }
        }

        private void HandleServeFault(int serverIndex, PointEndReason faultReason, string faultLabel)
        {
            _pointEndedDuringFlight = true;
            if (_score.serveAttempt == 1)
            {
                _score.serveAttempt = 2;
                UpdateLastVerdict($"{faultLabel} (二发)", true);
                ShowCallout($"{faultLabel}! 二发", new Color(1f, 0.65f, 0.28f), 1.7f);
                _audio?.PlayFaultOut();
                Phase = MatchPhase.PointOver;
                _phaseTimer = 1.5f;
                EmitPointEndEvent(-1, faultReason, $"{faultLabel}! 二发");
            }
            else
            {
                UpdateLastVerdict("双误失分", true);
                AwardPoint(1 - serverIndex, PointEndReason.ServeDoubleFault, "双误!", new Color(1f, 0.32f, 0.30f));
            }
            OnStateChanged?.Invoke();
        }

        private void TriggerServeLet()
        {
            _pointEndedDuringFlight = true;
            ShowCallout("擦网重发 LET!", new Color(1f, 0.9f, 0.35f), 1.6f);
            _audio?.PlayNetHit(true);
            Phase = MatchPhase.PointOver;
            _phaseTimer = 1.4f;
            EmitPointEndEvent(-1, PointEndReason.ServeLet, "擦网重发 LET!");
            OnStateChanged?.Invoke();
        }

        private void AwardPoint(int winnerIndex, PointEndReason reason, string callout, Color color, Vector3 fxPos = default)
        {
            _pointEndedDuringFlight = true;
            ApplyScorePoint(winnerIndex);
            Phase = MatchPhase.PointOver;
            _phaseTimer = reason == PointEndReason.ServeAce ? 2.25f : 1.85f;
            ShowCallout(callout, color, _phaseTimer);

            if (reason == PointEndReason.ServeAce)
            {
                _ballVisual?.SpawnAceCelebration(fxPos);
                _audio?.PlayAceFanfare();
                _cameraCtrl?.AddImpactShake(0.30f);
                _court?.TriggerCrowdCheer(3.2f);
                (winnerIndex == 0 ? _p0 : _p1).SetCelebrating(true);
            }
            else if (reason == PointEndReason.WinnerDoubleBounce)
            {
                _audio?.PlayPointWon(winnerIndex == LocalPlayerIndex);
                _court?.TriggerCrowdCheer(2.6f);
            }
            else
            {
                _audio?.PlayFaultOut();
                _court?.TriggerCrowdCheer(1.2f);
            }

            EmitPointEndEvent(winnerIndex, reason, callout, fxPos);
            OnStateChanged?.Invoke();
        }

        private void ApplyScorePoint(int winnerIndex)
        {
            _score.serveAttempt = 1;
            if (_score.format == MatchFormat.Tiebreak7)
            {
                if (winnerIndex == 0) _score.p0Points++;
                else _score.p1Points++;

                int total = _score.p0Points + _score.p1Points;
                if (_score.p0Points >= 7 && _score.p0Points - _score.p1Points >= 2)
                {
                    _score.winnerIndex = 0;
                    return;
                }
                if (_score.p1Points >= 7 && _score.p1Points - _score.p0Points >= 2)
                {
                    _score.winnerIndex = 1;
                    return;
                }

                // Tiebreak serve switches after 1st point, then every 2 points.
                if (total % 2 == 1)
                {
                    _score.serverIndex = 1 - _score.serverIndex;
                }
                _score.isDeuceSide = (total % 2 == 0);
            }
            else // StandardBestOf3Games
            {
                if (winnerIndex == 0) _score.p0Points++;
                else _score.p1Points++;

                int own = winnerIndex == 0 ? _score.p0Points : _score.p1Points;
                int opp = winnerIndex == 0 ? _score.p1Points : _score.p0Points;
                if (own >= 4 && own - opp >= 2)
                {
                    if (winnerIndex == 0) _score.p0Games++;
                    else _score.p1Games++;
                    _score.p0Points = 0;
                    _score.p1Points = 0;
                    _score.serverIndex = 1 - _score.serverIndex;
                    _score.isDeuceSide = true;

                    if (_score.p0Games >= 3) _score.winnerIndex = 0;
                    else if (_score.p1Games >= 3) _score.winnerIndex = 1;
                }
                else
                {
                    _score.isDeuceSide = ((_score.p0Points + _score.p1Points) % 2 == 0);
                }
            }
        }

        public static bool IsPointInServiceBox(Vector3 pos, int serverIndex, bool isDeuceSide)
        {
            float fwdSign = serverIndex == 0 ? 1f : -1f;
            float zTarget = pos.z * fwdSign;
            if (zTarget < -CourtConstants.LineCallGenerosity || zTarget > CourtConstants.ServiceLineZ + CourtConstants.LineCallGenerosity)
            {
                return false;
            }

            // Diagonal service box is opposite X from server's side!
            float targetBoxSideX = (isDeuceSide ? -1f : 1f) * fwdSign;
            float minX = targetBoxSideX > 0f ? -CourtConstants.LineCallGenerosity : -CourtConstants.SinglesHalfWidth - CourtConstants.LineCallGenerosity;
            float maxX = targetBoxSideX > 0f ? CourtConstants.SinglesHalfWidth + CourtConstants.LineCallGenerosity : CourtConstants.LineCallGenerosity;
            return pos.x >= minX && pos.x <= maxX;
        }

        private static bool IsForehandSide(Vector3 ballPos, TennisPlayerController player)
        {
            float rightX = player.ForwardZSign >= 0f ? 1f : -1f;
            return (ballPos.x - player.Position.x) * rightX >= -0.15f;
        }

        private void RecordShotTelemetry(int hitterIndex, ShotCalculationResult res, string verdict)
        {
            _lastTelemetry = new ShotTelemetry
            {
                hasData = true,
                hitterIndex = hitterIndex,
                speedKmh = res.speedKmh,
                aimAngleDeg = res.aimAngleDeg,
                shotType = res.resolvedType,
                quality = res.quality,
                verdict = verdict,
                isOutOrFault = false
            };
        }

        private void UpdateLastVerdict(string verdict, bool isOutOrFault)
        {
            if (!_lastTelemetry.hasData) return;
            _lastTelemetry.verdict = verdict;
            _lastTelemetry.isOutOrFault = isOutOrFault;
        }

        private void ShowCallout(string text, Color color, float duration)
        {
            ActiveCallout = text;
            ActiveCalloutColor = color;
            CalloutTimer = duration;
        }

        // ---- Network Handlers ----
        private void HandlePeerConnected()
        {
            if (Role == NetworkRole.LanHost)
            {
                _discovery.StopBroadcasting();
                _net.SendRaw(NetProtocol.EncodeMatchStart(new MatchStartMessage
                {
                    format = SelectedFormat,
                    initialServer = 0,
                    roomName = _hostRoomName
                }));
                BeginNewMatch();
            }
            else if (Role == NetworkRole.LanClient)
            {
                ShowCallout("已连接房主! 即将开打", new Color(0.45f, 1f, 0.6f), 1.8f);
            }
            OnStateChanged?.Invoke();
        }

        private void HandlePeerDisconnected(string reason)
        {
            if (Phase != MatchPhase.ReadyOverlay)
            {
                ShowCallout(reason, new Color(1f, 0.45f, 0.45f), 3.0f);
                OnConnectionError?.Invoke(reason);
                ReturnToMenu();
            }
        }

        private void HandleConnectFailed(string reason)
        {
            Role = NetworkRole.OfflineAI;
            _cameraCtrl?.SetSide(0);
            _input?.SetCamera(_cameraCtrl != null ? _cameraCtrl.Cam : Camera.main);
            Phase = MatchPhase.ReadyOverlay;
            ShowCallout(reason, new Color(1f, 0.45f, 0.45f), 3.5f);
            OnConnectionError?.Invoke(reason);
            OnStateChanged?.Invoke();
        }

        private void HandlePacketReceived(PacketType type, BinaryReader br)
        {
            switch (type)
            {
                case PacketType.MatchStart:
                    var start = NetProtocol.DecodeMatchStart(br);
                    if (Role == NetworkRole.LanClient)
                    {
                        SelectedFormat = start.format;
                        _score.Reset(start.format, start.initialServer);
                        _ballVisual?.ClearMarks();
                        RematchRequestedByLocal = false;
                        Phase = MatchPhase.Countdown;
                        _phaseTimer = 1.6f;
                        PositionPlayersForServe();
                        HoldBallForServer();
                        UpdateServiceBoxVisual();
                        ShowCallout("比赛开始! 你在远端视角(已自动镜像)", new Color(1f, 0.92f, 0.35f), 2.2f);
                        OnStateChanged?.Invoke();
                    }
                    break;

                case PacketType.ClientInput:
                    if (Role == NetworkRole.LanHost)
                    {
                        var ci = NetProtocol.DecodeClientInput(br);
                        if (!ci.isServingToss)
                        {
                            _clientIsServingToss = false;
                        }
                        if (Phase == MatchPhase.Countdown || Phase == MatchPhase.PointOver || Phase == MatchPhase.MatchOver || _hostServeResetGraceTimer > 0f)
                        {
                            break;
                        }

                        Vector3 clamped = (Phase == MatchPhase.ServeReady && _score.serverIndex == 1)
                            ? TennisPlayerController.ClampServePosition(new Vector3(ci.posX, 0f, ci.posZ), 1, _score.isDeuceSide)
                            : TennisPlayerController.ClampCourtPosition(new Vector3(ci.posX, 0f, ci.posZ), 1f);
                        _p1.ApplyRemoteTarget(clamped, new Vector3(ci.velX, 0f, ci.velZ), ci.isCharging, ci.isSliding);
                        if (ci.isServingToss && !_clientIsServingToss && Phase == MatchPhase.ServeReady && _score.serverIndex == 1)
                        {
                            _clientIsServingToss = true;
                            BeginServeToss(1);
                        }
                    }
                    break;

                case PacketType.ClientSwipe:
                    if (Role == NetworkRole.LanHost)
                    {
                        var cmd = NetProtocol.DecodeClientSwipe(br);
                        TryExecuteAuthoritativeShot(1, cmd, isRemoteClient: true);
                    }
                    break;

                case PacketType.StateSnapshot:
                    if (Role == NetworkRole.LanClient)
                    {
                        ApplySnapshotOnClient(NetProtocol.DecodeStateSnapshot(br));
                    }
                    break;

                case PacketType.GameEvent:
                    if (Role == NetworkRole.LanClient)
                    {
                        ApplyGameEventOnClient(NetProtocol.DecodeGameEvent(br));
                    }
                    break;

                case PacketType.RematchRequest:
                    if (Role == NetworkRole.LanHost)
                    {
                        RequestRematch();
                    }
                    break;
            }
        }

        private void ApplySnapshotOnClient(StateSnapshotMessage s)
        {
            bool phaseChanged = s.phase != Phase;
            Phase = s.phase;
            _phaseTimer = s.phaseTimer;
            _score = s.score;
            _rallyHitCount = s.rallyHitCount;

            // Smooth opponent (P0) on Client.
            _p0.ApplyRemoteTarget(s.p0Pos, s.p0Vel, s.p0Charging, s.p0Sliding);

            // Deterministic ball extrapolation with gentle drift correction (skip clobbering optimistic local serve toss).
            bool keepOptimisticToss = _clientTossGraceTimer > 0f && !s.ballActive && _ball.IsActive;
            if (!keepOptimisticToss)
            {
                if (!s.ballActive || !_ball.IsActive || phaseChanged)
                {
                    _ball.ApplySnapshot(s.ballPos, s.ballVel, s.ballTopspin, s.ballActive, s.ballLastHitter);
                }
                else
                {
                    float drift = Vector3.Distance(_ball.Position, s.ballPos);
                    if (drift > 0.85f)
                    {
                        _ball.ApplySnapshot(s.ballPos, s.ballVel, s.ballTopspin, true, s.ballLastHitter);
                    }
                    else if (drift > 0.12f)
                    {
                        _ball.ApplySnapshot(
                            Vector3.Lerp(_ball.Position, s.ballPos, 0.25f),
                            Vector3.Lerp(_ball.Velocity, s.ballVel, 0.25f),
                            s.ballTopspin,
                            true,
                            s.ballLastHitter);
                    }
                }
            }

            if (phaseChanged)
            {
                if (s.phase == MatchPhase.ServeReady || s.phase == MatchPhase.Countdown)
                {
                    // Authoritative reset of BOTH players so Client never stays stuck at net between points!
                    _p0.PlaceAt(s.p0Pos);
                    _p1.PlaceAt(s.p1Pos);
                    _input?.CancelCharge();
                    _isLocalTossing = false;
                    _hasBufferedShot = false;
                    _p0.SetCelebrating(false);
                    _p1.SetCelebrating(false);
                    if (s.phase == MatchPhase.ServeReady)
                    {
                        if (IsLocalServer())
                        {
                            string srvTxt = s.score.serveAttempt == 1 ? "一发 · A/D移动 · 按住左键发球" : "二发 · 小心双误!";
                            ShowCallout(srvTxt, s.score.serveAttempt == 1 ? new Color(1f, 0.95f, 0.7f) : new Color(1f, 0.65f, 0.3f), 2.4f);
                        }
                        else
                        {
                            ShowCallout(s.score.serveAttempt == 1 ? "对手一发" : "对手二发", new Color(0.85f, 0.92f, 1f), 1.8f);
                        }
                    }
                }
                UpdateServiceBoxVisual();
                OnStateChanged?.Invoke();
            }
        }

        private void ApplyGameEventOnClient(GameEventMessage e)
        {
            switch (e.kind)
            {
                case GameEventKind.Hit:
                    _ball.Launch(e.pos, e.vel, e.topspin, e.playerIndex, e.shotType);
                    if (e.playerIndex == 0)
                    {
                        _p0.TriggerSwingVisual(e.flag, e.flag2, e.shotType, 0.8f);
                    }
                    (e.playerIndex == 0 ? _p0 : _p1).Visual?.TriggerVisualHitStop(CourtConstants.VisualHitStopDuration);
                    _ballVisual?.SpawnHitBurst(e.pos, e.quality, e.shotType);
                    _ballVisual?.TriggerImpactJuice(e.pos, e.vel, e.quality, e.shotType);
                    _audio?.PlayRacketHit(e.quality, e.shotType);
                    if (e.shotType == ShotType.Smash) _cameraCtrl?.AddImpactShake(0.24f);
                    _lastTelemetry = new ShotTelemetry
                    {
                        hasData = true,
                        hitterIndex = e.playerIndex,
                        speedKmh = e.speedKmh,
                        aimAngleDeg = e.aimAngleDeg,
                        shotType = e.shotType,
                        quality = e.quality,
                        verdict = "飞行中...",
                        isOutOrFault = false
                    };
                    break;

                case GameEventKind.Bounce:
                    _ballVisual?.SpawnBounceMark(e.pos, e.flag);
                    if (e.reason == PointEndReason.OutLong) UpdateLastVerdict("长球出界", true);
                    else if (e.reason == PointEndReason.OutWide) UpdateLastVerdict("偏宽出界", true);
                    else if (e.flag) UpdateLastVerdict("界内", false);
                    break;

                case GameEventKind.NetHit:
                    _audio?.PlayNetHit(e.flag);
                    if (e.flag) ShowCallout("擦网...", new Color(1f, 0.9f, 0.4f), 0.9f);
                    break;

                case GameEventKind.PointEnd:
                    _score = e.score;
                    if (!string.IsNullOrEmpty(e.callout))
                    {
                        Color col = e.reason == PointEndReason.ServeAce
                            ? new Color(1f, 0.90f, 0.18f)
                            : ((e.winnerIndex == LocalPlayerIndex)
                                ? new Color(0.35f, 1f, 0.55f)
                                : (e.reason == PointEndReason.ServeLet ? new Color(1f, 0.9f, 0.35f) : new Color(1f, 0.42f, 0.38f)));
                        ShowCallout(e.callout, col, e.reason == PointEndReason.ServeAce ? 2.25f : 1.85f);
                    }
                    if (e.reason == PointEndReason.ServeAce)
                    {
                        _ballVisual?.SpawnAceCelebration(e.pos);
                        _audio?.PlayAceFanfare();
                        _cameraCtrl?.AddImpactShake(0.28f);
                        _court?.TriggerCrowdCheer(3.2f);
                        (e.winnerIndex == 0 ? _p0 : _p1).SetCelebrating(true);
                    }
                    else if (e.winnerIndex >= 0)
                    {
                        if (e.reason == PointEndReason.WinnerDoubleBounce)
                        {
                            _audio?.PlayPointWon(e.winnerIndex == LocalPlayerIndex);
                            _court?.TriggerCrowdCheer(2.6f);
                        }
                        else
                        {
                            _audio?.PlayFaultOut();
                            _court?.TriggerCrowdCheer(1.2f);
                        }
                    }
                    else
                    {
                        _audio?.PlayFaultOut();
                    }
                    OnStateChanged?.Invoke();
                    break;
            }
        }

        private void EmitBounceEvent(Vector3 pos, bool isIn, PointEndReason reason)
        {
            if (Role != NetworkRole.LanHost || !_net.IsConnected) return;
            BroadcastGameEvent(new GameEventMessage
            {
                kind = GameEventKind.Bounce,
                pos = pos,
                flag = isIn,
                reason = reason
            });
        }

        private void EmitPointEndEvent(int winnerIndex, PointEndReason reason, string callout, Vector3 fxPos = default)
        {
            if (Role != NetworkRole.LanHost || !_net.IsConnected) return;
            BroadcastGameEvent(new GameEventMessage
            {
                kind = GameEventKind.PointEnd,
                winnerIndex = winnerIndex,
                pos = fxPos,
                reason = reason,
                callout = callout,
                score = _score
            });
        }

        private void BroadcastGameEvent(GameEventMessage msg)
        {
            _net.SendRaw(NetProtocol.EncodeGameEvent(msg));
        }
    }
}

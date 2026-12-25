import { CourtConstants } from '../core/CourtConstants';
import {
  HitQuality,
  MatchFormat,
  MatchPhase,
  NetworkRole,
  PointEndReason,
  ShotType,
  cloneScore,
  createMatchScoreState,
  isMatchPointFor,
  resetScore,
  type MatchScoreState,
  type ShotCalculationResult,
  type ShotTelemetry,
  type SwipeShotCommand,
  type Vec3
} from '../core/GameTypes';
import {
  SeededRng,
  clamp,
  clamp01,
  inverseLerp,
  lerp,
  lerpVec3,
  vec2Norm,
  vec3,
  vec3Dist
} from '../core/MathCoords';
import type { SwipeInputController } from '../input/SwipeInputController';
import {
  GameEventKind,
  type GameEventMessage,
  type NetMessage,
  type StateSnapshotMessage
} from '../network/NetProtocol';
import { BallPhysics } from '../physics/BallPhysics';
import { SwipeShotCalculator } from '../physics/SwipeShotCalculator';
import type { CameraBasisProvider } from './TennisPlayerController';
import { TennisAIController } from './TennisAIController';
import { TennisPlayerController } from './TennisPlayerController';

export interface BallVisualAdapter {
  updateVisual(
    dt: number,
    worldPos: Vec3,
    velocity: Vec3,
    isActive: boolean,
    shotType: ShotType,
    topspin: number
  ): void;
  triggerImpactJuice(contactPos: Vec3, launchVel: Vec3, quality: HitQuality, type: ShotType): void;
  setServeApexGlow(visible: boolean, ballPos: Vec3, apexMatch01: number): void;
  setPredictorVisible(visible: boolean, landPos: Vec3, predictedIn: boolean): void;
  spawnBounceMark(pos: Vec3, isIn: boolean): void;
  spawnHitBurst(pos: Vec3, quality: HitQuality, type: ShotType): void;
  spawnAceCelebration(landingPos: Vec3): void;
  clearMarks(): void;
}

export interface CourtVisualAdapter {
  updateCrowd(dt: number, ballPos: Vec3, ballActive: boolean): void;
  triggerCrowdCheer(duration?: number): void;
  setTargetServiceBox(
    visible: boolean,
    receiverSideSign: number,
    isDeuceSide: boolean,
    serverIndex: number
  ): void;
  setAimVisualVisible(
    visible: boolean,
    playerOrigin: Vec3,
    groundTarget: Vec3,
    chargePower: number,
    shotType: ShotType
  ): void;
}

export interface CameraAdapter extends CameraBasisProvider {
  setSide(playerIndex: number, snap?: boolean): void;
  updateTitleCamera(dt: number, lookFocus: Vec3): void;
  updateCamera(dt: number, localPlayerPos: Vec3): void;
  addImpactShake(intensity: number): void;
}

export interface AudioAdapter {
  playRacketHit(quality: HitQuality, type: ShotType): void;
  playClayBounce(speed: number): void;
  playNetHit(isCord: boolean): void;
  playFaultOut(): void;
  playPointWon(localWon: boolean): void;
  playAceFanfare(): void;
  playClaySlide(): void;
  playCountdownTick(finalGo: boolean): void;
}

export interface NetworkAdapter {
  readonly isConnected: boolean;
  readonly pingMs: number;
  startHost(roomName: string, format: MatchFormat): string;
  openJoinPanel(): void;
  closeJoinPanel(): void;
  joinRoom(roomIdOrIp: string): void;
  sendMessage(msg: NetMessage): void;
  disconnect(notify?: boolean): void;
  onPeerConnected?: () => void;
  onPeerDisconnected?: (reason: string) => void;
  onConnectFailed?: (reason: string) => void;
  onMessageReceived?: (msg: NetMessage) => void;
}

export interface MatchManagerDeps {
  ball: BallPhysics;
  ballVisual?: BallVisualAdapter | null;
  court?: CourtVisualAdapter | null;
  camera?: CameraAdapter | null;
  p0: TennisPlayerController;
  p1: TennisPlayerController;
  ai: TennisAIController;
  input: SwipeInputController;
  net?: NetworkAdapter | null;
  audio?: AudioAdapter | null;
}

/**
 * Host-authoritative tennis match manager with full ITF rules ported 1:1 from Unity
 * AceRally.Gameplay.TennisMatchManager.
 */
export class TennisMatchManager {
  role: NetworkRole = NetworkRole.OfflineAI;
  phase: MatchPhase = MatchPhase.ReadyOverlay;
  selectedFormat: MatchFormat = MatchFormat.Tiebreak7;
  score: MatchScoreState = createMatchScoreState(MatchFormat.Tiebreak7, 0);
  lastTelemetry: ShotTelemetry = {
    hasData: false,
    hitterIndex: 0,
    speedKmh: 0,
    aimAngleDeg: 0,
    shotType: ShotType.Drive,
    quality: HitQuality.Perfect,
    verdict: '',
    isOutOrFault: false
  };
  activeCallout = '';
  activeCalloutColor = '#ffffff';
  calloutTimer = 0;
  rematchRequestedByLocal = false;
  rallyHitCount = 0;
  activeRoomId = '';

  onConnectionError?: (err: string) => void;
  onStateChanged?: () => void;

  private ball: BallPhysics;
  private ballVisual: BallVisualAdapter | null;
  private court: CourtVisualAdapter | null;
  private camera: CameraAdapter | null;
  private p0: TennisPlayerController;
  private p1: TennisPlayerController;
  private ai: TennisAIController;
  private input: SwipeInputController;
  private net: NetworkAdapter | null;
  private audio: AudioAdapter | null;

  private phaseTimer = 0;
  private snapshotTimer = 0;
  private clientInputTimer = 0;
  private tickCount = 0;
  private pointEndedDuringFlight = false;
  private serveReturnPending = false;
  private firstBounceJudgedForShot = false;
  private isLocalTossing = false;
  private clientIsServingToss = false;
  private hostServeResetGraceTimer = 0;
  private clientTossGraceTimer = 0;
  private clientServeReleaseCooldown = 0;
  private lastServeFirstBouncePos: Vec3 = vec3(0, 0.04, 4.2);
  private lastServeSpeedKmh = 0;

  private hasBufferedShot = false;
  private bufferedShot: SwipeShotCommand | null = null;
  private bufferedShotTimer = 0;

  private hostRoomName = 'Ace Rally 房间';

  // Title screen silent warmup rally state
  private titleWarmupResetTimer = 0;
  private titleHitCooldown0 = 0;
  private titleHitCooldown1 = 0;
  private titleRng = new SeededRng(1337);

  constructor(deps: MatchManagerDeps) {
    this.ball = deps.ball;
    this.ballVisual = deps.ballVisual ?? null;
    this.court = deps.court ?? null;
    this.camera = deps.camera ?? null;
    this.p0 = deps.p0;
    this.p1 = deps.p1;
    this.ai = deps.ai;
    this.input = deps.input;
    this.net = deps.net ?? null;
    this.audio = deps.audio ?? null;

    this.ball.onGroundBounce = (pos) => this.handleBallBounce(pos);
    this.ball.onNetHit = (pos, isCord) => this.handleBallNetHit(pos, isCord);

    this.input.onServeTossStarted = (st) => this.handleLocalServeTossStarted(st);
    this.input.onShotReleased = (cmd) => this.handleLocalShotReleased(cmd);
    this.input.setServeTossApexEvaluator(() => this.evaluateServeApexNorm());

    this.p0.onSlideStarted = () => this.audio?.playClaySlide();
    this.p1.onSlideStarted = () => this.audio?.playClaySlide();

    if (this.net) {
      this.net.onPeerConnected = () => this.handlePeerConnected();
      this.net.onPeerDisconnected = (r) => this.handlePeerDisconnected(r);
      this.net.onConnectFailed = (r) => this.handleConnectFailed(r);
      this.net.onMessageReceived = (m) => this.handleMessageReceived(m);
    }

    this.enterReadyOverlay();
    this.updateLocalPlayerVisualRings();
  }

  get localPlayerIndex(): number {
    return this.role === NetworkRole.LanClient ? 1 : 0;
  }

  getLocalPlayer(): TennisPlayerController {
    return this.localPlayerIndex === 0 ? this.p0 : this.p1;
  }

  getRemotePlayer(): TennisPlayerController {
    return this.localPlayerIndex === 0 ? this.p1 : this.p0;
  }

  isLocalServer(): boolean {
    return this.score.serverIndex === this.localPlayerIndex;
  }

  canLocalSwingInput(): boolean {
    return (
      this.phase === MatchPhase.InRally ||
      ((this.phase === MatchPhase.ServeReady || this.phase === MatchPhase.ServeToss) &&
        this.isLocalServer() &&
        this.clientServeReleaseCooldown <= 0)
    );
  }

  get countdownRemaining(): number {
    return this.phaseTimer;
  }

  private updateLocalPlayerVisualRings(): void {
    this.p0.visual?.setReachRingVisible(this.localPlayerIndex === 0);
    this.p1.visual?.setReachRingVisible(this.localPlayerIndex === 1);
  }

  setFormat(format: MatchFormat): void {
    this.selectedFormat = format;
    if (this.phase === MatchPhase.ReadyOverlay) {
      resetScore(this.score, format, 0);
    }
    this.onStateChanged?.();
  }

  startOfflineAI(): void {
    this.cleanupNetwork();
    this.role = NetworkRole.OfflineAI;
    this.updateLocalPlayerVisualRings();
    this.camera?.setSide(0, false);
    this.beginNewMatch();
  }

  startLanHost(roomName = 'Ace Rally 房间'): void {
    this.cleanupNetwork();
    this.role = NetworkRole.LanHost;
    this.updateLocalPlayerVisualRings();
    this.hostRoomName = roomName.trim() || 'Ace Rally 房间';
    this.camera?.setSide(0, true);

    this.phase = MatchPhase.WaitingForOpponent;
    resetScore(this.score, this.selectedFormat, 0);
    this.positionPlayersForServe();
    this.holdBallForServer();
    this.updateServiceBoxVisual();

    if (this.net) {
      this.activeRoomId = this.net.startHost(this.hostRoomName, this.selectedFormat);
    }
    this.showCallout('等待好友加入...', '#ffeb8c', 2.5);
    this.onStateChanged?.();
  }

  openJoinPanel(): void {
    this.net?.openJoinPanel();
    this.onStateChanged?.();
  }

  closeJoinPanel(): void {
    this.net?.closeJoinPanel();
  }

  joinLanRoom(target: string): void {
    this.cleanupNetwork();
    this.role = NetworkRole.LanClient;
    this.updateLocalPlayerVisualRings();
    this.camera?.setSide(1, true);
    this.phase = MatchPhase.WaitingForOpponent;
    this.showCallout(`正在连接 ${target}...`, '#bfebff', 4.0);
    this.net?.joinRoom(target);
    this.onStateChanged?.();
  }

  returnToMenu(): void {
    this.cleanupNetwork();
    this.role = NetworkRole.OfflineAI;
    this.activeRoomId = '';
    this.camera?.setSide(0, true);
    this.enterReadyOverlay();
    this.updateLocalPlayerVisualRings();
  }

  requestRematch(): void {
    if (this.role === NetworkRole.LanClient) {
      this.rematchRequestedByLocal = true;
      this.net?.sendMessage({ type: 'rematch' });
      this.showCallout('已发送重开请求', '#b3f2ff', 2.0);
      this.onStateChanged?.();
      return;
    }

    if (this.role === NetworkRole.LanHost && this.net?.isConnected) {
      this.net.sendMessage({
        type: 'match_start',
        data: {
          format: this.selectedFormat,
          initialServer: 0,
          roomName: this.hostRoomName
        }
      });
    }
    this.beginNewMatch();
  }

  toggleAutoFootwork(): void {
    const local = this.getLocalPlayer();
    local.autoFootworkEnabled = !local.autoFootworkEnabled;
    this.showCallout(
      local.autoFootworkEnabled ? '辅助跑位: 已开启' : '辅助跑位: 已关闭 (纯WASD)',
      '#f2f2d9',
      1.5
    );
    this.onStateChanged?.();
  }

  evaluateServeApexNorm(): number {
    if (this.phase !== MatchPhase.ServeToss || !this.ball.isActive) return 0.55;
    if (this.ball.position.y >= 2.72 && Math.abs(this.ball.velocity.y) <= 2.35) {
      return 1.0;
    }
    const hNorm = inverseLerp(
      CourtConstants.ServeMinTossY,
      CourtConstants.ServeMaxTossY,
      this.ball.position.y
    );
    return clamp(hNorm, 0.25, 0.8);
  }

  private cleanupNetwork(): void {
    this.net?.disconnect(false);
    this.input.cancelCharge();
    this.hasBufferedShot = false;
    this.bufferedShot = null;
    this.rematchRequestedByLocal = false;
    this.isLocalTossing = false;
    this.clientIsServingToss = false;
    this.clientServeReleaseCooldown = 0;
  }

  private enterReadyOverlay(): void {
    this.phase = MatchPhase.ReadyOverlay;
    resetScore(this.score, this.selectedFormat, 0);
    this.p0.resetToBaseline();
    this.p1.resetToBaseline();
    this.p0.visual?.setReachRingVisible(false);
    this.p1.visual?.setReachRingVisible(false);
    this.ballVisual?.clearMarks();
    this.ballVisual?.setPredictorVisible(false, vec3(), false);
    this.ballVisual?.setServeApexGlow(false, vec3(), 0);
    this.court?.setTargetServiceBox(false, 1, true, 0);
    this.court?.setAimVisualVisible(false, vec3(), vec3(), 0, ShotType.Drive);
    this.lastTelemetry = {
      hasData: false,
      hitterIndex: 0,
      speedKmh: 0,
      aimAngleDeg: 0,
      shotType: ShotType.Drive,
      quality: HitQuality.Perfect,
      verdict: '',
      isOutOrFault: false
    };
    this.activeCallout = '';
    this.startTitleWarmupRally();
    this.onStateChanged?.();
  }

  private startTitleWarmupRally(): void {
    this.p0.placeAt(vec3(-1.6, 0, -10.8));
    this.p1.placeAt(vec3(1.6, 0, 10.8));
    this.p0.isCharging = false;
    this.p1.isCharging = false;
    this.p0.isServingTossPose = false;
    this.p1.isServingTossPose = false;
    this.titleHitCooldown0 = 0.4;
    this.titleHitCooldown1 = 0.25;
    this.titleWarmupResetTimer = 0.55;

    const startPos = vec3(-1.35, 1.15, -10.4);
    const aim = vec2Norm({ x: 2.2 - startPos.x, y: 7.8 - startPos.z });
    const shot = SwipeShotCalculator.calculateShot(
      startPos,
      this.p0.position,
      1,
      aim,
      0.62,
      ShotType.Drive,
      false
    );
    this.ball.launch(startPos, shot.launchVelocity, shot.topspin, 0, shot.resolvedType);
  }

  private tryTitleWarmupHit(player: TennisPlayerController, isP0: boolean): void {
    const cd = isP0 ? this.titleHitCooldown0 : this.titleHitCooldown1;
    if (cd > 0 || !this.ball.isActive) return;
    if (this.ball.lastHitterIndex === player.playerIndex || !this.ball.hasCrossedNetSinceHit) return;
    if (this.ball.bouncesSinceHit < 1) return;
    if (!TennisPlayerController.isBallInReach(this.ball.position, player.position, 0.45)) return;

    if (isP0) this.titleHitCooldown0 = 0.45;
    else this.titleHitCooldown1 = 0.45;

    const fwdSign = player.forwardZSign;
    const targetSide = player.position.x >= 0 ? -1 : 1;
    const targetX = targetSide * this.titleRng.range(1.8, 2.8);
    const targetZ = fwdSign * this.titleRng.range(7.4, 8.6);
    const aim = vec2Norm({ x: targetX - this.ball.position.x, y: targetZ - this.ball.position.z });
    const shotType = this.titleRng.next() < 0.2 ? ShotType.Slice : ShotType.Drive;
    const power = this.titleRng.range(0.6, 0.66);

    const res = SwipeShotCalculator.calculateShot(
      this.ball.position,
      player.position,
      fwdSign,
      aim,
      power,
      shotType,
      false
    );
    this.ball.launch(
      this.ball.position,
      res.launchVelocity,
      res.topspin,
      player.playerIndex,
      res.resolvedType
    );

    const isForehand = TennisMatchManager.isForehandSide(this.ball.position, player);
    player.triggerSwingVisual(isForehand, false, res.resolvedType, power);
    player.visual?.triggerVisualHitStop(CourtConstants.VisualHitStopDuration);
    this.ballVisual?.spawnHitBurst(this.ball.position, res.quality, res.resolvedType);
    this.ballVisual?.triggerImpactJuice(
      this.ball.position,
      res.launchVelocity,
      res.quality,
      res.resolvedType
    );
  }

  private beginNewMatch(): void {
    resetScore(this.score, this.selectedFormat, 0);
    this.rallyHitCount = 0;
    this.lastTelemetry = {
      hasData: false,
      hitterIndex: 0,
      speedKmh: 0,
      aimAngleDeg: 0,
      shotType: ShotType.Drive,
      quality: HitQuality.Perfect,
      verdict: '',
      isOutOrFault: false
    };
    this.rematchRequestedByLocal = false;
    this.ballVisual?.clearMarks();
    this.hasBufferedShot = false;
    this.bufferedShot = null;
    this.isLocalTossing = false;
    this.clientIsServingToss = false;

    this.prepareNextPoint(true);
    this.phase = MatchPhase.Countdown;
    this.phaseTimer = 1.6;
    this.showCallout('比赛开始!', '#ffeb59', 1.4);
    this.audio?.playCountdownTick(false);
    this.onStateChanged?.();
  }

  private prepareNextPoint(resetPlayers: boolean): void {
    this.pointEndedDuringFlight = false;
    this.serveReturnPending = false;
    this.firstBounceJudgedForShot = false;
    this.rallyHitCount = 0;
    this.hasBufferedShot = false;
    this.bufferedShot = null;
    this.isLocalTossing = false;
    this.clientIsServingToss = false;
    this.clientServeReleaseCooldown = 0;
    this.input.cancelCharge();

    if (resetPlayers) {
      this.positionPlayersForServe();
      this.hostServeResetGraceTimer = 0.18;
    }
    this.p0.setCelebrating(false);
    this.p1.setCelebrating(false);
    this.ai.resetForPoint();
    this.holdBallForServer();
    this.updateServiceBoxVisual();
  }

  private positionPlayersForServe(): void {
    const server = this.score.serverIndex;
    const serverFwd = server === 0 ? 1 : -1;
    const serverSideX = (this.score.isDeuceSide ? 1 : -1) * serverFwd;
    const serverSideSign = server === 0 ? -1 : 1;
    const recvSideSign = -serverSideSign;

    const serverPos = vec3(
      serverSideX * CourtConstants.ServeStartX,
      0,
      serverSideSign * CourtConstants.ServeStartZ
    );
    const recvPos = vec3(
      -serverSideX * 2.55,
      0,
      recvSideSign * (CourtConstants.PlayerBaselineZ + 0.1)
    );

    if (server === 0) {
      this.p0.placeAt(serverPos);
      this.p1.placeAt(recvPos);
    } else {
      this.p1.placeAt(serverPos);
      this.p0.placeAt(recvPos);
    }
  }

  private holdBallForServer(): void {
    const server = this.score.serverIndex === 0 ? this.p0 : this.p1;
    const holdPos = vec3(
      server.position.x + server.forwardZSign * 0.35,
      1.12,
      server.position.z + server.forwardZSign * 0.42
    );
    this.ball.setHeldState(holdPos, this.score.serverIndex);
  }

  private updateServiceBoxVisual(): void {
    const showBox =
      this.phase === MatchPhase.ServeReady ||
      this.phase === MatchPhase.ServeToss ||
      this.phase === MatchPhase.Countdown;
    if (showBox) {
      const recvSideSign = this.score.serverIndex === 0 ? 1 : -1;
      this.court?.setTargetServiceBox(
        true,
        recvSideSign,
        this.score.isDeuceSide,
        this.score.serverIndex
      );
    } else {
      this.court?.setTargetServiceBox(false, 1, true, 0);
    }
  }

  /** Per-frame update (input, movement, visuals, camera). */
  update(dt: number): void {
    if (this.clientTossGraceTimer > 0) this.clientTossGraceTimer -= dt;
    if (this.clientServeReleaseCooldown > 0) this.clientServeReleaseCooldown -= dt;

    // Input updates every frame for crisp ground-aiming & charge response.
    if (this.phase !== MatchPhase.ReadyOverlay && this.phase !== MatchPhase.WaitingForOpponent) {
      this.input.update(dt);
    }

    if (this.phase === MatchPhase.ReadyOverlay) {
      this.court?.updateCrowd(dt, this.ball.position, this.ball.isActive);
      const toP0 = this.ball.isActive && this.ball.lastHitterIndex !== 0;
      const toP1 = this.ball.isActive && this.ball.lastHitterIndex !== 1;
      const p0Target = toP0
        ? this.ball.predictInterceptOnSide(-1, -10.6)
        : vec3(0, 0, -10.6);
      const p1Target = toP1 ? this.ball.predictInterceptOnSide(1, 10.6) : vec3(0, 0, 10.6);
      this.p0.updateAIMovement(dt, p0Target, 6.4, this.ball);
      this.p1.updateAIMovement(dt, p1Target, 6.4, this.ball);

      this.court?.setAimVisualVisible(false, vec3(), vec3(), 0, ShotType.Drive);
      this.ballVisual?.setPredictorVisible(false, vec3(), false);
      this.ballVisual?.setServeApexGlow(false, vec3(), 0);
      this.camera?.updateTitleCamera(dt, this.ball.position);
      this.ballVisual?.updateVisual(
        dt,
        this.ball.position,
        this.ball.velocity,
        this.ball.isActive,
        this.ball.lastShotType,
        this.ball.topspin
      );
      return;
    }

    if (this.calloutTimer > 0) {
      this.calloutTimer -= dt;
      if (this.calloutTimer <= 0) {
        this.activeCallout = '';
      }
    }

    const local = this.getLocalPlayer();
    const remote = this.getRemotePlayer();

    const canMove =
      this.phase === MatchPhase.ServeReady ||
      this.phase === MatchPhase.InRally ||
      this.phase === MatchPhase.Countdown;
    const localServingReady = this.phase === MatchPhase.ServeReady && this.isLocalServer();
    const ballIncomingToLocal =
      this.ball.isActive && this.ball.lastHitterIndex !== this.localPlayerIndex;

    local.isCharging = this.input.isCharging;
    local.isServingTossPose = this.phase === MatchPhase.ServeToss && this.isLocalServer();
    local.chargeShotType = this.input.currentShotType;
    local.chargePowerNorm = this.input.currentChargePower;
    local.updateLocalMovement(
      dt,
      this.camera,
      this.ball,
      localServingReady,
      this.score.isDeuceSide,
      canMove,
      ballIncomingToLocal
    );

    if (this.role === NetworkRole.LanHost || this.role === NetworkRole.LanClient) {
      remote.isServingTossPose = this.phase === MatchPhase.ServeToss && !this.isLocalServer();
      remote.updateRemoteSmoothing(dt, this.ball);
    } else if (this.role === NetworkRole.OfflineAI) {
      this.p1.isServingTossPose =
        this.phase === MatchPhase.ServeToss && this.score.serverIndex === 1;
    }

    this.court?.updateCrowd(dt, this.ball.position, this.ball.isActive);

    if (
      (this.phase === MatchPhase.ServeReady ||
        this.phase === MatchPhase.Countdown ||
        this.phase === MatchPhase.WaitingForOpponent) &&
      !this.ball.isActive
    ) {
      this.holdBallForServer();
    }

    const showAim =
      this.phase === MatchPhase.InRally ||
      (this.phase === MatchPhase.ServeReady && this.isLocalServer()) ||
      (this.phase === MatchPhase.ServeToss && this.isLocalServer());
    this.court?.setAimVisualVisible(
      showAim,
      vec3(local.position.x, 0.05, local.position.z),
      this.input.currentGroundTargetPoint,
      this.input.isCharging ? this.input.currentChargePower : 0,
      this.input.currentShotType
    );

    this.updateBounceDepthPredictor();

    const showApexHalo =
      this.phase === MatchPhase.ServeToss && this.isLocalServer() && this.ball.isActive;
    this.ballVisual?.setServeApexGlow(
      showApexHalo,
      this.ball.position,
      showApexHalo ? this.evaluateServeApexNorm() : 0
    );

    // Buffered shot window check.
    if (this.hasBufferedShot && this.bufferedShot) {
      this.bufferedShotTimer -= dt;
      if (this.bufferedShotTimer <= 0) {
        this.hasBufferedShot = false;
        this.bufferedShot = null;
      } else if (this.phase === MatchPhase.InRally) {
        if (this.role === NetworkRole.LanClient) {
          const clientForgiveness =
            CourtConstants.ClientLatencyReachForgiveness +
            (local.isSliding ? CourtConstants.SlideReachBonus : 0);
          if (
            TennisPlayerController.isBallInReach(
              this.ball.position,
              local.position,
              clientForgiveness
            )
          ) {
            const cmd = this.bufferedShot;
            this.hasBufferedShot = false;
            this.bufferedShot = null;
            local.triggerSwingVisual(
              TennisMatchManager.isForehandSide(this.ball.position, local),
              false,
              cmd.shotType,
              clamp01(cmd.rawPower)
            );
            this.net?.sendMessage({ type: 'client_swipe', data: cmd });
          }
        } else if (this.tryExecuteAuthoritativeShot(this.localPlayerIndex, this.bufferedShot, false)) {
          this.hasBufferedShot = false;
          this.bufferedShot = null;
        }
      }
    }

    // Client sends local movement input at 50 Hz.
    if (this.role === NetworkRole.LanClient && this.net?.isConnected) {
      this.clientInputTimer += dt;
      if (this.clientInputTimer >= CourtConstants.SnapshotSendInterval) {
        this.clientInputTimer = 0;
        this.net.sendMessage({
          type: 'client_input',
          data: {
            posX: local.position.x,
            posZ: local.position.z,
            velX: local.velocity.x,
            velZ: local.velocity.z,
            isCharging: this.input.isCharging,
            isServingToss: this.isLocalTossing,
            isSliding: local.isSliding
          }
        });
      }
    }

    this.camera?.updateCamera(dt, local.position);
    this.ballVisual?.updateVisual(
      dt,
      this.ball.position,
      this.ball.velocity,
      this.ball.isActive,
      this.ball.lastShotType,
      this.ball.topspin
    );
  }

  /** Fixed-step simulation (0.02s, matching Unity FixedUpdate). */
  fixedUpdate(dt: number): void {
    if (this.phase === MatchPhase.ReadyOverlay) {
      if (this.titleHitCooldown0 > 0) this.titleHitCooldown0 -= dt;
      if (this.titleHitCooldown1 > 0) this.titleHitCooldown1 -= dt;

      if (this.ball.isActive) {
        this.ball.stepSimulation(dt);
        this.tryTitleWarmupHit(this.p0, true);
        this.tryTitleWarmupHit(this.p1, false);
      }

      if (
        !this.ball.isActive ||
        this.ball.bouncesSinceHit >= 2 ||
        Math.abs(this.ball.position.z) > 14.5
      ) {
        this.titleWarmupResetTimer -= dt;
        if (this.titleWarmupResetTimer <= 0) {
          this.startTitleWarmupRally();
        }
      }
      return;
    }

    if (this.role === NetworkRole.LanClient) {
      if (this.ball.isActive) {
        this.ball.stepSimulation(dt);
      }
      return;
    }

    if (this.hostServeResetGraceTimer > 0) this.hostServeResetGraceTimer -= dt;
    this.tickCount++;

    switch (this.phase) {
      case MatchPhase.Countdown:
        this.phaseTimer -= dt;
        if (this.phaseTimer <= 0) {
          this.phase = MatchPhase.ServeReady;
          this.updateServiceBoxVisual();
          if (this.isLocalServer()) {
            const srvTxt =
              this.score.serveAttempt === 1
                ? '一发 · A/D移动 · 按住左键发球'
                : '二发 · 小心双误!';
            this.showCallout(
              srvTxt,
              this.score.serveAttempt === 1 ? '#fff2b3' : '#ffa64d',
              2.4
            );
          } else if (this.role === NetworkRole.LanHost) {
            this.showCallout(
              this.score.serveAttempt === 1 ? '对手一发' : '对手二发',
              '#d9ebff',
              1.8
            );
          }
          this.onStateChanged?.();
        }
        break;

      case MatchPhase.ServeReady:
        if (this.role === NetworkRole.OfflineAI && this.score.serverIndex === 1) {
          this.ai.tick(
            dt,
            this.phase,
            this.score,
            this.p1,
            this.p0,
            this.ball,
            () => this.beginServeToss(1),
            (cmd) => this.tryExecuteAuthoritativeShot(1, cmd, false)
          );
        }
        break;

      case MatchPhase.ServeToss:
        if (this.ball.isActive) {
          this.ball.stepSimulation(dt);
          if (
            this.ball.position.y <= 1.0 &&
            this.ball.velocity.y < 0 &&
            !this.pointEndedDuringFlight
          ) {
            this.isLocalTossing = false;
            this.clientIsServingToss = false;
            this.phase = MatchPhase.ServeReady;
            this.holdBallForServer();
          }
        }
        if (this.role === NetworkRole.OfflineAI && this.score.serverIndex === 1) {
          this.ai.tick(
            dt,
            this.phase,
            this.score,
            this.p1,
            this.p0,
            this.ball,
            () => this.beginServeToss(1),
            (cmd) => this.tryExecuteAuthoritativeShot(1, cmd, false)
          );
        }
        break;

      case MatchPhase.InRally:
        if (this.ball.isActive) {
          this.ball.stepSimulation(dt);
        } else if (!this.pointEndedDuringFlight) {
          if (
            this.ball.wasServeShot &&
            this.ball.hasCrossedNetSinceHit &&
            this.ball.bouncesSinceHit >= 1
          ) {
            this.awardPoint(
              this.ball.lastHitterIndex,
              PointEndReason.ServeAce,
              `ACE! ${Math.round(this.lastServeSpeedKmh)} km/h`,
              '#ffe62e',
              this.lastServeFirstBouncePos
            );
          } else {
            this.awardPoint(
              this.ball.lastHitterIndex,
              PointEndReason.WinnerDoubleBounce,
              '制胜分!',
              '#59ff8c',
              this.ball.position
            );
          }
        }

        if (this.role === NetworkRole.OfflineAI) {
          this.ai.tick(
            dt,
            this.phase,
            this.score,
            this.p1,
            this.p0,
            this.ball,
            () => this.beginServeToss(1),
            (cmd) => this.tryExecuteAuthoritativeShot(1, cmd, false)
          );
        }
        break;

      case MatchPhase.PointOver:
        if (this.ball.isActive) {
          this.ball.stepSimulation(dt);
        }
        this.phaseTimer -= dt;
        if (this.phaseTimer <= 0) {
          if (this.score.winnerIndex >= 0) {
            this.phase = MatchPhase.MatchOver;
            const localWon = this.score.winnerIndex === this.localPlayerIndex;
            this.showCallout(
              localWon ? '比赛胜利!' : '惜败! 再来一局',
              localWon ? '#ffe640' : '#ff8c73',
              10
            );
            (this.score.winnerIndex === 0 ? this.p0 : this.p1).setCelebrating(true);
            this.audio?.playPointWon(localWon);
          } else {
            this.prepareNextPoint(true);
            this.phase = MatchPhase.ServeReady;
            if (isMatchPointFor(this.score, 0) || isMatchPointFor(this.score, 1)) {
              this.showCallout('赛点!', '#ffd933', 2.2);
            } else if (this.score.serveAttempt === 2) {
              this.showCallout('二发!', '#ff9e47', 1.8);
            }
          }
          this.onStateChanged?.();
        }
        break;
    }

    // Host broadcasts 50 Hz snapshot.
    if (this.role === NetworkRole.LanHost && this.net?.isConnected) {
      this.snapshotTimer += dt;
      if (this.snapshotTimer >= CourtConstants.SnapshotSendInterval) {
        this.snapshotTimer = 0;
        const snap: StateSnapshotMessage = {
          tick: this.tickCount,
          phase: this.phase,
          phaseTimer: this.phaseTimer,
          p0Pos: { ...this.p0.position },
          p0Vel: { ...this.p0.velocity },
          p0Charging: this.p0.isCharging,
          p0Sliding: this.p0.isSliding,
          p1Pos: { ...this.p1.position },
          p1Vel: { ...this.p1.velocity },
          p1Charging: this.p1.isCharging,
          p1Sliding: this.p1.isSliding,
          ballPos: { ...this.ball.position },
          ballVel: { ...this.ball.velocity },
          ballTopspin: this.ball.topspin,
          ballActive: this.ball.isActive,
          ballLastHitter: this.ball.lastHitterIndex,
          score: cloneScore(this.score),
          rallyHitCount: this.rallyHitCount
        };
        this.net.sendMessage({ type: 'snapshot', data: snap });
      }
    }
  }

  private updateBounceDepthPredictor(): void {
    if (
      this.phase !== MatchPhase.InRally ||
      !this.ball.isActive ||
      this.ball.lastHitterIndex === this.localPlayerIndex ||
      this.ball.bouncesSinceHit >= 1
    ) {
      this.ballVisual?.setPredictorVisible(false, vec3(), false);
      return;
    }

    const sim = BallPhysics.simulateUntilFirstBounceOrNet(
      this.ball.position,
      this.ball.velocity,
      this.ball.topspin,
      3.2
    );
    if (sim.hitSomething && !sim.hitNet && sim.endPos.z * this.getLocalPlayer().sideSign > 0.1) {
      const inSingles =
        Math.abs(sim.endPos.x) <= CourtConstants.SinglesHalfWidth + CourtConstants.LineCallGenerosity &&
        Math.abs(sim.endPos.z) <= CourtConstants.CourtHalfLength + CourtConstants.LineCallGenerosity;
      this.ballVisual?.setPredictorVisible(true, sim.endPos, inSingles);
      return;
    }
    this.ballVisual?.setPredictorVisible(false, vec3(), false);
  }

  private handleLocalServeTossStarted(_shotType: ShotType): void {
    if (!this.isLocalServer() || this.phase !== MatchPhase.ServeReady) return;
    this.isLocalTossing = true;
    if (this.role === NetworkRole.LanClient) {
      const local = this.getLocalPlayer();
      const tossOrigin = vec3(
        local.position.x + local.forwardZSign * 0.3,
        1.35,
        local.position.z + local.forwardZSign * 0.4
      );
      this.ball.launchToss(tossOrigin, 7.2, this.localPlayerIndex);
      this.clientTossGraceTimer = 0.18;
      if (this.net?.isConnected) {
        this.net.sendMessage({
          type: 'client_input',
          data: {
            posX: local.position.x,
            posZ: local.position.z,
            velX: local.velocity.x,
            velZ: local.velocity.z,
            isCharging: true,
            isServingToss: true,
            isSliding: false
          }
        });
      }
    } else {
      this.beginServeToss(this.localPlayerIndex);
    }
  }

  beginServeToss(serverIndex: number): void {
    if (this.phase !== MatchPhase.ServeReady || this.score.serverIndex !== serverIndex) return;
    const server = serverIndex === 0 ? this.p0 : this.p1;
    const tossOrigin = vec3(
      server.position.x + server.forwardZSign * 0.3,
      1.35,
      server.position.z + server.forwardZSign * 0.4
    );
    this.ball.launchToss(tossOrigin, 7.2, serverIndex);
    this.phase = MatchPhase.ServeToss;
  }

  private handleLocalShotReleased(cmd: SwipeShotCommand): void {
    if (this.role === NetworkRole.LanClient) {
      if (
        (this.phase === MatchPhase.ServeReady || this.phase === MatchPhase.ServeToss) &&
        this.isLocalServer()
      ) {
        this.isLocalTossing = false;
        this.clientServeReleaseCooldown = 0.25;
        this.getLocalPlayer().triggerSwingVisual(true, true, ShotType.Serve, clamp01(cmd.rawPower));
        this.net?.sendMessage({ type: 'client_swipe', data: cmd });
      } else if (this.phase === MatchPhase.InRally) {
        const local = this.getLocalPlayer();
        const clientForgiveness =
          CourtConstants.ClientLatencyReachForgiveness +
          (local.isSliding ? CourtConstants.SlideReachBonus : 0);
        if (
          this.ball.isActive &&
          this.ball.lastHitterIndex !== this.localPlayerIndex &&
          TennisPlayerController.isBallInReach(
            this.ball.position,
            local.position,
            clientForgiveness
          )
        ) {
          local.triggerSwingVisual(
            TennisMatchManager.isForehandSide(this.ball.position, local),
            false,
            cmd.shotType,
            clamp01(cmd.rawPower)
          );
          this.net?.sendMessage({ type: 'client_swipe', data: cmd });
        } else {
          this.hasBufferedShot = true;
          this.bufferedShot = cmd;
          this.bufferedShotTimer = CourtConstants.SwingBufferSeconds;
        }
      }
      return;
    }

    if (!this.tryExecuteAuthoritativeShot(this.localPlayerIndex, cmd, false)) {
      if (this.phase === MatchPhase.InRally) {
        this.hasBufferedShot = true;
        this.bufferedShot = cmd;
        this.bufferedShotTimer = CourtConstants.SwingBufferSeconds;
      }
    }
  }

  tryExecuteAuthoritativeShot(
    playerIndex: number,
    cmd: SwipeShotCommand,
    isRemoteClient: boolean
  ): boolean {
    const hitter = playerIndex === 0 ? this.p0 : this.p1;

    // Serving
    if (
      (this.phase === MatchPhase.ServeReady || this.phase === MatchPhase.ServeToss) &&
      this.score.serverIndex === playerIndex
    ) {
      const tossY = lerp(
        CourtConstants.ServeMinTossY,
        CourtConstants.ServeMaxTossY,
        clamp01(cmd.tossHeightNorm)
      );
      const contactPos = vec3(
        hitter.position.x + hitter.forwardZSign * 0.25,
        clamp(
          this.phase === MatchPhase.ServeToss ? Math.max(this.ball.position.y, 2.25) : tossY,
          2.15,
          3.05
        ),
        hitter.position.z + hitter.forwardZSign * 0.35
      );

      const res = SwipeShotCalculator.calculateShot(
        contactPos,
        hitter.position,
        hitter.forwardZSign,
        cmd.worldAimDirXZ,
        cmd.rawPower,
        cmd.shotType === ShotType.Slice ? ShotType.Slice : ShotType.Serve,
        true,
        cmd.tossHeightNorm
      );

      this.ball.launch(contactPos, res.launchVelocity, res.topspin, playerIndex, ShotType.Serve);
      this.lastServeSpeedKmh = res.speedKmh;
      this.lastServeFirstBouncePos = vec3(0, 0.04, hitter.forwardZSign * 4.2);
      this.phase = MatchPhase.InRally;
      this.pointEndedDuringFlight = false;
      this.serveReturnPending = true;
      this.firstBounceJudgedForShot = false;
      this.rallyHitCount = 1;
      this.isLocalTossing = false;
      this.clientIsServingToss = false;
      this.updateServiceBoxVisual();

      hitter.triggerSwingVisual(true, true, ShotType.Serve, clamp01(cmd.rawPower));
      hitter.visual?.triggerVisualHitStop(CourtConstants.VisualHitStopDuration);
      this.ballVisual?.spawnHitBurst(contactPos, res.quality, ShotType.Serve);
      this.ballVisual?.triggerImpactJuice(
        contactPos,
        res.launchVelocity,
        res.quality,
        ShotType.Serve
      );
      this.audio?.playRacketHit(res.quality, ShotType.Serve);

      if (cmd.tossHeightNorm >= 0.9) {
        this.showCallout('完美发球!', '#ffeb33', 0.95);
        this.camera?.addImpactShake(0.22);
      } else if (res.quality === HitQuality.Perfect) {
        this.camera?.addImpactShake(0.14);
      }

      this.recordShotTelemetry(playerIndex, res, '飞行中...');
      this.broadcastEvent({
        kind: GameEventKind.Hit,
        playerIndex,
        pos: contactPos,
        vel: res.launchVelocity,
        topspin: res.topspin,
        speedKmh: res.speedKmh,
        aimAngleDeg: res.aimAngleDeg,
        quality: res.quality,
        shotType: ShotType.Serve,
        flag: true,
        flag2: true,
        winnerIndex: -1,
        reason: PointEndReason.None,
        callout: '',
        score: cloneScore(this.score)
      });
      return true;
    }

    // Rally groundstroke / volley / smash
    if (this.phase !== MatchPhase.InRally || !this.ball.isActive) return false;
    if (this.ball.lastHitterIndex === playerIndex) return false;
    if (!this.ball.hasCrossedNetSinceHit) return false;

    // ITF rule: volley on serve return is not allowed.
    if (this.serveReturnPending && this.ball.bouncesSinceHit === 0) {
      if (playerIndex === this.localPlayerIndex) {
        this.showCallout('接发球须等落地!', '#ffcc66', 1.0);
      }
      return false;
    }

    const forgiveness =
      (isRemoteClient ? CourtConstants.ClientLatencyReachForgiveness : 0) +
      (hitter.isSliding ? CourtConstants.SlideReachBonus : 0);
    if (!TennisPlayerController.isBallInReach(this.ball.position, hitter.position, forgiveness)) {
      return false;
    }

    const ballContact = { ...this.ball.position };
    const req = cmd.shotType === ShotType.Serve ? ShotType.Drive : cmd.shotType;
    const shotRes = SwipeShotCalculator.calculateShot(
      ballContact,
      hitter.position,
      hitter.forwardZSign,
      cmd.worldAimDirXZ,
      cmd.rawPower,
      req,
      false
    );

    this.ball.launch(
      ballContact,
      shotRes.launchVelocity,
      shotRes.topspin,
      playerIndex,
      shotRes.resolvedType
    );
    this.serveReturnPending = false;
    this.firstBounceJudgedForShot = false;
    this.rallyHitCount++;

    const isForehand = TennisMatchManager.isForehandSide(ballContact, hitter);
    hitter.triggerSwingVisual(isForehand, false, shotRes.resolvedType, clamp01(cmd.rawPower));
    hitter.visual?.triggerVisualHitStop(CourtConstants.VisualHitStopDuration);
    this.ballVisual?.spawnHitBurst(ballContact, shotRes.quality, shotRes.resolvedType);
    this.ballVisual?.triggerImpactJuice(
      ballContact,
      shotRes.launchVelocity,
      shotRes.quality,
      shotRes.resolvedType
    );
    this.audio?.playRacketHit(shotRes.quality, shotRes.resolvedType);
    if (shotRes.resolvedType === ShotType.Smash) this.camera?.addImpactShake(0.24);
    else if (shotRes.quality === HitQuality.Perfect) this.camera?.addImpactShake(0.1);

    this.recordShotTelemetry(playerIndex, shotRes, '飞行中...');
    this.broadcastEvent({
      kind: GameEventKind.Hit,
      playerIndex,
      pos: ballContact,
      vel: shotRes.launchVelocity,
      topspin: shotRes.topspin,
      speedKmh: shotRes.speedKmh,
      aimAngleDeg: shotRes.aimAngleDeg,
      quality: shotRes.quality,
      shotType: shotRes.resolvedType,
      flag: isForehand,
      flag2: false,
      winnerIndex: -1,
      reason: PointEndReason.None,
      callout: '',
      score: cloneScore(this.score)
    });
    return true;
  }

  private handleBallNetHit(pos: Vec3, isCordClip: boolean): void {
    if (this.phase === MatchPhase.ReadyOverlay) return;
    this.audio?.playNetHit(isCordClip);
    if (this.role === NetworkRole.LanClient) return;

    this.broadcastEvent({
      kind: GameEventKind.NetHit,
      playerIndex: -1,
      pos,
      vel: vec3(),
      topspin: 0,
      speedKmh: 0,
      aimAngleDeg: 0,
      quality: HitQuality.Perfect,
      shotType: ShotType.Drive,
      flag: isCordClip,
      flag2: false,
      winnerIndex: -1,
      reason: PointEndReason.None,
      callout: '',
      score: cloneScore(this.score)
    });

    if (this.phase !== MatchPhase.InRally || this.pointEndedDuringFlight) return;

    if (!isCordClip) {
      const hitter = this.ball.lastHitterIndex;
      const opponent = 1 - hitter;
      if (this.ball.wasServeShot) {
        this.handleServeFault(hitter, PointEndReason.ServeFaultNet, '发球下网');
      } else {
        this.updateLastVerdict('下网', true);
        this.awardPoint(opponent, PointEndReason.HitNet, '下网!', '#ff6b61');
      }
    } else if (this.ball.wasServeShot) {
      this.showCallout('擦网...', '#ffe666', 0.9);
    }
  }

  private handleBallBounce(pos: Vec3): void {
    if (this.phase === MatchPhase.ReadyOverlay) return;
    this.audio?.playClayBounce(
      Math.sqrt(
        this.ball.velocity.x ** 2 + this.ball.velocity.y ** 2 + this.ball.velocity.z ** 2
      )
    );
    if (this.role === NetworkRole.LanClient) return;
    if (this.phase !== MatchPhase.InRally || this.pointEndedDuringFlight) {
      this.ballVisual?.spawnBounceMark(pos, true);
      return;
    }

    const hitter = this.ball.lastHitterIndex;
    const opponent = 1 - hitter;
    const expectedSideSign = hitter === 0 ? 1 : -1;

    // Bounced before crossing net on hitter's own side!
    if (!this.ball.hasCrossedNetSinceHit) {
      this.ballVisual?.spawnBounceMark(pos, false);
      this.emitBounceEvent(pos, false, PointEndReason.HitNet);
      if (this.ball.wasServeShot) {
        this.handleServeFault(hitter, PointEndReason.ServeFaultNet, '发球未过网');
      } else {
        this.updateLastVerdict('未过网', true);
        this.awardPoint(opponent, PointEndReason.HitNet, '未过网!', '#ff6b61');
      }
      return;
    }

    if (this.ball.bouncesSinceHit === 1 && !this.firstBounceJudgedForShot) {
      this.firstBounceJudgedForShot = true;

      if (this.ball.wasServeShot) {
        const inBox = TennisMatchManager.isPointInServiceBox(
          pos,
          this.score.serverIndex,
          this.score.isDeuceSide
        );
        this.ballVisual?.spawnBounceMark(pos, inBox);
        this.emitBounceEvent(
          pos,
          inBox,
          inBox ? PointEndReason.None : PointEndReason.ServeFaultOut
        );

        if (inBox) {
          if (this.ball.hasClippedNetCordSinceHit) {
            this.updateLastVerdict('擦网重发 LET', false);
            this.triggerServeLet();
          } else {
            this.lastServeFirstBouncePos = { ...pos };
            this.updateLastVerdict('发球界内', false);
          }
        } else {
          this.handleServeFault(hitter, PointEndReason.ServeFaultOut, '发球出界');
        }
        return;
      }

      const absX = Math.abs(pos.x);
      const absZ = pos.z * expectedSideSign;
      const wideOut =
        absX > CourtConstants.SinglesHalfWidth + CourtConstants.LineCallGenerosity;
      const longOut =
        absZ > CourtConstants.CourtHalfLength + CourtConstants.LineCallGenerosity || absZ <= 0;
      const isIn = !wideOut && !longOut;

      this.ballVisual?.spawnBounceMark(pos, isIn);
      const outReason = longOut
        ? PointEndReason.OutLong
        : wideOut
          ? PointEndReason.OutWide
          : PointEndReason.None;
      this.emitBounceEvent(pos, isIn, outReason);

      if (!isIn) {
        const call = longOut ? '出界 · 长球!' : '出界 · 偏宽!';
        this.updateLastVerdict(longOut ? '长球出界' : '偏宽出界', true);
        this.awardPoint(opponent, outReason, call, '#ff6159');
      } else {
        this.updateLastVerdict('界内', false);
      }
    } else if (this.ball.bouncesSinceHit >= 2) {
      this.ballVisual?.spawnBounceMark(pos, true);
      this.emitBounceEvent(pos, true, PointEndReason.WinnerDoubleBounce);
      if (this.ball.wasServeShot) {
        this.awardPoint(
          hitter,
          PointEndReason.ServeAce,
          `ACE! ${Math.round(this.lastServeSpeedKmh)} km/h`,
          '#ffe62e',
          this.lastServeFirstBouncePos
        );
      } else {
        this.awardPoint(hitter, PointEndReason.WinnerDoubleBounce, '制胜分!', '#59ff8c', pos);
      }
    }
  }

  private handleServeFault(
    serverIndex: number,
    faultReason: PointEndReason,
    faultLabel: string
  ): void {
    this.pointEndedDuringFlight = true;
    if (this.score.serveAttempt === 1) {
      this.score.serveAttempt = 2;
      this.updateLastVerdict(`${faultLabel} (二发)`, true);
      this.showCallout(`${faultLabel}! 二发`, '#ffa647', 1.7);
      this.audio?.playFaultOut();
      this.phase = MatchPhase.PointOver;
      this.phaseTimer = 1.5;
      this.emitPointEndEvent(-1, faultReason, `${faultLabel}! 二发`);
    } else {
      this.updateLastVerdict('双误失分', true);
      this.awardPoint(1 - serverIndex, PointEndReason.ServeDoubleFault, '双误!', '#ff524d');
    }
    this.onStateChanged?.();
  }

  private triggerServeLet(): void {
    this.pointEndedDuringFlight = true;
    this.showCallout('擦网重发 LET!', '#ffe659', 1.6);
    this.audio?.playNetHit(true);
    this.phase = MatchPhase.PointOver;
    this.phaseTimer = 1.4;
    this.emitPointEndEvent(-1, PointEndReason.ServeLet, '擦网重发 LET!');
    this.onStateChanged?.();
  }

  private awardPoint(
    winnerIndex: number,
    reason: PointEndReason,
    callout: string,
    color: string,
    fxPos: Vec3 = vec3()
  ): void {
    this.pointEndedDuringFlight = true;
    this.applyScorePoint(winnerIndex);
    this.phase = MatchPhase.PointOver;
    this.phaseTimer = reason === PointEndReason.ServeAce ? 2.25 : 1.85;
    this.showCallout(callout, color, this.phaseTimer);

    if (reason === PointEndReason.ServeAce) {
      this.ballVisual?.spawnAceCelebration(fxPos);
      this.audio?.playAceFanfare();
      this.camera?.addImpactShake(0.3);
      this.court?.triggerCrowdCheer(3.2);
      (winnerIndex === 0 ? this.p0 : this.p1).setCelebrating(true);
    } else if (reason === PointEndReason.WinnerDoubleBounce) {
      this.audio?.playPointWon(winnerIndex === this.localPlayerIndex);
      this.court?.triggerCrowdCheer(2.6);
    } else {
      this.audio?.playFaultOut();
      this.court?.triggerCrowdCheer(1.2);
    }

    this.emitPointEndEvent(winnerIndex, reason, callout, fxPos);
    this.onStateChanged?.();
  }

  private applyScorePoint(winnerIndex: number): void {
    this.score.serveAttempt = 1;
    if (this.score.format === MatchFormat.Tiebreak7) {
      if (winnerIndex === 0) this.score.p0Points++;
      else this.score.p1Points++;

      const total = this.score.p0Points + this.score.p1Points;
      if (this.score.p0Points >= 7 && this.score.p0Points - this.score.p1Points >= 2) {
        this.score.winnerIndex = 0;
        return;
      }
      if (this.score.p1Points >= 7 && this.score.p1Points - this.score.p0Points >= 2) {
        this.score.winnerIndex = 1;
        return;
      }

      if (total % 2 === 1) {
        this.score.serverIndex = 1 - this.score.serverIndex;
      }
      this.score.isDeuceSide = total % 2 === 0;
    } else {
      if (winnerIndex === 0) this.score.p0Points++;
      else this.score.p1Points++;

      const own = winnerIndex === 0 ? this.score.p0Points : this.score.p1Points;
      const opp = winnerIndex === 0 ? this.score.p1Points : this.score.p0Points;
      if (own >= 4 && own - opp >= 2) {
        if (winnerIndex === 0) this.score.p0Games++;
        else this.score.p1Games++;
        this.score.p0Points = 0;
        this.score.p1Points = 0;
        this.score.serverIndex = 1 - this.score.serverIndex;
        this.score.isDeuceSide = true;

        if (this.score.p0Games >= 3) this.score.winnerIndex = 0;
        else if (this.score.p1Games >= 3) this.score.winnerIndex = 1;
      } else {
        this.score.isDeuceSide = (this.score.p0Points + this.score.p1Points) % 2 === 0;
      }
    }
  }

  static isPointInServiceBox(pos: Vec3, serverIndex: number, isDeuceSide: boolean): boolean {
    const fwdSign = serverIndex === 0 ? 1 : -1;
    const zTarget = pos.z * fwdSign;
    if (
      zTarget < -CourtConstants.LineCallGenerosity ||
      zTarget > CourtConstants.ServiceLineZ + CourtConstants.LineCallGenerosity
    ) {
      return false;
    }

    const targetBoxSideX = (isDeuceSide ? -1 : 1) * fwdSign;
    const minX =
      targetBoxSideX > 0
        ? -CourtConstants.LineCallGenerosity
        : -CourtConstants.SinglesHalfWidth - CourtConstants.LineCallGenerosity;
    const maxX =
      targetBoxSideX > 0
        ? CourtConstants.SinglesHalfWidth + CourtConstants.LineCallGenerosity
        : CourtConstants.LineCallGenerosity;
    return pos.x >= minX && pos.x <= maxX;
  }

  static isForehandSide(ballPos: Vec3, player: TennisPlayerController): boolean {
    const rightX = player.forwardZSign >= 0 ? 1 : -1;
    return (ballPos.x - player.position.x) * rightX >= -0.15;
  }

  private recordShotTelemetry(
    hitterIndex: number,
    res: ShotCalculationResult,
    verdict: string
  ): void {
    this.lastTelemetry = {
      hasData: true,
      hitterIndex,
      speedKmh: res.speedKmh,
      aimAngleDeg: res.aimAngleDeg,
      shotType: res.resolvedType,
      quality: res.quality,
      verdict,
      isOutOrFault: false
    };
  }

  private updateLastVerdict(verdict: string, isOutOrFault: boolean): void {
    if (!this.lastTelemetry.hasData) return;
    this.lastTelemetry.verdict = verdict;
    this.lastTelemetry.isOutOrFault = isOutOrFault;
  }

  private showCallout(text: string, color: string, duration: number): void {
    this.activeCallout = text;
    this.activeCalloutColor = color;
    this.calloutTimer = duration;
  }

  // ---- Network Handlers ----
  private handlePeerConnected(): void {
    if (this.role === NetworkRole.LanHost) {
      this.net?.sendMessage({
        type: 'match_start',
        data: {
          format: this.selectedFormat,
          initialServer: 0,
          roomName: this.hostRoomName
        }
      });
      this.beginNewMatch();
    } else if (this.role === NetworkRole.LanClient) {
      this.showCallout('已连接房主! 即将开打', '#73ff99', 1.8);
    }
    this.onStateChanged?.();
  }

  private handlePeerDisconnected(reason: string): void {
    if (this.phase !== MatchPhase.ReadyOverlay) {
      this.showCallout(reason, '#ff7373', 3.0);
      this.onConnectionError?.(reason);
      this.returnToMenu();
    }
  }

  private handleConnectFailed(reason: string): void {
    this.role = NetworkRole.OfflineAI;
    this.camera?.setSide(0, true);
    this.phase = MatchPhase.ReadyOverlay;
    this.showCallout(reason, '#ff7373', 3.5);
    this.onConnectionError?.(reason);
    this.onStateChanged?.();
  }

  handleMessageReceived(msg: NetMessage): void {
    switch (msg.type) {
      case 'match_start':
        if (this.role === NetworkRole.LanClient) {
          this.selectedFormat = msg.data.format;
          resetScore(this.score, msg.data.format, msg.data.initialServer);
          this.ballVisual?.clearMarks();
          this.rematchRequestedByLocal = false;
          this.phase = MatchPhase.Countdown;
          this.phaseTimer = 1.6;
          this.positionPlayersForServe();
          this.holdBallForServer();
          this.updateServiceBoxVisual();
          this.showCallout('比赛开始! 你在远端视角(已自动镜像)', '#ffeb59', 2.2);
          this.onStateChanged?.();
        }
        break;

      case 'client_input':
        if (this.role === NetworkRole.LanHost) {
          const ci = msg.data;
          if (!ci.isServingToss) {
            this.clientIsServingToss = false;
          }
          if (
            this.phase === MatchPhase.Countdown ||
            this.phase === MatchPhase.PointOver ||
            this.phase === MatchPhase.MatchOver ||
            this.hostServeResetGraceTimer > 0
          ) {
            break;
          }
          const clamped =
            this.phase === MatchPhase.ServeReady && this.score.serverIndex === 1
              ? TennisPlayerController.clampServePosition(
                  vec3(ci.posX, 0, ci.posZ),
                  1,
                  this.score.isDeuceSide
                )
              : TennisPlayerController.clampCourtPosition(vec3(ci.posX, 0, ci.posZ), 1);
          this.p1.applyRemoteTarget(clamped, vec3(ci.velX, 0, ci.velZ), ci.isCharging, ci.isSliding);
          if (
            ci.isServingToss &&
            !this.clientIsServingToss &&
            this.phase === MatchPhase.ServeReady &&
            this.score.serverIndex === 1
          ) {
            this.clientIsServingToss = true;
            this.beginServeToss(1);
          }
        }
        break;

      case 'client_swipe':
        if (this.role === NetworkRole.LanHost) {
          this.tryExecuteAuthoritativeShot(1, msg.data, true);
        }
        break;

      case 'snapshot':
        if (this.role === NetworkRole.LanClient) {
          this.applySnapshotOnClient(msg.data);
        }
        break;

      case 'game_event':
        if (this.role === NetworkRole.LanClient) {
          this.applyGameEventOnClient(msg.data);
        }
        break;

      case 'rematch':
        if (this.role === NetworkRole.LanHost) {
          this.requestRematch();
        }
        break;
    }
  }

  private applySnapshotOnClient(s: StateSnapshotMessage): void {
    const phaseChanged = s.phase !== this.phase;
    this.phase = s.phase;
    this.phaseTimer = s.phaseTimer;
    this.score = cloneScore(s.score);
    this.rallyHitCount = s.rallyHitCount;

    this.p0.applyRemoteTarget(s.p0Pos, s.p0Vel, s.p0Charging, s.p0Sliding);

    const keepOptimisticToss =
      this.clientTossGraceTimer > 0 && !s.ballActive && this.ball.isActive;
    if (!keepOptimisticToss) {
      if (!s.ballActive || !this.ball.isActive || phaseChanged) {
        this.ball.applySnapshot(
          s.ballPos,
          s.ballVel,
          s.ballTopspin,
          s.ballActive,
          s.ballLastHitter
        );
      } else {
        const drift = vec3Dist(this.ball.position, s.ballPos);
        if (drift > 0.85) {
          this.ball.applySnapshot(s.ballPos, s.ballVel, s.ballTopspin, true, s.ballLastHitter);
        } else if (drift > 0.12) {
          this.ball.applySnapshot(
            lerpVec3(this.ball.position, s.ballPos, 0.25),
            lerpVec3(this.ball.velocity, s.ballVel, 0.25),
            s.ballTopspin,
            true,
            s.ballLastHitter
          );
        }
      }
    }

    if (phaseChanged) {
      if (s.phase === MatchPhase.ServeReady || s.phase === MatchPhase.Countdown) {
        this.p0.placeAt(s.p0Pos);
        this.p1.placeAt(s.p1Pos);
        this.input.cancelCharge();
        this.isLocalTossing = false;
        this.hasBufferedShot = false;
        this.bufferedShot = null;
        this.p0.setCelebrating(false);
        this.p1.setCelebrating(false);
        if (s.phase === MatchPhase.ServeReady) {
          if (this.isLocalServer()) {
            const srvTxt =
              s.score.serveAttempt === 1
                ? '一发 · A/D移动 · 按住左键发球'
                : '二发 · 小心双误!';
            this.showCallout(srvTxt, s.score.serveAttempt === 1 ? '#fff2b3' : '#ffa64d', 2.4);
          } else {
            this.showCallout(
              s.score.serveAttempt === 1 ? '对手一发' : '对手二发',
              '#d9ebff',
              1.8
            );
          }
        }
      }
      this.updateServiceBoxVisual();
      this.onStateChanged?.();
    }
  }

  private applyGameEventOnClient(e: GameEventMessage): void {
    switch (e.kind) {
      case GameEventKind.Hit:
        this.ball.launch(e.pos, e.vel, e.topspin, e.playerIndex, e.shotType);
        if (e.playerIndex === 0) {
          this.p0.triggerSwingVisual(e.flag, e.flag2, e.shotType, 0.8);
        }
        (e.playerIndex === 0 ? this.p0 : this.p1).visual?.triggerVisualHitStop(
          CourtConstants.VisualHitStopDuration
        );
        this.ballVisual?.spawnHitBurst(e.pos, e.quality, e.shotType);
        this.ballVisual?.triggerImpactJuice(e.pos, e.vel, e.quality, e.shotType);
        this.audio?.playRacketHit(e.quality, e.shotType);
        if (e.shotType === ShotType.Smash) this.camera?.addImpactShake(0.24);
        this.lastTelemetry = {
          hasData: true,
          hitterIndex: e.playerIndex,
          speedKmh: e.speedKmh,
          aimAngleDeg: e.aimAngleDeg,
          shotType: e.shotType,
          quality: e.quality,
          verdict: '飞行中...',
          isOutOrFault: false
        };
        break;

      case GameEventKind.Bounce:
        this.ballVisual?.spawnBounceMark(e.pos, e.flag);
        if (e.reason === PointEndReason.OutLong) this.updateLastVerdict('长球出界', true);
        else if (e.reason === PointEndReason.OutWide) this.updateLastVerdict('偏宽出界', true);
        else if (e.flag) this.updateLastVerdict('界内', false);
        break;

      case GameEventKind.NetHit:
        this.audio?.playNetHit(e.flag);
        if (e.flag) this.showCallout('擦网...', '#ffe666', 0.9);
        break;

      case GameEventKind.PointEnd:
        this.score = cloneScore(e.score);
        if (e.callout) {
          const col =
            e.reason === PointEndReason.ServeAce
              ? '#ffe62e'
              : e.winnerIndex === this.localPlayerIndex
                ? '#59ff8c'
                : e.reason === PointEndReason.ServeLet
                  ? '#ffe659'
                  : '#ff6b61';
          this.showCallout(e.callout, col, e.reason === PointEndReason.ServeAce ? 2.25 : 1.85);
        }
        if (e.reason === PointEndReason.ServeAce) {
          this.ballVisual?.spawnAceCelebration(e.pos);
          this.audio?.playAceFanfare();
          this.camera?.addImpactShake(0.28);
          this.court?.triggerCrowdCheer(3.2);
          (e.winnerIndex === 0 ? this.p0 : this.p1).setCelebrating(true);
        } else if (e.winnerIndex >= 0) {
          if (e.reason === PointEndReason.WinnerDoubleBounce) {
            this.audio?.playPointWon(e.winnerIndex === this.localPlayerIndex);
            this.court?.triggerCrowdCheer(2.6);
          } else {
            this.audio?.playFaultOut();
            this.court?.triggerCrowdCheer(1.2);
          }
        } else {
          this.audio?.playFaultOut();
        }
        this.onStateChanged?.();
        break;
    }
  }

  private emitBounceEvent(pos: Vec3, isIn: boolean, reason: PointEndReason): void {
    if (this.role !== NetworkRole.LanHost || !this.net?.isConnected) return;
    this.broadcastEvent({
      kind: GameEventKind.Bounce,
      playerIndex: -1,
      pos: { ...pos },
      vel: vec3(),
      topspin: 0,
      speedKmh: 0,
      aimAngleDeg: 0,
      quality: HitQuality.Perfect,
      shotType: ShotType.Drive,
      flag: isIn,
      flag2: false,
      winnerIndex: -1,
      reason,
      callout: '',
      score: cloneScore(this.score)
    });
  }

  private emitPointEndEvent(
    winnerIndex: number,
    reason: PointEndReason,
    callout: string,
    fxPos: Vec3 = vec3()
  ): void {
    if (this.role !== NetworkRole.LanHost || !this.net?.isConnected) return;
    this.broadcastEvent({
      kind: GameEventKind.PointEnd,
      playerIndex: -1,
      pos: { ...fxPos },
      vel: vec3(),
      topspin: 0,
      speedKmh: 0,
      aimAngleDeg: 0,
      quality: HitQuality.Perfect,
      shotType: ShotType.Drive,
      flag: false,
      flag2: false,
      winnerIndex,
      reason,
      callout,
      score: cloneScore(this.score)
    });
  }

  private broadcastEvent(evt: GameEventMessage): void {
    if (this.role !== NetworkRole.LanHost || !this.net?.isConnected) return;
    this.net.sendMessage({ type: 'game_event', data: evt });
  }
}

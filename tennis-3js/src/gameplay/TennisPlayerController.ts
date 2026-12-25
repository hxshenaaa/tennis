import { CourtConstants } from '../core/CourtConstants';
import { ShotType, type Vec2, type Vec3 } from '../core/GameTypes';
import {
  clamp,
  cloneVec3,
  fromThreePos,
  lerpVec3,
  moveTowards,
  moveTowardsVec3,
  vec2Dist,
  vec2LenSq,
  vec2Norm,
  vec3,
  vec3Len
} from '../core/MathCoords';
import type { BallPhysics } from '../physics/BallPhysics';

export interface PlayerVisualAdapter {
  setReachRingVisible(visible: boolean): void;
  triggerSwing(isForehand: boolean, isServe: boolean, shotType: ShotType, powerNorm: number): void;
  triggerVisualHitStop(duration?: number): void;
  setWorldPose(
    worldPos: Vec3,
    forwardZSign: number,
    velocity: Vec3,
    ballPos: Vec3,
    ballActive: boolean,
    isCharging: boolean,
    isServingToss: boolean,
    preferForehand: boolean,
    chargeShotType: ShotType,
    chargePowerNorm: number,
    ballHittable: boolean,
    isCelebrating: boolean,
    isSliding: boolean,
    dt: number
  ): void;
}

export interface CameraBasisProvider {
  getLogicalForwardXZ(): Vec2;
  getLogicalRightXZ(): Vec2;
}

/**
 * Full-depth manual WASD / Arrow movement controller for both P0 (South, +Z forward)
 * and P1 (North, -Z forward). Auto-footwork assist is OFF by default so manual depth
 * positioning (net rush vs deep defense) feels crisp and authentic.
 */
export class TennisPlayerController {
  playerIndex: number;
  position: Vec3 = vec3(0, 0, 0);
  velocity: Vec3 = vec3(0, 0, 0);
  isCharging = false;
  isServingTossPose = false;
  chargeShotType: ShotType = ShotType.Drive;
  chargePowerNorm = 0;
  autoFootworkEnabled = false; // Primary manual WASD!
  useVirtualMove = false;
  virtualMoveWASD: Vec2 = { x: 0, y: 0 };
  virtualSlideRequested = false;
  visual: PlayerVisualAdapter | null = null;

  onSlideStarted?: (pos: Vec3) => void;

  private targetRemotePos: Vec3 = vec3(0, 0, 0);
  private targetRemoteVel: Vec3 = vec3(0, 0, 0);
  private remoteInitialized = false;
  private remoteSliding = false;
  private isCelebrating = false;
  private slideTimer = 0;
  private slideRecoveryTimer = 0;
  private slideCooldownTimer = 0;
  private slideDir: Vec3 = vec3(1, 0, 0);

  private keysHeld = new Set<string>();
  private slideKeyPressed = false;
  private keyListenersAttached = false;

  constructor(playerIndex: number, visual: PlayerVisualAdapter | null = null) {
    this.playerIndex = playerIndex;
    this.visual = visual;
    this.resetToBaseline();
  }

  get sideSign(): number {
    return this.playerIndex === 0 ? -1 : 1; // -1 South, +1 North
  }

  get forwardZSign(): number {
    return this.playerIndex === 0 ? 1 : -1; // +1 attacks North, -1 attacks South
  }

  get isSliding(): boolean {
    return this.slideTimer > 0 || this.remoteSliding;
  }

  get isSlideRecovering(): boolean {
    return this.slideRecoveryTimer > 0;
  }

  get slideCooldownRemaining(): number {
    return Math.max(0, this.slideCooldownTimer);
  }

  get isRemoteSliding(): boolean {
    return this.remoteSliding;
  }

  private readonly handleKeyDown = (e: KeyboardEvent): void => {
    if (e.target instanceof HTMLInputElement || e.target instanceof HTMLTextAreaElement) return;
    if (e.code === 'Space' && !e.repeat) {
      this.slideKeyPressed = true;
    }
    this.keysHeld.add(e.code);
  };

  private readonly handleKeyUp = (e: KeyboardEvent): void => {
    this.keysHeld.delete(e.code);
  };

  private readonly handleBlur = (): void => {
    this.keysHeld.clear();
    this.slideKeyPressed = false;
  };

  attachDomListeners(): void {
    if (this.keyListenersAttached || typeof window === 'undefined') return;
    this.keyListenersAttached = true;
    window.addEventListener('keydown', this.handleKeyDown);
    window.addEventListener('keyup', this.handleKeyUp);
    window.addEventListener('blur', this.handleBlur);
  }

  dispose(): void {
    if (!this.keyListenersAttached || typeof window === 'undefined') return;
    this.keyListenersAttached = false;
    window.removeEventListener('keydown', this.handleKeyDown);
    window.removeEventListener('keyup', this.handleKeyUp);
    window.removeEventListener('blur', this.handleBlur);
  }

  consumeSlideKey(): boolean {
    const val = this.slideKeyPressed;
    this.slideKeyPressed = false;
    return val;
  }

  resetToBaseline(): void {
    this.position = vec3(0, 0, this.sideSign * CourtConstants.PlayerBaselineZ);
    this.velocity = vec3(0, 0, 0);
    this.targetRemotePos = cloneVec3(this.position);
    this.targetRemoteVel = vec3(0, 0, 0);
    this.remoteInitialized = true;
    this.isCharging = false;
    this.isCelebrating = false;
    this.remoteSliding = false;
    this.slideTimer = 0;
    this.slideRecoveryTimer = 0;
    this.slideCooldownTimer = 0;
    this.virtualSlideRequested = false;
    this.slideKeyPressed = false;
    this.visual?.setWorldPose(
      this.position,
      this.forwardZSign,
      this.velocity,
      vec3(0, 1.2, this.forwardZSign * 8),
      false,
      false,
      false,
      true,
      ShotType.Drive,
      0,
      false,
      false,
      false,
      0
    );
  }

  placeAt(pos: Vec3): void {
    this.position = TennisPlayerController.clampCourtPosition(pos, this.sideSign);
    this.velocity = vec3(0, 0, 0);
    this.targetRemotePos = cloneVec3(this.position);
    this.targetRemoteVel = vec3(0, 0, 0);
    this.remoteInitialized = true;
    this.remoteSliding = false;
    this.slideTimer = 0;
    this.slideRecoveryTimer = 0;
    this.slideCooldownTimer = 0;
    this.virtualSlideRequested = false;
    this.slideKeyPressed = false;
  }

  setCelebrating(celebrating: boolean): void {
    this.isCelebrating = celebrating;
  }

  applyRemoteTarget(pos: Vec3, vel: Vec3, charging: boolean, sliding = false): void {
    if (!this.remoteInitialized) {
      this.placeAt(pos);
    }
    const wasSliding = this.remoteSliding;
    this.targetRemotePos = cloneVec3(pos);
    this.targetRemoteVel = cloneVec3(vel);
    this.isCharging = charging;
    this.remoteSliding = sliding;
    if (sliding && !wasSliding) {
      this.onSlideStarted?.(cloneVec3(pos));
    }
  }

  triggerSwingVisual(
    isForehand: boolean,
    isServe: boolean,
    shotType: ShotType,
    powerNorm = 0.7
  ): void {
    this.visual?.triggerSwing(isForehand, isServe, shotType, powerNorm);
  }

  updateLocalMovement(
    dt: number,
    camBasis: CameraBasisProvider | null,
    ball: BallPhysics | null,
    isServeReadyAsServer: boolean,
    isDeuceSide: boolean,
    canMoveInPhase: boolean,
    ballIncomingToMe: boolean
  ): void {
    if (this.slideCooldownTimer > 0) this.slideCooldownTimer -= dt;
    if (this.slideRecoveryTimer > 0) this.slideRecoveryTimer -= dt;

    if (!canMoveInPhase) {
      this.slideTimer = 0;
      this.slideRecoveryTimer = 0;
      this.virtualSlideRequested = false;
      this.slideKeyPressed = false;
      this.velocity = moveTowardsVec3(
        this.velocity,
        vec3(0, 0, 0),
        CourtConstants.PlayerDeceleration * dt
      );
      this.updateVisual(dt, ball, false);
      return;
    }

    let manualInput: Vec2;
    if (this.useVirtualMove) {
      manualInput = { x: this.virtualMoveWASD.x, y: this.virtualMoveWASD.y };
    } else {
      let moveH = 0;
      let moveV = 0;
      if (this.keysHeld.has('KeyA') || this.keysHeld.has('ArrowLeft')) moveH -= 1;
      if (this.keysHeld.has('KeyD') || this.keysHeld.has('ArrowRight')) moveH += 1;
      if (this.keysHeld.has('KeyW') || this.keysHeld.has('ArrowUp')) moveV += 1;
      if (this.keysHeld.has('KeyS') || this.keysHeld.has('ArrowDown')) moveV -= 1;
      manualInput = { x: moveH, y: moveV };
    }
    if (vec2LenSq(manualInput) > 1) {
      manualInput = vec2Norm(manualInput);
    }

    if (isServeReadyAsServer) {
      this.slideTimer = 0;
      this.virtualSlideRequested = false;
      this.slideKeyPressed = false;
      const screenRightX = this.forwardZSign >= 0 ? 1 : -1;
      const desiredVx =
        manualInput.x * screenRightX * (CourtConstants.PlayerMoveSpeed * 0.72);
      const nextVelX = moveTowards(
        this.velocity.x,
        desiredVx,
        CourtConstants.PlayerAcceleration * dt
      );
      this.velocity = vec3(nextVelX, 0, 0);
      const nextPos: Vec3 = {
        x: this.position.x + this.velocity.x * dt,
        y: 0,
        z: this.position.z
      };
      this.position = TennisPlayerController.clampServePosition(
        nextPos,
        this.playerIndex,
        isDeuceSide
      );
      this.updateVisual(dt, ball, false);
      return;
    }

    // Space: Clay Slide Lunge during active rally when off cooldown.
    const domSlide = !this.useVirtualMove && this.consumeSlideKey();
    const slideRequested = this.virtualSlideRequested || domSlide;
    this.virtualSlideRequested = false;

    const getFwdRight = (): { fwd: Vec2; right: Vec2 } => {
      let fwd: Vec2 = camBasis
        ? camBasis.getLogicalForwardXZ()
        : { x: 0, y: this.forwardZSign };
      if (vec2LenSq(fwd) < 1e-4) fwd = { x: 0, y: this.forwardZSign };
      else fwd = vec2Norm(fwd);

      let right: Vec2 = camBasis
        ? camBasis.getLogicalRightXZ()
        : { x: this.forwardZSign, y: 0 };
      if (vec2LenSq(right) < 1e-4) right = { x: this.forwardZSign, y: 0 };
      else right = vec2Norm(right);

      return { fwd, right };
    };

    if (
      slideRequested &&
      !this.isServingTossPose &&
      ball &&
      ball.isActive &&
      this.slideTimer <= 0 &&
      this.slideRecoveryTimer <= 0 &&
      this.slideCooldownTimer <= 0
    ) {
      let dirXZ: Vec2 = { x: 0, y: 0 };
      if (vec2LenSq(manualInput) > 0.01) {
        const { fwd, right } = getFwdRight();
        dirXZ = {
          x: right.x * manualInput.x + fwd.x * manualInput.y,
          y: right.y * manualInput.x + fwd.y * manualInput.y
        };
      } else {
        const intercept = ball.predictInterceptOnSide(this.sideSign, this.position.z);
        dirXZ = { x: intercept.x - this.position.x, y: intercept.z - this.position.z };
      }
      if (vec2LenSq(dirXZ) < 1e-4) dirXZ = { x: 0, y: this.forwardZSign };
      const norm = vec2Norm(dirXZ);
      this.slideDir = vec3(norm.x, 0, norm.y);
      this.slideTimer = CourtConstants.SlideDuration;
      this.slideCooldownTimer = CourtConstants.SlideCooldown;
      this.velocity = vec3(
        this.slideDir.x * CourtConstants.SlideInitialSpeed,
        0,
        this.slideDir.z * CourtConstants.SlideInitialSpeed
      );
      this.onSlideStarted?.(cloneVec3(this.position));
    }

    if (this.slideTimer > 0) {
      this.slideTimer -= dt;
      const u = 1 - clamp(this.slideTimer / CourtConstants.SlideDuration, 0, 1);
      const slideSpd =
        CourtConstants.SlideInitialSpeed +
        (CourtConstants.SlideEndSpeed - CourtConstants.SlideInitialSpeed) * u;
      this.velocity = vec3(this.slideDir.x * slideSpd, 0, this.slideDir.z * slideSpd);
      this.position = TennisPlayerController.clampCourtPosition(
        {
          x: this.position.x + this.velocity.x * dt,
          y: 0,
          z: this.position.z + this.velocity.z * dt
        },
        this.sideSign
      );
      if (this.slideTimer <= 0) {
        this.slideTimer = 0;
        this.slideRecoveryTimer = CourtConstants.SlideRecoveryDuration;
      }
      const slideHittable =
        ball !== null &&
        TennisPlayerController.isBallInReach(
          ball.position,
          this.position,
          CourtConstants.SlideReachBonus
        );
      this.updateVisual(dt, ball, slideHittable);
      return;
    }

    let desiredVel: Vec3 = vec3(0, 0, 0);
    if (vec2LenSq(manualInput) > 0.01) {
      const { fwd, right } = getFwdRight();
      let dirXZ: Vec2 = {
        x: right.x * manualInput.x + fwd.x * manualInput.y,
        y: right.y * manualInput.x + fwd.y * manualInput.y
      };
      if (vec2LenSq(dirXZ) > 1e-4) dirXZ = vec2Norm(dirXZ);
      const maxSpd =
        CourtConstants.PlayerMoveSpeed *
        (this.isCharging ? CourtConstants.PlayerChargeMoveMultiplier : 1);
      desiredVel = vec3(dirXZ.x * maxSpd, 0, dirXZ.y * maxSpd);
    } else if (this.autoFootworkEnabled && ball && ball.isActive && ballIncomingToMe) {
      const intercept = ball.predictInterceptOnSide(
        this.sideSign,
        this.sideSign * CourtConstants.PlayerBaselineZ
      );
      const toTarget: Vec2 = {
        x: intercept.x - this.position.x,
        y: intercept.z - this.position.z
      };
      const dist = Math.sqrt(toTarget.x * toTarget.x + toTarget.y * toTarget.y);
      if (dist > 0.25) {
        const spd =
          CourtConstants.AutoAssistMoveSpeed *
          (this.isCharging ? CourtConstants.PlayerChargeMoveMultiplier : 1);
        desiredVel = vec3((toTarget.x / dist) * spd, 0, (toTarget.y / dist) * spd);
      }
    }

    if (this.slideRecoveryTimer > 0) {
      desiredVel.x *= 0.45;
      desiredVel.z *= 0.45;
    }

    const accel =
      desiredVel.x * desiredVel.x + desiredVel.z * desiredVel.z > 0.01
        ? CourtConstants.PlayerAcceleration
        : CourtConstants.PlayerDeceleration;
    this.velocity = moveTowardsVec3(this.velocity, desiredVel, accel * dt);
    this.position = TennisPlayerController.clampCourtPosition(
      {
        x: this.position.x + this.velocity.x * dt,
        y: 0,
        z: this.position.z + this.velocity.z * dt
      },
      this.sideSign
    );

    const hittable =
      ball !== null &&
      TennisPlayerController.isBallInReach(
        ball.position,
        this.position,
        this.isSliding ? CourtConstants.SlideReachBonus : 0
      );
    this.updateVisual(dt, ball, hittable);
  }

  updateRemoteSmoothing(dt: number, ball: BallPhysics | null): void {
    this.position = lerpVec3(this.position, this.targetRemotePos, 1 - Math.exp(-18 * dt));
    this.velocity = lerpVec3(this.velocity, this.targetRemoteVel, 1 - Math.exp(-16 * dt));
    this.updateVisual(dt, ball, false);
  }

  updateAIMovement(dt: number, targetPos: Vec3, speedCap: number, ball: BallPhysics | null): void {
    const clampedTarget = TennisPlayerController.clampCourtPosition(targetPos, this.sideSign);
    const delta = vec3(
      clampedTarget.x - this.position.x,
      0,
      clampedTarget.z - this.position.z
    );
    const dist = vec3Len(delta);
    let desiredVel = vec3(0, 0, 0);
    if (dist > 0.12) {
      const spd = Math.min(speedCap, dist * 6);
      desiredVel = vec3((delta.x / dist) * spd, 0, (delta.z / dist) * spd);
    }
    this.velocity = moveTowardsVec3(
      this.velocity,
      desiredVel,
      CourtConstants.PlayerAcceleration * dt
    );
    this.position = TennisPlayerController.clampCourtPosition(
      {
        x: this.position.x + this.velocity.x * dt,
        y: 0,
        z: this.position.z + this.velocity.z * dt
      },
      this.sideSign
    );
    this.updateVisual(dt, ball, false);
  }

  private updateVisual(dt: number, ball: BallPhysics | null, showReachHighlight: boolean): void {
    if (!this.visual) return;
    const bPos = ball
      ? ball.position
      : vec3(this.position.x, 1.2, this.position.z + this.forwardZSign * 8);
    const bActive = Boolean(ball && ball.isActive);
    const rightX = this.forwardZSign >= 0 ? 1 : -1;
    const preferFH = (bPos.x - this.position.x) * rightX >= -0.15;
    this.visual.setWorldPose(
      this.position,
      this.forwardZSign,
      this.velocity,
      bPos,
      bActive,
      this.isCharging,
      this.isServingTossPose,
      preferFH,
      this.chargeShotType,
      this.chargePowerNorm,
      showReachHighlight,
      this.isCelebrating,
      this.isSliding,
      dt
    );
  }

  static clampCourtPosition(pos: Vec3, sideSign: number): Vec3 {
    const x = clamp(pos.x, CourtConstants.PlayerMinX, CourtConstants.PlayerMaxX);
    let z: number;
    if (sideSign < 0) {
      z = clamp(pos.z, -CourtConstants.PlayerMaxZFromNet, -CourtConstants.PlayerMinZFromNet);
    } else {
      z = clamp(pos.z, CourtConstants.PlayerMinZFromNet, CourtConstants.PlayerMaxZFromNet);
    }
    return { x, y: 0, z };
  }

  static clampServePosition(pos: Vec3, serverIndex: number, isDeuceSide: boolean): Vec3 {
    // Deuce side is server's RIGHT side:
    // P0 (looking +Z): right is +X.
    // P1 (looking -Z): right is -X.
    const fwdSign = serverIndex === 0 ? 1 : -1;
    const sideDirX = (isDeuceSide ? 1 : -1) * fwdSign;
    const minX = sideDirX > 0 ? CourtConstants.ServeMinSideX : -CourtConstants.ServeMaxSideX;
    const maxX = sideDirX > 0 ? CourtConstants.ServeMaxSideX : -CourtConstants.ServeMinSideX;
    const sideSign = serverIndex === 0 ? -1 : 1;
    return {
      x: clamp(pos.x, minX, maxX),
      y: 0,
      z: sideSign * CourtConstants.ServeStartZ
    };
  }

  static isBallInReach(ballPos: Vec3, playerPos: Vec3, extraForgiveness = 0): boolean {
    const horiz = vec2Dist(ballPos.x, ballPos.z, playerPos.x, playerPos.z);
    const reach = CourtConstants.HitReachHorizontal + extraForgiveness;
    return (
      horiz <= reach &&
      ballPos.y >= 0.05 &&
      ballPos.y <= CourtConstants.HitReachVerticalMax + extraForgiveness * 0.4
    );
  }
}

/**
 * Helper to create a CameraBasisProvider from any Three.js camera-like object
 * whose forward/right vectors live in Three.js world space (Z_three = -z).
 */
export function createCameraBasisFromThreeVectors(
  getThreeForward: () => { x: number; y: number; z: number },
  getThreeRight: () => { x: number; y: number; z: number }
): CameraBasisProvider {
  return {
    getLogicalForwardXZ(): Vec2 {
      const f = fromThreePos(getThreeForward());
      return { x: f.x, y: f.z };
    },
    getLogicalRightXZ(): Vec2 {
      const r = fromThreePos(getThreeRight());
      return { x: r.x, y: r.z };
    }
  };
}

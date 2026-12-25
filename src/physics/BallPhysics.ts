import { CourtConstants } from '../core/CourtConstants';
import { ShotType, type Vec3 } from '../core/GameTypes';
import { clamp, clamp01, cloneVec3, lerp, vec3, vec3Len } from '../core/MathCoords';

export interface SimFirstBounceResult {
  hitSomething: boolean;
  endPos: Vec3;
  hitNet: boolean;
  clippedNetCord: boolean;
}

/**
 * Deterministic fixed-step tennis ball physics with continuous net & ground collision checks.
 * Ported line-for-line from Unity AceRally.Physics.BallPhysics.
 */
export class BallPhysics {
  position: Vec3 = vec3(0, 1.5, -11.5);
  velocity: Vec3 = vec3(0, 0, 0);
  topspin = 0;
  isActive = false;
  lastHitterIndex = -1;
  hasCrossedNetSinceHit = false;
  hasClippedNetCordSinceHit = false;
  bouncesSinceHit = 0;
  wasServeShot = false;
  lastShotType: ShotType = ShotType.Drive;

  onGroundBounce?: (pos: Vec3) => void;
  onNetHit?: (hitPos: Vec3, isCordClip: boolean) => void;

  setHeldState(worldPos: Vec3, holderIndex: number): void {
    this.position = cloneVec3(worldPos);
    this.velocity = vec3(0, 0, 0);
    this.topspin = 0;
    this.isActive = false;
    this.lastHitterIndex = holderIndex;
    this.hasCrossedNetSinceHit = false;
    this.hasClippedNetCordSinceHit = false;
    this.bouncesSinceHit = 0;
    this.wasServeShot = false;
  }

  applySnapshot(
    pos: Vec3,
    vel: Vec3,
    topspin: number,
    isActive: boolean,
    lastHitter: number
  ): void {
    this.position = cloneVec3(pos);
    this.velocity = cloneVec3(vel);
    this.topspin = topspin;
    this.isActive = isActive;
    this.lastHitterIndex = lastHitter;
  }

  launch(
    startPos: Vec3,
    velocity: Vec3,
    topspin: number,
    hitterIndex: number,
    shotType: ShotType
  ): void {
    this.position = cloneVec3(startPos);
    this.velocity = cloneVec3(velocity);
    this.topspin = topspin;
    this.isActive = true;
    this.lastHitterIndex = hitterIndex;
    this.hasCrossedNetSinceHit = false;
    this.hasClippedNetCordSinceHit = false;
    this.bouncesSinceHit = 0;
    this.wasServeShot = shotType === ShotType.Serve;
    this.lastShotType = shotType;
  }

  launchToss(startPos: Vec3, upwardSpeed: number, serverIndex: number): void {
    this.position = cloneVec3(startPos);
    this.velocity = vec3(0, upwardSpeed, 0);
    this.topspin = 0;
    this.isActive = true;
    this.lastHitterIndex = serverIndex;
    this.hasCrossedNetSinceHit = false;
    this.hasClippedNetCordSinceHit = false;
    this.bouncesSinceHit = 0;
    this.wasServeShot = false;
  }

  stopBall(): void {
    this.velocity = vec3(0, 0, 0);
    this.topspin = 0;
    this.isActive = false;
  }

  stepSimulation(dt: number): void {
    if (!this.isActive || dt <= 0) return;
    const substeps = 2;
    const subDt = dt / substeps;
    for (let i = 0; i < substeps; i++) {
      if (!this.isActive) break;
      this.stepSingle(subDt);
    }
  }

  private stepSingle(dt: number): void {
    const prevPos = cloneVec3(this.position);
    const vel = cloneVec3(this.velocity);

    // Forces: gravity + topspin/backspin Magnus + light quadratic air drag.
    const speed = vec3Len(vel);
    let ax = 0;
    let ay = -CourtConstants.Gravity - this.topspin * CourtConstants.TopspinMagnusAccel;
    let az = 0;
    if (speed > 0.01) {
      const drag = CourtConstants.AirDrag * speed;
      ax -= vel.x * drag;
      ay -= vel.y * drag;
      az -= vel.z * drag;
    }

    vel.x += ax * dt;
    vel.y += ay * dt;
    vel.z += az * dt;

    const nextPos: Vec3 = {
      x: prevPos.x + vel.x * dt,
      y: prevPos.y + vel.y * dt,
      z: prevPos.z + vel.z * dt
    };

    // Continuous net plane crossing check (z = 0).
    if ((prevPos.z < 0 && nextPos.z >= 0) || (prevPos.z > 0 && nextPos.z <= 0)) {
      const dz = nextPos.z - prevPos.z;
      const t = Math.abs(dz) > 1e-6 ? clamp01(-prevPos.z / dz) : 0.5;
      const xAtNet = lerp(prevPos.x, nextPos.x, t);
      const yAtNet = lerp(prevPos.y, nextPos.y, t);

      if (Math.abs(xAtNet) <= CourtConstants.NetHalfWidth) {
        const netHeight = BallPhysics.getNetHeightAtX(xAtNet);
        const netHitPos: Vec3 = { x: xAtNet, y: yAtNet, z: 0 };

        if (yAtNet < netHeight - CourtConstants.NetCordTolerance) {
          // Solid net collision: deflect softly back onto hitter's side.
          const backSign = prevPos.z >= 0 ? 1 : -1;
          this.position = {
            x: xAtNet,
            y: Math.max(CourtConstants.BallRadius, yAtNet),
            z: backSign * 0.14
          };
          this.velocity = {
            x: vel.x * 0.35,
            y: Math.min(vel.y, 0.5),
            z: -vel.z * 0.18
          };
          this.topspin *= 0.2;
          this.onNetHit?.(netHitPos, false);
          return;
        } else if (yAtNet <= netHeight + CourtConstants.BallRadius) {
          // Net cord clip: slow down and pop upward, continues over net!
          vel.z *= 0.62;
          vel.y = Math.max(vel.y + 1.4, 1.2);
          this.topspin *= 0.6;
          this.hasClippedNetCordSinceHit = true;
          this.hasCrossedNetSinceHit = true;
          this.onNetHit?.(netHitPos, true);
        } else {
          this.hasCrossedNetSinceHit = true;
        }
      } else {
        this.hasCrossedNetSinceHit = true;
      }
    }

    // Continuous ground bounce check (y = BallRadius).
    if (
      prevPos.y > CourtConstants.BallRadius &&
      nextPos.y <= CourtConstants.BallRadius &&
      vel.y < 0
    ) {
      const dy = nextPos.y - prevPos.y;
      const t = Math.abs(dy) > 1e-6 ? clamp01((CourtConstants.BallRadius - prevPos.y) / dy) : 1;
      const bouncePos: Vec3 = {
        x: lerp(prevPos.x, nextPos.x, t),
        y: CourtConstants.BallRadius,
        z: lerp(prevPos.z, nextPos.z, t)
      };

      // Clay-court bounce restitution modulated by topspin/backspin.
      const spinKick = clamp(this.topspin * 0.12, -0.14, 0.14);
      const xzFactor = clamp(CourtConstants.ClayBaseFrictionXZ + spinKick, 0.56, 0.94);
      vel.x *= xzFactor;
      vel.z *= xzFactor;
      vel.y = Math.abs(vel.y) * CourtConstants.BounceRestitutionY;
      this.topspin *= 0.5;

      this.position = bouncePos;
      this.velocity = vel;
      this.bouncesSinceHit++;
      this.onGroundBounce?.(cloneVec3(bouncePos));

      if (vel.y < 0.35 && vec3Len(vel) < 0.8) {
        this.stopBall();
      }
      return;
    }

    // Prevent sinking below court plane.
    if (nextPos.y < CourtConstants.BallRadius) {
      nextPos.y = CourtConstants.BallRadius;
      if (vel.y < 0) vel.y = 0;
      vel.x *= 0.92;
      vel.z *= 0.92;
      if (vec3Len(vel) < 0.6) {
        this.position = nextPos;
        this.stopBall();
        return;
      }
    }

    // Outer courtyard walls stop dead balls cleanly.
    if (
      Math.abs(nextPos.x) > CourtConstants.ArenaHalfWidth ||
      Math.abs(nextPos.z) > CourtConstants.ArenaHalfLength
    ) {
      nextPos.x = clamp(nextPos.x, -CourtConstants.ArenaHalfWidth, CourtConstants.ArenaHalfWidth);
      nextPos.z = clamp(nextPos.z, -CourtConstants.ArenaHalfLength, CourtConstants.ArenaHalfLength);
      this.position = nextPos;
      this.velocity = {
        x: vel.x * -0.15,
        y: vel.y * 0.4,
        z: vel.z * -0.15
      };
      if (vec3Len(this.velocity) < 1.5) {
        this.stopBall();
      }
      return;
    }

    this.position = nextPos;
    this.velocity = vel;
  }

  static getNetHeightAtX(x: number): number {
    const t = clamp01(Math.abs(x) / CourtConstants.NetHalfWidth);
    return lerp(CourtConstants.NetCenterHeight, CourtConstants.NetPostHeight, t);
  }

  static simulateUntilFirstBounceOrNet(
    startPos: Vec3,
    startVel: Vec3,
    topspin: number,
    maxTime = 4.0
  ): SimFirstBounceResult {
    const pos = cloneVec3(startPos);
    const vel = cloneVec3(startVel);
    let spin = topspin;
    let clippedNetCord = false;

    const dt = 0.01;
    const steps = Math.ceil(maxTime / dt);
    for (let i = 0; i < steps; i++) {
      const prevPos = cloneVec3(pos);
      const speed = vec3Len(vel);
      let ax = 0;
      let ay = -CourtConstants.Gravity - spin * CourtConstants.TopspinMagnusAccel;
      let az = 0;
      if (speed > 0.01) {
        const drag = CourtConstants.AirDrag * speed;
        ax -= vel.x * drag;
        ay -= vel.y * drag;
        az -= vel.z * drag;
      }
      vel.x += ax * dt;
      vel.y += ay * dt;
      vel.z += az * dt;

      const nextPos: Vec3 = {
        x: prevPos.x + vel.x * dt,
        y: prevPos.y + vel.y * dt,
        z: prevPos.z + vel.z * dt
      };

      if ((prevPos.z < 0 && nextPos.z >= 0) || (prevPos.z > 0 && nextPos.z <= 0)) {
        const dz = nextPos.z - prevPos.z;
        const t = Math.abs(dz) > 1e-6 ? clamp01(-prevPos.z / dz) : 0.5;
        const xAtNet = lerp(prevPos.x, nextPos.x, t);
        const yAtNet = lerp(prevPos.y, nextPos.y, t);
        if (Math.abs(xAtNet) <= CourtConstants.NetHalfWidth) {
          const nh = BallPhysics.getNetHeightAtX(xAtNet);
          if (yAtNet < nh - CourtConstants.NetCordTolerance) {
            return {
              hitSomething: true,
              endPos: { x: xAtNet, y: yAtNet, z: 0 },
              hitNet: true,
              clippedNetCord
            };
          }
          if (yAtNet <= nh + CourtConstants.BallRadius) {
            vel.z *= 0.62;
            vel.y = Math.max(vel.y + 1.4, 1.2);
            spin *= 0.6;
            clippedNetCord = true;
          }
        }
      }

      if (
        prevPos.y > CourtConstants.BallRadius &&
        nextPos.y <= CourtConstants.BallRadius &&
        vel.y < 0
      ) {
        const dy = nextPos.y - prevPos.y;
        const t = Math.abs(dy) > 1e-6 ? clamp01((CourtConstants.BallRadius - prevPos.y) / dy) : 1;
        return {
          hitSomething: true,
          endPos: {
            x: lerp(prevPos.x, nextPos.x, t),
            y: CourtConstants.BallRadius,
            z: lerp(prevPos.z, nextPos.z, t)
          },
          hitNet: false,
          clippedNetCord
        };
      }

      pos.x = nextPos.x;
      pos.y = nextPos.y;
      pos.z = nextPos.z;
    }

    return {
      hitSomething: false,
      endPos: pos,
      hitNet: false,
      clippedNetCord
    };
  }

  predictInterceptOnSide(sideSign: number, preferredZ: number): Vec3 {
    if (!this.isActive) return vec3(0, 0, preferredZ);

    const pos = cloneVec3(this.position);
    const vel = cloneVec3(this.velocity);
    let spin = this.topspin;
    const dt = 0.02;
    let best: Vec3 = {
      x: clamp(pos.x, -CourtConstants.SinglesHalfWidth, CourtConstants.SinglesHalfWidth),
      y: 0,
      z: preferredZ
    };
    let foundBounce = false;

    for (let i = 0; i < 120; i++) {
      const prevPos = cloneVec3(pos);
      const speed = vec3Len(vel);
      let ax = 0;
      let ay = -CourtConstants.Gravity - spin * CourtConstants.TopspinMagnusAccel;
      let az = 0;
      if (speed > 0.01) {
        const drag = CourtConstants.AirDrag * speed;
        ax -= vel.x * drag;
        ay -= vel.y * drag;
        az -= vel.z * drag;
      }
      vel.x += ax * dt;
      vel.y += ay * dt;
      vel.z += az * dt;

      pos.x += vel.x * dt;
      pos.y += vel.y * dt;
      pos.z += vel.z * dt;

      if (
        prevPos.y > CourtConstants.BallRadius &&
        pos.y <= CourtConstants.BallRadius &&
        vel.y < 0
      ) {
        const xzFactor = clamp(
          CourtConstants.ClayBaseFrictionXZ + clamp(spin * 0.12, -0.14, 0.14),
          0.56,
          0.94
        );
        vel.x *= xzFactor;
        vel.z *= xzFactor;
        vel.y = Math.abs(vel.y) * CourtConstants.BounceRestitutionY;
        spin *= 0.5;
        pos.y = CourtConstants.BallRadius;

        if (pos.z * sideSign > 0.2 && !foundBounce) {
          foundBounce = true;
          best = { x: pos.x, y: 0, z: pos.z + Math.sign(vel.z) * 1.1 };
        }
      }

      if (
        pos.z * sideSign > 0.5 &&
        Math.abs(pos.z) >= Math.abs(preferredZ) - 1.2 &&
        vel.z * sideSign > 0
      ) {
        best = { x: pos.x, y: 0, z: pos.z };
        break;
      }
    }

    best.x = clamp(best.x, CourtConstants.PlayerMinX + 0.5, CourtConstants.PlayerMaxX - 0.5);
    const minZ = sideSign * CourtConstants.PlayerMinZFromNet;
    const maxZ = sideSign * (CourtConstants.PlayerMaxZFromNet - 0.6);
    best.z = sideSign > 0 ? clamp(best.z, minZ, maxZ) : clamp(best.z, maxZ, minZ);
    return best;
  }
}

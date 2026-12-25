import {
  HitQuality,
  ShotType,
  type ShotCalculationResult,
  type Vec2,
  type Vec3
} from '../core/GameTypes';
import {
  DEG2RAD,
  RAD2DEG,
  clamp,
  clamp01,
  fromThreePos,
  inverseLerp,
  lerp,
  vec2Dist,
  vec2LenSq,
  vec2Norm,
  vec3Len
} from '../core/MathCoords';

export interface RayLike {
  origin: { x: number; y: number; z: number };
  direction: { x: number; y: number; z: number };
}

export interface GroundAimResult {
  aimDirXZ: Vec2;
  groundTargetPoint: Vec3;
}

/**
 * Scheme A: 1-to-1 mouse cursor ground aiming ("point where you want to hit") and
 * physically honest ballistic calculation. Never clamps shots inside sidelines or
 * baselines: aiming wide flies OUT WIDE, overcharging flies OUT LONG, undercharging hits NET.
 */
export class SwipeShotCalculator {
  /**
   * Pure math ground-plane intersection accepting a ray in **logical** Unity coordinates.
   * Works both from Three.js camera rays (via fromThreePos conversion) and in headless tests.
   */
  static computeGroundAimFromLogicalRay(
    ray: RayLike,
    originPos: Vec3,
    playerForwardZSign: number
  ): GroundAimResult {
    const fwdSign = playerForwardZSign >= 0 ? 1 : -1;
    let target: Vec3 = { x: originPos.x, y: 0.02, z: fwdSign * 6.0 };

    // Intersect horizontal plane y = 0.
    let hitGround = false;
    if (Math.abs(ray.direction.y) > 1e-6) {
      const enter = -ray.origin.y / ray.direction.y;
      if (enter > 0.01 && enter <= 120) {
        target = {
          x: ray.origin.x + ray.direction.x * enter,
          y: 0.02,
          z: ray.origin.z + ray.direction.z * enter
        };
        hitGround = true;
      }
    }

    if (!hitGround) {
      // Horizon-safe fallback: intersect far vertical plane z = fwdSign * 30
      const planeZ = fwdSign * 30;
      let hitFar = false;
      if (Math.abs(ray.direction.z) > 1e-6) {
        const farEnter = (planeZ - ray.origin.z) / ray.direction.z;
        if (farEnter > 0.01) {
          target = {
            x: clamp(ray.origin.x + ray.direction.x * farEnter, -45, 45),
            y: 0,
            z: planeZ
          };
          hitFar = true;
        }
      }

      if (!hitFar) {
        let dirXZ: Vec2 = { x: ray.direction.x, y: ray.direction.z };
        if (vec2LenSq(dirXZ) < 1e-5) {
          dirXZ = { x: 0, y: fwdSign };
        }
        dirXZ = vec2Norm(dirXZ);
        target = {
          x: originPos.x + dirXZ.x * 24,
          y: 0,
          z: originPos.z + dirXZ.y * 24
        };
      }
    }

    const delta: Vec2 = { x: target.x - originPos.x, y: target.z - originPos.z };
    if (vec2LenSq(delta) < 0.01) {
      return {
        aimDirXZ: { x: 0, y: fwdSign },
        groundTargetPoint: target
      };
    }

    target.y = 0.02;
    return {
      aimDirXZ: vec2Norm(delta),
      groundTargetPoint: target
    };
  }

  /**
   * Bridge accepting a Three.js world-space ray (e.g. from THREE.Raycaster.setFromCamera).
   */
  static computeGroundAimFromThreeRay(
    threeRay: RayLike,
    originPos: Vec3,
    playerForwardZSign: number
  ): GroundAimResult {
    const logicalRay: RayLike = {
      origin: fromThreePos(threeRay.origin),
      direction: fromThreePos(threeRay.direction)
    };
    return SwipeShotCalculator.computeGroundAimFromLogicalRay(
      logicalRay,
      originPos,
      playerForwardZSign
    );
  }

  static calculateShot(
    contactPos: Vec3,
    playerPos: Vec3,
    forwardZSign: number,
    worldAimDirXZ: Vec2,
    rawPower: number,
    requestedType: ShotType,
    isServe: boolean,
    tossHeightNorm = 0.5
  ): ShotCalculationResult {
    const power = clamp(rawPower, 0.08, 1.35);
    const fwdSign = forwardZSign >= 0 ? 1 : -1;
    let aim: Vec2 =
      vec2LenSq(worldAimDirXZ) > 1e-5 ? vec2Norm(worldAimDirXZ) : { x: 0, y: fwdSign };

    // Relative aim angle for telemetry: positive = screen right (+X for P0, -X for P1).
    const screenRightSign = fwdSign;
    const aimAngleDeg = Math.atan2(aim.x * screenRightSign, aim.y * fwdSign) * RAD2DEG;

    // Backward aim guard: produces a weak mishit rather than launching behind the stadium.
    const forwardDot = aim.y * fwdSign;
    if (forwardDot < 0.08) {
      const mishitAim = vec2Norm({ x: aim.x * 0.6, y: fwdSign * 0.25 });
      const mishitVel: Vec3 = {
        x: mishitAim.x * 4.5,
        y: 1.6,
        z: mishitAim.y * 4.5
      };
      return {
        launchVelocity: mishitVel,
        topspin: -0.2,
        quality: HitQuality.Late,
        resolvedType: isServe ? ShotType.Serve : ShotType.Drive,
        speedKmh: vec3Len(mishitVel) * 3.6,
        aimAngleDeg
      };
    }

    const quality = SwipeShotCalculator.evaluateHitQuality(
      contactPos,
      playerPos,
      isServe,
      tossHeightNorm
    );

    let resolved: ShotType = isServe ? ShotType.Serve : requestedType;
    if (!isServe && contactPos.y > 1.85 && power > 0.5 && requestedType === ShotType.Drive) {
      resolved = ShotType.Smash;
    }

    // Subtle authentic timing scatter (never overrides intentional aim direction).
    let scatterDeg = 0;
    if (!isServe) {
      if (quality === HitQuality.Early) scatterDeg = -1.6 * screenRightSign;
      else if (quality === HitQuality.Late) scatterDeg = 1.6 * screenRightSign;
    }
    if (Math.abs(scatterDeg) > 0.01) {
      const rad = scatterDeg * DEG2RAD;
      const cs = Math.cos(rad);
      const sn = Math.sin(rad);
      aim = vec2Norm({
        x: aim.x * cs - aim.y * sn,
        y: aim.x * sn + aim.y * cs
      });
    }

    let vh: number;
    let vy: number;
    let topspin: number;

    switch (resolved) {
      case ShotType.Serve:
        vh = 13.0 + 15.0 * power;
        vy = 2.5 + 0.8 * power + (clamp01(tossHeightNorm) - 0.5) * 0.4;
        topspin = 0.25 + 0.65 * clamp01(power);
        if (tossHeightNorm >= 0.9) {
          // Apex Sweet-Spot Serve: extra head speed + heavy topspin dip inside 6.40m box.
          vh *= 1.11;
          vy = 2.4 + 0.72 * power;
          topspin += 0.48;
        }
        if (requestedType === ShotType.Slice) {
          // Spin/slice serve: slightly slower, dips safer.
          vh *= 0.9;
          vy += 0.35;
          topspin = Math.max(topspin, 0.55 + 0.45 * clamp01(power));
        } else if (quality === HitQuality.Perfect) {
          topspin += 0.12;
        }
        break;

      case ShotType.Slice: {
        const distFactor = inverseLerp(8.5, 3.0, Math.abs(contactPos.z));
        const dropBlend = clamp01(inverseLerp(0.48, 0.2, power)) * (0.35 + 0.65 * distFactor);
        vh = lerp(9.2 + 15.2 * power, 7.6 + 6.5 * power, dropBlend);
        vy =
          lerp(4.6 + 1.45 * power, 3.9 + 1.1 * power, dropBlend) - (contactPos.y - 1.0) * 1.2;
        topspin = lerp(-0.78, -1.18, dropBlend);
        break;
      }

      case ShotType.Lob:
        vh = 7.5 + 12.5 * power;
        vy = 9.2 + 3.2 * power - clamp(contactPos.y - 1.0, -0.4, 1.0) * 0.5;
        topspin = 0.25;
        break;

      case ShotType.Smash:
        vh = 15.0 + 20.0 * power;
        vy = 3.5 + 1.0 * power - (contactPos.y - 1.0) * 2.0;
        topspin = lerp(0.35, 1.1, clamp01(power));
        break;

      default: // Drive
        vh = 11.0 + 21.0 * power;
        vy = 5.4 + 1.85 * power - (contactPos.y - 1.0) * 1.6;
        topspin = lerp(0.15, 1.05, clamp01(power));
        if (quality === HitQuality.Perfect) {
          topspin += 0.18;
        } else {
          topspin = Math.max(0.05, topspin - 0.1);
        }
        break;
    }

    const vel: Vec3 = { x: aim.x * vh, y: vy, z: aim.y * vh };
    return {
      launchVelocity: vel,
      topspin,
      quality,
      resolvedType: resolved,
      speedKmh: vec3Len(vel) * 3.6,
      aimAngleDeg
    };
  }

  static evaluateHitQuality(
    contactPos: Vec3,
    playerPos: Vec3,
    isServe: boolean,
    tossHeightNorm: number
  ): HitQuality {
    if (isServe) {
      if (tossHeightNorm >= 0.35 && tossHeightNorm <= 1.0) return HitQuality.Perfect;
      return tossHeightNorm < 0.35 ? HitQuality.Early : HitQuality.Late;
    }

    const horizDist = vec2Dist(contactPos.x, contactPos.z, playerPos.x, playerPos.z);
    const goodHeight = contactPos.y >= 0.65 && contactPos.y <= 1.75;
    if (horizDist <= 1.55 && goodHeight) {
      return HitQuality.Perfect;
    }
    return horizDist > 2.05 ? HitQuality.Late : HitQuality.Early;
  }
}

import { describe, expect, it } from 'vitest';
import { CourtConstants } from '../src/core/CourtConstants';
import { HitQuality, ShotType } from '../src/core/GameTypes';
import { BallPhysics } from '../src/physics/BallPhysics';
import { SwipeShotCalculator } from '../src/physics/SwipeShotCalculator';

describe('SwipeShotCalculator & BallPhysics', () => {
  it('computes 1:1 ground aim direction from logical and Three.js rays', () => {
    const origin = { x: 0, y: 0, z: -11.9 };
    // Logical ray from P0 camera (0, 10.4, -24.6) pointing right & forward toward (3, 0, 5)
    const dir = { x: 3, y: -10.4, z: 29.6 };
    const logical = SwipeShotCalculator.computeGroundAimFromLogicalRay(
      { origin: { x: 0, y: 10.4, z: -24.6 }, direction: dir },
      origin,
      1
    );
    expect(logical.groundTargetPoint.x).toBeCloseTo(3, 2);
    expect(logical.groundTargetPoint.z).toBeCloseTo(5, 2);
    expect(logical.aimDirXZ.x).toBeGreaterThan(0);
    expect(logical.aimDirXZ.y).toBeGreaterThan(0);

    // Equivalent Three.js ray (Z_three = -z) must produce identical logical aim!
    const fromThree = SwipeShotCalculator.computeGroundAimFromThreeRay(
      { origin: { x: 0, y: 10.4, z: 24.6 }, direction: { x: 3, y: -10.4, z: -29.6 } },
      origin,
      1
    );
    expect(fromThree.aimDirXZ.x).toBeCloseTo(logical.aimDirXZ.x, 5);
    expect(fromThree.aimDirXZ.y).toBeCloseTo(logical.aimDirXZ.y, 5);
    expect(fromThree.groundTargetPoint.x).toBeCloseTo(3, 2);
    expect(fromThree.groundTargetPoint.z).toBeCloseTo(5, 2);
  });

  it('handles horizon-above rays safely without flipping forward sign', () => {
    const res = SwipeShotCalculator.computeGroundAimFromLogicalRay(
      { origin: { x: 0, y: 10.4, z: -24.6 }, direction: { x: 0.2, y: 0.1, z: 1.0 } },
      { x: 0, y: 0, z: -11.9 },
      1
    );
    expect(res.aimDirXZ.y).toBeGreaterThan(0);
    expect(res.groundTargetPoint.z).toBeCloseTo(30, 1);
  });

  it('guards backward aiming with a weak mishit', () => {
    const res = SwipeShotCalculator.calculateShot(
      { x: 0, y: 1.0, z: -10 },
      { x: 0, y: 0, z: -10 },
      1,
      { x: 0, y: -1 },
      1.0,
      ShotType.Drive,
      false
    );
    expect(res.quality).toBe(HitQuality.Late);
    expect(res.launchVelocity.z).toBeGreaterThan(0);
    expect(res.speedKmh).toBeLessThan(25);
  });

  it('upgrades high powered Drive to Smash and applies apex serve bonus', () => {
    const smash = SwipeShotCalculator.calculateShot(
      { x: 0, y: 2.2, z: -3 },
      { x: 0, y: 0, z: -3 },
      1,
      { x: 0, y: 1 },
      0.8,
      ShotType.Drive,
      false
    );
    expect(smash.resolvedType).toBe(ShotType.Smash);

    const normalServe = SwipeShotCalculator.calculateShot(
      { x: 1.8, y: 2.5, z: -12.1 },
      { x: 1.8, y: 0, z: -12.1 },
      1,
      { x: -0.25, y: 0.96 },
      0.8,
      ShotType.Serve,
      true,
      0.6
    );
    const apexServe = SwipeShotCalculator.calculateShot(
      { x: 1.8, y: 2.85, z: -12.1 },
      { x: 1.8, y: 0, z: -12.1 },
      1,
      { x: -0.25, y: 0.96 },
      0.8,
      ShotType.Serve,
      true,
      0.95
    );
    expect(apexServe.speedKmh).toBeGreaterThan(normalServe.speedKmh);
    expect(apexServe.topspin).toBeGreaterThan(normalServe.topspin);
  });

  it('never clamps overcharged or wide shots inside the court lines', () => {
    const overcharge = SwipeShotCalculator.calculateShot(
      { x: 0, y: 1.0, z: -11.5 },
      { x: 0, y: 0, z: -11.5 },
      1,
      { x: 0, y: 1 },
      CourtConstants.ChargeMaxPower,
      ShotType.Drive,
      false
    );
    const simLong = BallPhysics.simulateUntilFirstBounceOrNet(
      { x: 0, y: 1.0, z: -11.5 },
      overcharge.launchVelocity,
      overcharge.topspin
    );
    expect(simLong.hitNet).toBe(false);
    expect(simLong.endPos.z).toBeGreaterThan(CourtConstants.CourtHalfLength + CourtConstants.LineCallGenerosity);

    const wide = SwipeShotCalculator.calculateShot(
      { x: 0, y: 1.0, z: -10.0 },
      { x: 0, y: 0, z: -10.0 },
      1,
      { x: 0.55, y: 0.835 },
      0.6,
      ShotType.Drive,
      false
    );
    const simWide = BallPhysics.simulateUntilFirstBounceOrNet(
      { x: 0, y: 1.0, z: -10.0 },
      wide.launchVelocity,
      wide.topspin
    );
    expect(simWide.endPos.x).toBeGreaterThan(CourtConstants.SinglesHalfWidth + CourtConstants.LineCallGenerosity);
  });

  it('applies stronger clay bounce speed retention for topspin than slice backspin', () => {
    const ballTop = new BallPhysics();
    ballTop.launch({ x: 0, y: 0.5, z: -3 }, { x: 0, y: -6, z: 12 }, 1.0, 0, ShotType.Drive);
    const ballSlice = new BallPhysics();
    ballSlice.launch({ x: 0, y: 0.5, z: -3 }, { x: 0, y: -6, z: 12 }, -1.0, 0, ShotType.Slice);

    for (let i = 0; i < 6; i++) {
      ballTop.stepSimulation(0.02);
      ballSlice.stepSimulation(0.02);
    }
    expect(ballTop.bouncesSinceHit).toBe(1);
    expect(ballSlice.bouncesSinceHit).toBe(1);
    expect(ballTop.velocity.z).toBeGreaterThan(ballSlice.velocity.z);
  });

  it('detects solid net collision vs net-cord clip accurately', () => {
    let hitSolid = false;
    const b1 = new BallPhysics();
    b1.onNetHit = (_pos, isCord) => {
      if (!isCord) hitSolid = true;
    };
    b1.launch({ x: 0, y: 0.5, z: -0.5 }, { x: 0, y: 0, z: 18 }, 0, 0, ShotType.Drive);
    b1.stepSimulation(0.05);
    expect(hitSolid).toBe(true);
    expect(b1.velocity.z).toBeLessThan(0);

    const b2 = new BallPhysics();
    let clipped = false;
    b2.onNetHit = (_pos, isCord) => {
      if (isCord) clipped = true;
    };
    b2.launch({ x: 0, y: 0.96, z: -0.3 }, { x: 0, y: 0, z: 18 }, 0, 0, ShotType.Drive);
    b2.stepSimulation(0.05);
    expect(clipped).toBe(true);
    expect(b2.hasClippedNetCordSinceHit).toBe(true);
    expect(b2.hasCrossedNetSinceHit).toBe(true);
  });
});

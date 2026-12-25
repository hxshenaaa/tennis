import {
  MatchPhase,
  ShotType,
  type MatchScoreState,
  type SwipeShotCommand,
  type Vec3
} from '../core/GameTypes';
import { clamp, SeededRng, vec2Norm, vec3Dist, vec3Len } from '../core/MathCoords';
import type { BallPhysics } from '../physics/BallPhysics';
import { TennisPlayerController } from './TennisPlayerController';

/**
 * Practice AI opponent for OfflineAI mode ("立即开打 · 单人 vs AI").
 * Uses the exact same SwipeShotCalculator + BallPhysics rules as human players
 * and includes realistic pace-dependent errors so rallies feel organic and fun.
 */
export class TennisAIController {
  private serveDelayTimer = 0.85;
  private tossStarted = false;
  private hitCooldown = 0;
  private rng: SeededRng;

  constructor(seed = 2026) {
    this.rng = new SeededRng(seed);
  }

  resetForPoint(): void {
    this.serveDelayTimer = 0.85;
    this.tossStarted = false;
    this.hitCooldown = 0;
  }

  tick(
    dt: number,
    phase: MatchPhase,
    score: MatchScoreState,
    aiPlayer: TennisPlayerController,
    humanPlayer: TennisPlayerController | null,
    ball: BallPhysics,
    onStartServeToss: (shotType: ShotType) => void,
    onSwing: (cmd: SwipeShotCommand) => void
  ): void {
    if (this.hitCooldown > 0) this.hitCooldown -= dt;

    // Serve logic
    if (
      (phase === MatchPhase.ServeReady || phase === MatchPhase.ServeToss) &&
      score.serverIndex === aiPlayer.playerIndex
    ) {
      aiPlayer.isCharging = this.tossStarted;
      this.serveDelayTimer -= dt;
      if (!this.tossStarted && this.serveDelayTimer <= 0.35) {
        this.tossStarted = true;
        onStartServeToss(ShotType.Serve);
      }
      if (this.serveDelayTimer <= 0) {
        this.tossStarted = false;
        this.serveDelayTimer = 1.1;

        const fwdSign = aiPlayer.forwardZSign; // -1 for P1
        const targetSideX = (score.isDeuceSide ? -1 : 1) * fwdSign;
        const targetX = targetSideX * this.rng.range(1.1, 3.2);
        const targetZ = fwdSign * this.rng.range(3.2, 5.4);
        const aim = vec2Norm({ x: targetX - aiPlayer.position.x, y: targetZ - aiPlayer.position.z });

        const power =
          score.serveAttempt === 1
            ? this.rng.range(0.72, 0.9)
            : this.rng.range(0.62, 0.74);

        onSwing({
          worldAimDirXZ: aim,
          rawPower: power,
          shotType: ShotType.Serve,
          tossHeightNorm: 0.6
        });
      }
      return;
    }

    if (phase !== MatchPhase.InRally) {
      aiPlayer.isCharging = false;
      return;
    }

    const incomingToAI = ball.isActive && ball.lastHitterIndex !== aiPlayer.playerIndex;
    let desiredPos: Vec3;
    if (incomingToAI) {
      desiredPos = ball.predictInterceptOnSide(aiPlayer.sideSign, aiPlayer.sideSign * 10.8);
    } else {
      desiredPos = {
        x: clamp(humanPlayer ? -humanPlayer.position.x * 0.25 : 0, -1.8, 1.8),
        y: 0,
        z: aiPlayer.sideSign * 10.8
      };
    }

    // Realistic speed cap slightly below max human speed so sharp winners can beat AI.
    aiPlayer.updateAIMovement(dt, desiredPos, 6.25, ball);

    if (incomingToAI && this.hitCooldown <= 0) {
      const onMySide = ball.position.z * aiPlayer.sideSign > 0.2;
      const inReach = TennisPlayerController.isBallInReach(ball.position, aiPlayer.position, 0.1);
      aiPlayer.isCharging = onMySide && vec3Dist(ball.position, aiPlayer.position) < 4.8;

      const readyHeight =
        ball.bouncesSinceHit >= 1 ||
        (ball.position.z * aiPlayer.sideSign < 4.5 &&
          ball.position.y > 0.95 &&
          ball.position.y < 2.2);

      if (onMySide && inReach && readyHeight) {
        this.hitCooldown = 0.45;
        aiPlayer.isCharging = false;

        const fwdSign = aiPlayer.forwardZSign;
        const oppX = humanPlayer ? humanPlayer.position.x : 0;
        let targetX: number;
        if (this.rng.next() < 0.55) {
          targetX = oppX > 0 ? this.rng.range(-3.3, -1.0) : this.rng.range(1.0, 3.3);
        } else {
          targetX = this.rng.range(-2.6, 2.6);
        }

        // Small realistic unforced-error chance under heavy ball speed.
        if (vec3Len(ball.velocity) > 24 && this.rng.next() < 0.16) {
          targetX += (targetX >= 0 ? 1 : -1) * 2.1;
        }

        const targetZ = fwdSign * 8.5;
        const aim = vec2Norm({ x: targetX - ball.position.x, y: targetZ - ball.position.z });

        let chosen: ShotType = ShotType.Drive;
        let power = this.rng.range(0.56, 0.8);
        if (humanPlayer && Math.abs(humanPlayer.position.z) < 4.8 && this.rng.next() < 0.35) {
          chosen = ShotType.Lob;
          power = this.rng.range(0.58, 0.78);
        } else if (this.rng.next() < 0.18) {
          chosen = ShotType.Slice;
          power = this.rng.range(0.52, 0.74);
        }

        onSwing({
          worldAimDirXZ: aim,
          rawPower: power,
          shotType: chosen,
          tossHeightNorm: 0.5
        });
      }
    } else {
      aiPlayer.isCharging = false;
    }
  }
}

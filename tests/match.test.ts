import { describe, expect, it } from 'vitest';
import { CourtConstants } from '../src/core/CourtConstants';
import {
  MatchFormat,
  MatchPhase,
  ShotType,
  getPointLabel,
  isMatchPointFor
} from '../src/core/GameTypes';
import { TennisAIController } from '../src/gameplay/TennisAIController';
import { TennisMatchManager, type NetworkAdapter } from '../src/gameplay/TennisMatchManager';
import { TennisPlayerController } from '../src/gameplay/TennisPlayerController';
import { SwipeInputController } from '../src/input/SwipeInputController';
import type { NetMessage } from '../src/network/NetProtocol';
import { BallPhysics } from '../src/physics/BallPhysics';

class MockNetwork implements NetworkAdapter {
  isConnected = false;
  pingMs = 0;
  peer: MockNetwork | null = null;
  onPeerConnected?: () => void;
  onPeerDisconnected?: (reason: string) => void;
  onConnectFailed?: (reason: string) => void;
  onMessageReceived?: (msg: NetMessage) => void;

  startHost(): string {
    return 'ACE-9999';
  }
  openJoinPanel(): void {}
  closeJoinPanel(): void {}
  joinRoom(): void {}
  sendMessage(msg: NetMessage): void {
    this.peer?.onMessageReceived?.(msg);
  }
  disconnect(): void {
    this.isConnected = false;
  }
}

function createMatchRig(net?: NetworkAdapter) {
  const ball = new BallPhysics();
  const p0 = new TennisPlayerController(0);
  const p1 = new TennisPlayerController(1);
  const ai = new TennisAIController(7);
  const input = new SwipeInputController();
  const match = new TennisMatchManager({ ball, p0, p1, ai, input, net });
  return { ball, p0, p1, ai, input, match };
}

describe('TennisPlayerController', () => {
  it('clamps serve positions symmetrically to Deuce and Ad halves for P0 and P1', () => {
    const p0Deuce = TennisPlayerController.clampServePosition({ x: -3, y: 0, z: -12 }, 0, true);
    expect(p0Deuce.x).toBe(CourtConstants.ServeMinSideX);
    expect(p0Deuce.z).toBe(-CourtConstants.ServeStartZ);

    const p1Deuce = TennisPlayerController.clampServePosition({ x: 3, y: 0, z: 12 }, 1, true);
    expect(p1Deuce.x).toBe(-CourtConstants.ServeMinSideX);
    expect(p1Deuce.z).toBe(CourtConstants.ServeStartZ);
  });

  it('triggers clay slide lunge with reach bonus and cooldown', () => {
    const p0 = new TennisPlayerController(0);
    const ball = new BallPhysics();
    ball.launch({ x: 3, y: 1.0, z: -10 }, { x: 0, y: 0, z: 0 }, 0, 1, ShotType.Drive);
    p0.useVirtualMove = true;
    p0.virtualMoveWASD = { x: 1, y: 0 };
    p0.virtualSlideRequested = true;

    p0.updateLocalMovement(0.02, null, ball, false, true, true, true);
    expect(p0.isSliding).toBe(true);
    expect(p0.velocity.x).toBeGreaterThan(13);
    expect(p0.slideCooldownRemaining).toBeGreaterThan(1.0);
  });
});

describe('TennisMatchManager & ITF Rules', () => {
  it('validates diagonal service box geometry accurately', () => {
    // P0 serving deuce side (+X) must land in North-West box (x in [-4.115, 0], z in [0, 6.4])
    expect(TennisMatchManager.isPointInServiceBox({ x: -2, y: 0.13, z: 4 }, 0, true)).toBe(true);
    expect(TennisMatchManager.isPointInServiceBox({ x: 2, y: 0.13, z: 4 }, 0, true)).toBe(false);
    expect(TennisMatchManager.isPointInServiceBox({ x: -2, y: 0.13, z: 7 }, 0, true)).toBe(false);

    // P1 serving deuce side (-X) must land in South-East box (x in [0, 4.115], z in [-6.4, 0])
    expect(TennisMatchManager.isPointInServiceBox({ x: 2, y: 0.13, z: -4 }, 1, true)).toBe(true);
    expect(TennisMatchManager.isPointInServiceBox({ x: -2, y: 0.13, z: -4 }, 1, true)).toBe(false);
  });

  it('transitions from ReadyOverlay -> Countdown -> ServeReady -> double fault point loss', () => {
    const { match } = createMatchRig();
    expect(match.phase).toBe(MatchPhase.ReadyOverlay);

    match.setFormat(MatchFormat.StandardBestOf3Games);
    match.startOfflineAI();
    expect(match.phase).toBe(MatchPhase.Countdown);

    for (let i = 0; i < 90; i++) match.fixedUpdate(0.02);
    expect(match.phase).toBe(MatchPhase.ServeReady);

    // First serve fault (shoot wide)
    match.tryExecuteAuthoritativeShot(
      0,
      { worldAimDirXZ: { x: 0.9, y: 0.4 }, rawPower: 0.9, shotType: ShotType.Serve, tossHeightNorm: 0.6 },
      false
    );
    expect(match.phase).toBe(MatchPhase.InRally);
    for (let i = 0; i < 120; i++) match.fixedUpdate(0.02);
    expect(match.phase).toBe(MatchPhase.ServeReady);
    expect(match.score.serveAttempt).toBe(2);

    // Second serve fault -> double fault awards point (15) to P1
    match.tryExecuteAuthoritativeShot(
      0,
      { worldAimDirXZ: { x: 0.9, y: 0.4 }, rawPower: 0.9, shotType: ShotType.Serve, tossHeightNorm: 0.6 },
      false
    );
    for (let i = 0; i < 130; i++) match.fixedUpdate(0.02);
    expect(match.score.p1Points).toBe(1);
    expect(getPointLabel(match.score, 1)).toBe('15');
    expect(match.score.serveAttempt).toBe(1);
  });

  it('forbids volley on serve return before first bounce', () => {
    const { match, ball, p1 } = createMatchRig();
    match.startOfflineAI();
    for (let i = 0; i < 90; i++) match.fixedUpdate(0.02);

    // P0 serves
    match.tryExecuteAuthoritativeShot(
      0,
      { worldAimDirXZ: { x: -0.22, y: 0.97 }, rawPower: 0.75, shotType: ShotType.Serve, tossHeightNorm: 0.65 },
      false
    );
    // Simulate until ball crosses net while still airborne above bounce
    for (let i = 0; i < 40; i++) {
      match.fixedUpdate(0.02);
      if (ball.hasCrossedNetSinceHit && ball.bouncesSinceHit === 0) break;
    }
    p1.placeAt({ x: ball.position.x, y: 0, z: Math.max(1.5, ball.position.z) });
    const attemptedVolley = match.tryExecuteAuthoritativeShot(
      1,
      { worldAimDirXZ: { x: 0, y: -1 }, rawPower: 0.6, shotType: ShotType.Drive, tossHeightNorm: 0.5 },
      false
    );
    expect(attemptedVolley).toBe(false);
  });

  it('synchronizes Host -> Client match start and snapshots', () => {
    const hostNet = new MockNetwork();
    const clientNet = new MockNetwork();
    hostNet.peer = clientNet;
    clientNet.peer = hostNet;
    hostNet.isConnected = true;
    clientNet.isConnected = true;

    const host = createMatchRig(hostNet);
    const client = createMatchRig(clientNet);

    host.match.startLanHost('Test Room');
    client.match.joinLanRoom('ACE-9999');
    hostNet.isConnected = true;
    clientNet.isConnected = true;

    hostNet.onPeerConnected?.();
    expect(host.match.phase).toBe(MatchPhase.Countdown);
    expect(client.match.phase).toBe(MatchPhase.Countdown);

    for (let i = 0; i < 90; i++) {
      host.match.fixedUpdate(0.02);
      client.match.fixedUpdate(0.02);
    }
    expect(host.match.phase).toBe(MatchPhase.ServeReady);
    expect(client.match.phase).toBe(MatchPhase.ServeReady);
    expect(isMatchPointFor(host.match.score, 0)).toBe(false);
  });
});

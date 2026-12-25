export enum NetworkRole {
  OfflineAI = 0,
  LanHost = 1,
  LanClient = 2
}

export enum MatchFormat {
  Tiebreak7 = 0,
  StandardBestOf3Games = 1
}

export enum MatchPhase {
  ReadyOverlay = 0,
  WaitingForOpponent = 1,
  Countdown = 2,
  ServeReady = 3,
  ServeToss = 4,
  InRally = 5,
  PointOver = 6,
  MatchOver = 7
}

export enum ShotType {
  Drive = 0,
  Slice = 1,
  Lob = 2,
  Serve = 3,
  Smash = 4
}

export enum HitQuality {
  Early = 0,
  Perfect = 1,
  Late = 2
}

export enum PointEndReason {
  None = 0,
  WinnerDoubleBounce = 1,
  OutLong = 2,
  OutWide = 3,
  HitNet = 4,
  ServeFaultNet = 5,
  ServeFaultOut = 6,
  ServeDoubleFault = 7,
  ServeLet = 8,
  ServeAce = 9
}

export interface Vec2 {
  x: number;
  y: number;
}

export interface Vec3 {
  x: number;
  y: number;
  z: number;
}

export interface SwipeShotCommand {
  worldAimDirXZ: Vec2;
  rawPower: number;
  shotType: ShotType;
  tossHeightNorm: number;
}

export interface ShotCalculationResult {
  launchVelocity: Vec3;
  topspin: number;
  quality: HitQuality;
  resolvedType: ShotType;
  speedKmh: number;
  aimAngleDeg: number;
}

export interface ShotTelemetry {
  hasData: boolean;
  hitterIndex: number;
  speedKmh: number;
  aimAngleDeg: number;
  shotType: ShotType;
  quality: HitQuality;
  verdict: string;
  isOutOrFault: boolean;
}

export interface DiscoveredRoomInfo {
  id: string;
  roomName: string;
  format: MatchFormat;
  source: 'tab' | 'ws' | 'peer';
  hostAddress?: string;
  lastSeenTime: number;
}

export interface MatchScoreState {
  p0Points: number;
  p1Points: number;
  p0Games: number;
  p1Games: number;
  serverIndex: number; // 0 or 1
  isDeuceSide: boolean; // true = right side of server (deuce court)
  serveAttempt: number; // 1 or 2
  format: MatchFormat;
  winnerIndex: number; // -1 = ongoing, 0 or 1 = winner
}

export function createMatchScoreState(
  format: MatchFormat = MatchFormat.Tiebreak7,
  initialServer = 0
): MatchScoreState {
  return {
    p0Points: 0,
    p1Points: 0,
    p0Games: 0,
    p1Games: 0,
    serverIndex: initialServer,
    isDeuceSide: true,
    serveAttempt: 1,
    format,
    winnerIndex: -1
  };
}

export function resetScore(
  score: MatchScoreState,
  matchFormat: MatchFormat,
  initialServer = 0
): void {
  score.p0Points = 0;
  score.p1Points = 0;
  score.p0Games = 0;
  score.p1Games = 0;
  score.serverIndex = initialServer;
  score.isDeuceSide = true;
  score.serveAttempt = 1;
  score.format = matchFormat;
  score.winnerIndex = -1;
}

export function cloneScore(s: MatchScoreState): MatchScoreState {
  return { ...s };
}

export function formatStandardPoint(own: number, opp: number): string {
  if (own >= 3 && opp >= 3) {
    if (own === opp) return '40';
    return own > opp ? 'AD' : '40';
  }
  switch (own) {
    case 0:
      return '0';
    case 1:
      return '15';
    case 2:
      return '30';
    case 3:
      return '40';
    default:
      return '40';
  }
}

export function getPointLabel(score: MatchScoreState, playerIndex: number): string {
  if (score.format === MatchFormat.Tiebreak7) {
    return String(playerIndex === 0 ? score.p0Points : score.p1Points);
  }
  const own = playerIndex === 0 ? score.p0Points : score.p1Points;
  const opp = playerIndex === 0 ? score.p1Points : score.p0Points;
  return formatStandardPoint(own, opp);
}

export function isMatchPointFor(score: MatchScoreState, playerIndex: number): boolean {
  if (score.winnerIndex >= 0) return false;
  const ownPts = playerIndex === 0 ? score.p0Points : score.p1Points;
  const oppPts = playerIndex === 0 ? score.p1Points : score.p0Points;

  if (score.format === MatchFormat.Tiebreak7) {
    return ownPts >= 6 && ownPts >= oppPts + 1;
  }

  const ownGames = playerIndex === 0 ? score.p0Games : score.p1Games;
  if (ownGames < 2) return false;
  return ownPts >= 3 && ownPts >= oppPts + 1;
}

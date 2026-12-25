import type {
  HitQuality,
  MatchFormat,
  MatchPhase,
  MatchScoreState,
  PointEndReason,
  ShotType,
  SwipeShotCommand,
  Vec3
} from '../core/GameTypes';

export enum GameEventKind {
  Hit = 1,
  Bounce = 2,
  NetHit = 3,
  PointEnd = 4,
  SwingAnim = 5
}

export interface MatchStartMessage {
  format: MatchFormat;
  initialServer: number;
  roomName: string;
}

export interface ClientInputMessage {
  posX: number;
  posZ: number;
  velX: number;
  velZ: number;
  isCharging: boolean;
  isServingToss: boolean;
  isSliding: boolean;
}

export interface StateSnapshotMessage {
  tick: number;
  phase: MatchPhase;
  phaseTimer: number;
  p0Pos: Vec3;
  p0Vel: Vec3;
  p0Charging: boolean;
  p0Sliding: boolean;
  p1Pos: Vec3;
  p1Vel: Vec3;
  p1Charging: boolean;
  p1Sliding: boolean;
  ballPos: Vec3;
  ballVel: Vec3;
  ballTopspin: number;
  ballActive: boolean;
  ballLastHitter: number;
  score: MatchScoreState;
  rallyHitCount: number;
}

export interface GameEventMessage {
  kind: GameEventKind;
  playerIndex: number;
  pos: Vec3;
  vel: Vec3;
  topspin: number;
  speedKmh: number;
  aimAngleDeg: number;
  quality: HitQuality;
  shotType: ShotType;
  flag: boolean;
  flag2: boolean;
  winnerIndex: number;
  reason: PointEndReason;
  callout: string;
  score: MatchScoreState;
}

export type NetMessage =
  | { type: 'hello'; data: { protocolVersion: number; playerName: string } }
  | { type: 'match_start'; data: MatchStartMessage }
  | { type: 'client_input'; data: ClientInputMessage }
  | { type: 'client_swipe'; data: SwipeShotCommand }
  | { type: 'snapshot'; data: StateSnapshotMessage }
  | { type: 'game_event'; data: GameEventMessage }
  | { type: 'rematch' }
  | { type: 'ping'; ts: number }
  | { type: 'pong'; ts: number };

/**
 * Exact ITF court dimensions, physics, player tuning, and networking constants
 * ported 1:1 from Unity AceRally.Core.CourtConstants.
 */
export const CourtConstants = {
  // Real ITF court dimensions in meters, centered at (0, 0, 0).
  // P0 (Host / Offline) defends South (-Z) and attacks North (+Z).
  // P1 (Client / AI) defends North (+Z) and attacks South (-Z).
  SinglesHalfWidth: 4.115,
  DoublesHalfWidth: 5.485,
  CourtHalfLength: 11.885,
  ServiceLineZ: 6.4,
  LineHalfThickness: 0.035,
  LineCallGenerosity: 0.06, // Ball footprint touching line counts IN.

  // Net dimensions
  NetCenterHeight: 0.914,
  NetPostHeight: 1.07,
  NetHalfWidth: 5.95,
  NetCordTolerance: 0.045,

  // Outer arena walls (keeps dead balls inside courtyard)
  ArenaHalfWidth: 9.5,
  ArenaHalfLength: 16.5,

  // Stylized tennis ball & physics constants
  BallRadius: 0.13,
  Gravity: 14.5,
  AirDrag: 0.008, // Light realistic quadratic drag so overpowered shots truly sail out.
  TopspinMagnusAccel: 3.8,
  BounceRestitutionY: 0.72,
  ClayBaseFrictionXZ: 0.78,

  // Player hit envelope & full-depth manual WASD movement
  HitReachHorizontal: 2.65,
  HitReachVerticalMax: 3.1,
  ClientLatencyReachForgiveness: 0.55,
  PlayerMoveSpeed: 8.2,
  PlayerChargeMoveMultiplier: 0.84,
  AutoAssistMoveSpeed: 5.8, // Capped below manual/sharp winners.
  PlayerAcceleration: 46,
  PlayerDeceleration: 38,
  PlayerMinX: -7.2,
  PlayerMaxX: 7.2,
  PlayerBaselineZ: 11.9,
  PlayerMinZFromNet: 1.15,
  PlayerMaxZFromNet: 14.8,

  // P1 clay slide lunge & visual-only hit-stop
  SlideDuration: 0.32,
  SlideRecoveryDuration: 0.18,
  SlideCooldown: 1.15,
  SlideInitialSpeed: 14.5,
  SlideEndSpeed: 3.5,
  SlideReachBonus: 0.55,
  VisualHitStopDuration: 0.028,

  // Scheme A charge / release swing parameters
  ChargeMinPower: 0.14,
  ChargeMaxPower: 1.26,
  ChargeOverchargeThreshold: 0.88,
  ChargeRatePerSec: 1.65,
  SwingBufferSeconds: 0.2,

  // Serve setup
  ServeStartZ: 12.1,
  ServeStartX: 1.8,
  ServeMinSideX: 0.4,
  ServeMaxSideX: 3.9,
  ServeDefaultContactY: 2.55,
  ServeMaxTossY: 3.15,
  ServeMinTossY: 2.15,

  // Fixed simulation timestep (matches Unity ProjectSettings/TimeManager.asset)
  FixedTimestep: 0.02,

  // Networking metadata
  ProtocolMagic: 'ACERALLY',
  ProtocolVersion: 1,
  SnapshotSendInterval: 0.02, // 50 Hz
  DiscoveryBroadcastInterval: 0.5,
  RoomExpireSeconds: 3.5
} as const;

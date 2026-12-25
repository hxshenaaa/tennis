namespace AceRally.Core
{
    public static class CourtConstants
    {
        // Real ITF court dimensions in meters, centered at (0, 0, 0).
        // P0 (Host / Offline) defends South (-Z) and attacks North (+Z).
        // P1 (Client / AI) defends North (+Z) and attacks South (-Z).
        public const float SinglesHalfWidth = 4.115f;
        public const float DoublesHalfWidth = 5.485f;
        public const float CourtHalfLength = 11.885f;
        public const float ServiceLineZ = 6.40f;
        public const float LineHalfThickness = 0.035f;
        public const float LineCallGenerosity = 0.06f; // Ball footprint touching line counts IN.

        // Net dimensions
        public const float NetCenterHeight = 0.914f;
        public const float NetPostHeight = 1.07f;
        public const float NetHalfWidth = 5.95f;
        public const float NetCordTolerance = 0.045f;

        // Outer arena walls (keeps dead balls inside courtyard)
        public const float ArenaHalfWidth = 9.5f;
        public const float ArenaHalfLength = 16.5f;

        // Stylized tennis ball & physics constants
        public const float BallRadius = 0.13f;
        public const float Gravity = 14.5f;
        public const float AirDrag = 0.008f; // Light realistic quadratic drag so overpowered shots truly sail out.
        public const float TopspinMagnusAccel = 3.8f;
        public const float BounceRestitutionY = 0.72f;
        public const float ClayBaseFrictionXZ = 0.78f;

        // Player hit envelope & full-depth manual WASD movement
        public const float HitReachHorizontal = 2.65f;
        public const float HitReachVerticalMax = 3.10f;
        public const float ClientLatencyReachForgiveness = 0.55f;
        public const float PlayerMoveSpeed = 8.2f;
        public const float PlayerChargeMoveMultiplier = 0.84f;
        public const float AutoAssistMoveSpeed = 5.8f; // Capped below manual/sharp winners.
        public const float PlayerAcceleration = 46f;
        public const float PlayerDeceleration = 38f;
        public const float PlayerMinX = -7.2f;
        public const float PlayerMaxX = 7.2f;
        public const float PlayerBaselineZ = 11.9f;
        public const float PlayerMinZFromNet = 1.15f;
        public const float PlayerMaxZFromNet = 14.8f;

        // P1 clay slide lunge & visual-only hit-stop
        public const float SlideDuration = 0.32f;
        public const float SlideRecoveryDuration = 0.18f;
        public const float SlideCooldown = 1.15f;
        public const float SlideInitialSpeed = 14.5f;
        public const float SlideEndSpeed = 3.5f;
        public const float SlideReachBonus = 0.55f;
        public const float VisualHitStopDuration = 0.028f;

        // Scheme A charge / release swing parameters
        public const float ChargeMinPower = 0.14f;
        public const float ChargeMaxPower = 1.26f;
        public const float ChargeOverchargeThreshold = 0.88f;
        public const float ChargeRatePerSec = 1.65f;
        public const float SwingBufferSeconds = 0.20f;

        // Serve setup
        public const float ServeStartZ = 12.10f;
        public const float ServeStartX = 1.80f;
        public const float ServeMinSideX = 0.40f;
        public const float ServeMaxSideX = 3.90f;
        public const float ServeDefaultContactY = 2.55f;
        public const float ServeMaxTossY = 3.15f;
        public const float ServeMinTossY = 2.15f;

        // Networking ports
        public const int DiscoveryPort = 47777;
        public const int GameTcpPort = 47778;
        public const string ProtocolMagic = "ACERALLY";
        public const int ProtocolVersion = 1;
        public const float SnapshotSendInterval = 0.02f; // 50 Hz
        public const float DiscoveryBroadcastInterval = 0.5f;
        public const float RoomExpireSeconds = 3.0f;
        public const int MaxPacketSize = 16384;
    }
}

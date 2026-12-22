using UnityEngine;

namespace ParkourController.Configs
{
    [CreateAssetMenu(fileName = "JumpConfig", menuName = "Parkour/Configs/Jump Config")]
    public sealed class JumpConfig : ScriptableObject
    {
        [Header("Forgiveness Timers (Seconds)")]
        [Min(0f)] public float coyoteDuration = 0.10f;
        [Min(0f)] public float jumpBufferDuration = 0.14f;
        [Min(0f)] public float rollBufferDuration = 0.15f;

        [Header("Pittman Metric Jump Derivation")]
        [Min(0.2f)] public float jumpHeight = 2.0f;       // Nominal H = 2.0 m (~2.065 m actual with Apex Hang)
        [Min(0.1f)] public float timeToApex = 0.40f;      // T_h = 0.40 s -> v0 = 10.0 m/s, g_base = -25.0 m/s^2
        [Range(0.05f, 0.40f)] public float apexVelocityRatio = 0.20f; // v_apex = 0.20 * v0 = 2.0 m/s

        [Header("4-Phase Gravity Multipliers")]
        [Min(0.1f)] public float ascentGravityMultiplier = 1.00f;    // -25.00 m/s^2
        [Min(0.1f)] public float apexHangGravityMultiplier = 0.55f;  // -13.75 m/s^2 inside |v_y| <= v_apex
        [Min(0.5f)] public float fallGravityMultiplier = 1.85f;      // -46.25 m/s^2 descending
        [Min(1.0f)] public float shortHopGravityMultiplier = 2.80f;  // -70.00 m/s^2 rising after Jump released
        public float terminalVelocity = -35.0f;

        [Header("Double Jump & Mid-Air Redirect")]
        [Min(0)] public int maxAirJumps = 1;
        [Min(0.2f)] public float doubleJumpHeight = 1.60f;            // ~8.94 m/s launch (~1.665 m actual with Apex Hang)
        [Min(0.02f)] public float doubleJumpLockoutAfterJump = 0.08f; // Prevents accidental same-press double fire
        [Min(110f)] public float doubleJumpYawBoostRate = 360f;       // deg/s mid-air redirect
        [Min(0f)] public float doubleJumpYawBoostDuration = 0.15f;    // seconds
        [Min(5f)] public float doubleJumpAirAccelBoost = 32f;         // m/s^2 planar redirect burst during boost

        [Header("3D Overhead Corner Correction (8-Ray Crown)")]
        [Range(0.20f, 0.70f)] public float overheadInnerRadiusRatio = 0.40f; // 0.14 m inner core -> 21 cm grace margin
        [Min(0.05f)] public float overheadMinLookahead = 0.15f;
        [Min(0.01f)] public float overheadExtraLookahead = 0.05f;
        [Range(0.01f, 0.08f)] public float overheadMaxNudgeStep = 0.08f;

        [Header("Landing Impact Tiers (Calibrated to -46.25 m/s^2 Fall Gravity)")]
        [Min(1f)] public float softLandMinSpeed = 4.0f;          // Minimum drop speed to register a SoftLand event
        [Min(5f)] public float softLandMaxSpeed = 16.4f;         // < 16.4 m/s (< 3.0 m drop, includes 13.48 m/s full jump)
        [Min(10f)] public float hardLandMinSpeed = 23.4f;        // >= 23.4 m/s (~6.0 m drop without roll)
        [Min(15f)] public float mandatoryHardLandSpeed = 27.9f;  // >= 27.9 m/s (~8.5 m drop; cannot roll in Stage 3)
        [Min(20f)] public float traumaMaxSpeed = 30.4f;          // ~10.0 m drop -> trauma^2 scales smoothly to 0.99

        [Header("Landing Recovery Durations & Locks")]
        [Min(0.05f)] public float softLandVisualDuration = 0.12f;
        [Min(0.05f)] public float heavyStumbleDuration = 0.25f;
        [Range(0.1f, 0.9f)] public float heavyStumbleSpeedRetention = 0.40f; // 40% planar speed retention
        [Min(0.10f)] public float hardLandDuration = 0.60f;                  // 0.50-0.65 s root-locked recovery
        [Range(0.5f, 1.0f)] public float hardLandUnlockNormalizedTime = 0.75f; // CanExit = false until 75% (0.45 s)

        public float PrimaryJumpVelocity { get; private set; }
        public float BaseGravity { get; private set; }
        public float ApexVelocityThreshold { get; private set; }
        public float DoubleJumpVelocity { get; private set; }

        private void OnEnable() => Precompute();
        private void OnValidate() => Precompute();

        private void Precompute()
        {
            float h = Mathf.Max(0.2f, jumpHeight);
            float t = Mathf.Max(0.1f, timeToApex);

            PrimaryJumpVelocity = (2f * h) / t;
            BaseGravity = (-2f * h) / (t * t);
            ApexVelocityThreshold = PrimaryJumpVelocity * apexVelocityRatio;
            DoubleJumpVelocity = Mathf.Sqrt(2f * Mathf.Abs(BaseGravity) * Mathf.Max(0.2f, doubleJumpHeight));
        }
    }
}
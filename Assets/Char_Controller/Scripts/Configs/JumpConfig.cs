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
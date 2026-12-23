using UnityEngine;

namespace ParkourController.Configs
{
    [CreateAssetMenu(fileName = "LocomotionConfig", menuName = "Parkour/Configs/Locomotion Config")]
    public sealed class LocomotionConfig : ScriptableObject
    {
        [Header("Capsule Metrics (Standing 1.80 m / Crouch 0.90 m)")]
        public float standingHeight = 1.80f;
        public float crouchHeight = 0.90f;
        public float capsuleRadius = 0.35f;
        public float baseStepOffset = 0.35f;
        public float slideStepOffset = 0.010f;
        public float minStepOffset = 0.001f;
        [Range(85f, 90f)] public float controllerSlopeLimit = 88f;

        [Header("Ground Speeds (m/s)")]
        [Min(0.1f)] public float walkSpeed = 2.2f;
        [Min(0.1f)] public float crouchSpeed = 2.6f;
        [Min(0.1f)] public float runSpeed = 5.5f;
        [Min(0.1f)] public float sprintSpeed = 8.5f;
        [Range(0.1f, 0.9f)] public float analogWalkThreshold = 0.55f;

        [Header("Slide Momentum & Downhill Gravity")]
        [Min(2.0f)] public float slideMinEntrySpeed = 6.2f;       // Must be sprinting / near-sprint to launch a slide
        [Min(0.0f)] public float slideEntryBoost = 2.5f;          // Forward burst added on slide entry
        [Min(4.0f)] public float slideInitialMinSpeed = 10.5f;    // Floor for initial slide speed
        [Min(6.0f)] public float slideMaxSpeed = 14.5f;           // Max speed sustained down steep hills
        [Min(1.0f)] public float slideExitSpeed = 2.8f;           // Auto-exits slide below this speed
        [Min(1.0f)] public float slideFlatDeceleration = 10.5f;   // Flat-ground damping (m/s^2)
        [Min(0.5f)] public float slideDownhillDrag = 5.5f;        // Opposing drag against |g_base| * sin(theta) downhill
        [Min(10f)] public float slideSteerRate = 75f;             // Subtle lateral curve rate (deg/s)
        [Min(0.1f)] public float slideMinDuration = 0.25f;        // Minimum commitment before manual cancel
        [Min(0.3f)] public float slideMaxFlatDuration = 0.95f;    // Flat/uphill duration cap (downhill sustains indefinitely)
        [Min(0.05f)] public float slideCooldown = 0.35f;          // Cooldown between consecutive slides

        [Header("Greybox Posture Visuals (Stage 2)")]
        public float standingCameraY = 1.45f;
        public float crouchCameraY = 0.85f;
        [Min(2f)] public float postureVisualLerpSpeed = 14f;

        [Header("Acceleration & Braking (m/s^2)")]
        [Min(1f)] public float groundAcceleration = 32f;
        [Min(1f)] public float groundDeceleration = 26f;
        [Min(0.5f)] public float airAcceleration = 10f;

        [Header("Speed-Scaled Yaw Turn Rate (deg/s vs. m/s)")]
        public AnimationCurve yawTurnRateBySpeed;
        [Min(30f)] public float airborneYawRate = 110f;

        [Header("Wall Push & Pivot Thresholds")]
        [Min(0.5f)] public float pivotMinSpeed = 4.0f;
        [Range(0.1f, 0.9f)] public float wallPushSpeedRatio = 0.35f;

        [Header("ExternalVelocity Exponential Decay (1/s)")]
        [Min(0.1f)] public float externalGroundDecay = 10.0f;
        [Min(0.1f)] public float externalAirDecay = 1.5f;

        [Header("Dual-Probe Grounding & SnapToGround")]
        [Range(0.5f, 0.95f)] public float sphereCastRadiusRatio = 0.85f;
        [Min(0.02f)] public float groundContactTolerance = 0.08f;
        [Min(0.10f)] public float snapToGroundMaxDist = 0.50f;
        [Min(1f)] public float snapToGroundMaxSpeed = 12.0f;
        [Min(0.005f)] public float snapToGroundGraceTime = 0.02f;
        [Min(0.01f)] public float jumpSnapSuppressTime = 0.06f;

        [Header("Steep-Slope Sliding & Normal-Biased Kick-Off Jump")]
        [Range(0.0f, 0.5f)] public float steepSlideFriction = 0.15f;
        [Min(2f)] public float steepSlideMaxSpeed = 16.0f;
        [Min(0.5f)] public float steepSlideLateralSpeed = 3.8f;
        [Min(1f)] public float steepSlideLateralAccel = 14.0f;
        [Min(0.02f)] public float steepContactTolerance = 0.08f;
        [Range(0.5f, 0.95f)] public float steepKickOffNormalWeight = 0.75f;
        [Range(0.05f, 0.5f)] public float steepKickOffUpWeight = 0.25f;
        [Range(0.5f, 1.1f)] public float steepKickOffSpeedRatio = 0.85f;
        [Min(0.05f)] public float steepKickOffAirLockDuration = 0.22f;

        [Header("Edge Slide-Off & Acute Wall Crease")]
        [Min(0.5f)] public float edgeSlidePushSpeed = 3.5f;
        [Range(-0.5f, 0.2f)] public float acuteCreaseDotThreshold = 0.05f;

        [Header("Slope Bounds & Baseline Gravity")]
        [Range(15f, 75f)] public float maxGroundAngle = 45f;
        public float baselineGravity = -25.0f;
        public float groundedStickVelocity = -2.0f;
        public float terminalVelocity = -35.0f;

        public float MinGroundDot { get; private set; }

        private void OnEnable() => Precompute();
        private void OnValidate() => Precompute();

        public float EvaluateYawTurnRate(float planarSpeed, bool isGrounded)
        {
            if (!isGrounded) return airborneYawRate;
            if (yawTurnRateBySpeed == null || yawTurnRateBySpeed.length < 2)
            {
                return 420f;
            }

            return Mathf.Clamp(yawTurnRateBySpeed.Evaluate(planarSpeed), 110f, 720f);
        }

        private void Precompute()
        {
            MinGroundDot = Mathf.Cos(maxGroundAngle * Mathf.Deg2Rad);

            if (yawTurnRateBySpeed == null || yawTurnRateBySpeed.length < 2)
            {
                yawTurnRateBySpeed = new AnimationCurve(
                    new Keyframe(0.8f, 720f),
                    new Keyframe(2.2f, 540f),
                    new Keyframe(5.5f, 420f),
                    new Keyframe(8.5f, 210f)
                );
            }
        }
    }
}
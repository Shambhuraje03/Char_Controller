using UnityEngine;

namespace ParkourController.Configs
{
    [CreateAssetMenu(fileName = "LocomotionConfig", menuName = "Parkour/Configs/Locomotion Config")]
    public sealed class LocomotionConfig : ScriptableObject
    {
        [Header("Capsule Metrics (Standing 1.80 m)")]
        public float standingHeight = 1.80f;
        public float capsuleRadius = 0.35f;
        public float baseStepOffset = 0.35f;
        public float minStepOffset = 0.001f;

        [Header("Ground Speeds (m/s)")]
        [Min(0.1f)] public float walkSpeed = 2.2f;
        [Min(0.1f)] public float runSpeed = 5.5f;
        [Min(0.1f)] public float sprintSpeed = 8.5f;
        [Range(0.1f, 0.9f)] public float analogWalkThreshold = 0.55f;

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
        [Min(0.1f)] public float externalGroundDecay = 10.0f; // Half-life 0.069s; 12 m/s travels ~1.20 m
        [Min(0.1f)] public float externalAirDecay = 1.5f;     // Half-life 0.462s

        [Header("Dual-Probe Grounding & SnapToGround")]
        [Range(0.5f, 0.95f)] public float sphereCastRadiusRatio = 0.85f;
        [Min(0.02f)] public float groundContactTolerance = 0.08f;
        [Min(0.10f)] public float snapToGroundMaxDist = 0.50f;
        [Min(1f)] public float snapToGroundMaxSpeed = 12.0f;
        [Min(0.005f)] public float snapToGroundGraceTime = 0.02f;
        [Min(0.01f)] public float jumpSnapSuppressTime = 0.06f;

        [Header("Edge Slide-Off & Acute Wall Crease")]
        [Min(0.5f)] public float edgeSlidePushSpeed = 3.5f;
        [Range(-0.5f, 0.2f)] public float acuteCreaseDotThreshold = 0.05f; // <= ~87-90 deg interior corner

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
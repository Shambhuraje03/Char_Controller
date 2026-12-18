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

        [Header("Slope Bounds")]
        [Range(15f, 75f)] public float maxGroundAngle = 45f;

        public float MinGroundDot { get; private set; }

        private void OnEnable() => Precompute();
        private void OnValidate() => Precompute();

        private void Precompute()
        {
            MinGroundDot = Mathf.Cos(maxGroundAngle * Mathf.Deg2Rad);
        }
    }
}
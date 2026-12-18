using UnityEngine;

namespace ParkourController.Configs
{
    [CreateAssetMenu(fileName = "ParkourConfig", menuName = "Parkour/Configs/Parkour Config")]
    public sealed class ParkourConfig : ScriptableObject
    {
        [Header("Layer Masks (Exclude Player Layer)")]
        public LayerMask solidEnvironmentMask;
        public LayerMask climbMask;
        public LayerMask movingPlatformMask;

        [Header("Climb & Shimmy Angles")]
        [Range(90f, 145f)] public float maxClimbAngle = 140f;
        [Range(10f, 80f)] public float shimmyLatchReleaseAngle = 45f;

        public float MinClimbDot { get; private set; }
        public float ShimmyLatchCos { get; private set; }

        private void OnEnable() => Precompute();
        private void OnValidate() => Precompute();

        private void Precompute()
        {
            MinClimbDot = Mathf.Cos(maxClimbAngle * Mathf.Deg2Rad);
            ShimmyLatchCos = Mathf.Cos(shimmyLatchReleaseAngle * Mathf.Deg2Rad);
        }
    }
}
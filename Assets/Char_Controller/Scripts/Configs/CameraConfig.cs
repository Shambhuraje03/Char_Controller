using UnityEngine;

namespace ParkourController.Configs
{
    [CreateAssetMenu(fileName = "CameraConfig", menuName = "Parkour/Configs/Camera Config")]
    public sealed class CameraConfig : ScriptableObject
    {
        [Header("Look & Framing (Populated in Stage 2)")]
        public float mouseSensitivity = 0.15f;
        public float gamepadDegreesPerSecond = 180f;

        private void OnEnable() => Precompute();
        private void OnValidate() => Precompute();

        private void Precompute() { }
    }
}
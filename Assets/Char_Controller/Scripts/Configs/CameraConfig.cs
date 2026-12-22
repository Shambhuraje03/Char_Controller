using UnityEngine;

namespace ParkourController.Configs
{
    [CreateAssetMenu(fileName = "CameraConfig", menuName = "Parkour/Configs/Camera Config")]
    public sealed class CameraConfig : ScriptableObject
    {
        [Header("Mouse Look (Frame-Integrated Delta Normalized by 1/dt)")]
        [Min(0.01f)] public float mouseSensitivityX = 0.15f;
        [Min(0.01f)] public float mouseSensitivityY = 0.15f;
        [Min(60f)] public float maxMouseDegPerSec = 1080f;
        public bool invertMouseX = false;
        public bool invertMouseY = false;

        [Header("Gamepad Right Stick (Rate-Based deg/sec)")]
        [Min(10f)] public float gamepadDegPerSecX = 200f;
        [Min(10f)] public float gamepadDegPerSecY = 160f;
        [Range(0.05f, 0.40f)] public float gamepadDeadzone = 0.15f;
        [Range(1.0f, 3.0f)] public float gamepadResponseExponent = 2.0f;
        public bool invertPadX = false;
        public bool invertPadY = false;

        [Header("Orbit Scale Zoom (dt-Safe Scroll)")]
        [Min(0.01f)] public float zoomSensitivity = 0.12f;
        public bool invertZoom = false;

        private void OnEnable() => Precompute();
        private void OnValidate() => Precompute();

        private void Precompute() { }
    }
}
using ParkourController.DebugTools;
using UnityEngine;

namespace ParkourController.Camera
{
    public sealed class PostCameraDriver : MonoBehaviour
    {
        [Header("Post-Camera Subscribers")]
        [SerializeField] private TelemetryHUD telemetryHUD;

        private void LateUpdate()
        {
            if (telemetryHUD != null)
            {
                telemetryHUD.RefreshHUD();
            }
        }
    }
}
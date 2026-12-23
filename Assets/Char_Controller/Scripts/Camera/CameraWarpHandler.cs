using ParkourController.Core;
using Unity.Cinemachine;
using UnityEngine;

namespace ParkourController.Camera
{
    public sealed class CameraWarpHandler : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private CharacterControllerFacade facade;
        [SerializeField] private CinemachineCamera cinemachineCamera;

        private void OnEnable()
        {
            if (facade != null)
            {
                facade.CameraWarpRequested += HandleCameraWarpRequested;
            }
        }

        private void OnDisable()
        {
            if (facade != null)
            {
                facade.CameraWarpRequested -= HandleCameraWarpRequested;
            }
        }

        private void HandleCameraWarpRequested(Vector3 positionDelta, bool hardCameraCut)
        {
            if (cinemachineCamera == null) return;

            if (hardCameraCut)
            {
                // Path 2: Hard Camera Cut (cancels damping & lookahead velocity cleanly)
                cinemachineCamera.PreviousStateIsValid = false;
            }
            else
            {
                // Path 1: Seamless Relative Warp (preserves orbit & damping)
                // Must pass the EXACT TrackingTarget assigned on CinemachineCamera
                Transform exactTarget = cinemachineCamera.Target.TrackingTarget;
                if (exactTarget != null)
                {
                    cinemachineCamera.OnTargetObjectWarped(exactTarget, positionDelta);
                }
            }
        }
    }
}
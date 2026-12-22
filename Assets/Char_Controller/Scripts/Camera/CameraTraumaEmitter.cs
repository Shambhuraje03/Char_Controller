using ParkourController.Core;
using Unity.Cinemachine;
using UnityEngine;

namespace ParkourController.Camera
{
    public sealed class CameraTraumaEmitter : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private CharacterControllerFacade facade;
        [SerializeField] private CinemachineImpulseSource impulseSource;

        private void OnEnable()
        {
            if (facade != null)
            {
                facade.CameraTraumaRequested += HandleCameraTraumaRequested;
            }
        }

        private void OnDisable()
        {
            if (facade != null)
            {
                facade.CameraTraumaRequested -= HandleCameraTraumaRequested;
            }
        }

        private void HandleCameraTraumaRequested(float trauma)
        {
            if (impulseSource == null || trauma <= 0.001f) return;

            float clampedTrauma = Mathf.Clamp01(trauma);
            float traumaSquared = clampedTrauma * clampedTrauma;
            impulseSource.GenerateImpulseWithVelocity(Vector3.down * traumaSquared);
        }
    }
}
using ParkourController.Core;
using UnityEngine;

namespace ParkourController.Motor
{
    public sealed class WarpPadTrigger : MonoBehaviour
    {
        [Header("Teleport Destination")]
        [SerializeField] private Transform destination;
        [SerializeField] private bool hardCameraCut = false;
        [Min(0.2f)][SerializeField] private float retriggerCooldown = 1.0f;

        private float _nextAllowedTime;

        private void OnTriggerEnter(Collider other)
        {
            if (destination == null || Time.unscaledTime < _nextAllowedTime) return;

            CharacterControllerFacade facade = other.GetComponentInParent<CharacterControllerFacade>();
            if (facade == null) return;

            _nextAllowedTime = Time.unscaledTime + retriggerCooldown;
            facade.Teleport(destination.position, destination.rotation, hardCameraCut);
        }
    }
}
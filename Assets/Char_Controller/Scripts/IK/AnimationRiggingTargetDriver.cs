using ParkourController.Core;
using UnityEngine;

namespace ParkourController.IK
{
    public sealed class AnimationRiggingTargetDriver : MonoBehaviour, ICharacterIK
    {
        private CharacterContext _context;
        private Animator _animator;
        private Transform _characterRoot;

        public bool IsInitialized { get; private set; }

        public void Initialize(CharacterContext context, Animator animator, Transform characterRoot)
        {
            _context = context;
            _animator = animator;
            _characterRoot = characterRoot;
            IsInitialized = true;
        }

        public void SyncTargetsPostMove() { }
        public void SetFootIKEnabled(bool enabled) { }
        public void SetWallHandIKEnabled(bool enabled) { }

        public void SetLedgeHandTargets(
            bool active,
            Vector3 leftHandPos, Quaternion leftHandRot,
            Vector3 rightHandPos, Quaternion rightHandRot)
        { }

        public void SetLookAtTarget(Vector3 worldPos, float weight) { }
        public void ResetAllWeightsImmediate() { }
    }
}
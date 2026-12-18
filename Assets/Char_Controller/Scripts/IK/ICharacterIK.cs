using ParkourController.Core;
using UnityEngine;

namespace ParkourController.IK
{
    public interface ICharacterIK
    {
        void Initialize(CharacterContext context, Animator animator, Transform characterRoot);
        void SyncTargetsPostMove();
        void SetFootIKEnabled(bool enabled);
        void SetWallHandIKEnabled(bool enabled);
        void SetLedgeHandTargets(
            bool active,
            Vector3 leftHandPos, Quaternion leftHandRot,
            Vector3 rightHandPos, Quaternion rightHandRot);
        void SetLookAtTarget(Vector3 worldPos, float weight);
        void ResetAllWeightsImmediate();
    }
}
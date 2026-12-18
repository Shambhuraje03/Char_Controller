using ParkourController.Configs;
using ParkourController.Core;
using ParkourController.IK;
using UnityEngine;

namespace ParkourController.Motor
{
    public sealed class HybridMovementMotor : MonoBehaviour
    {
        private CharacterContext _context;
        private CharacterController _cc;
        private LocomotionConfig _locomotionConfig;
        private JumpConfig _jumpConfig;
        private FluidFlightConfig _fluidFlightConfig;
        private ICharacterIK _ikSystem;

        public bool IsInitialized { get; private set; }

        public void Initialize(
            CharacterContext context,
            CharacterController cc,
            LocomotionConfig locomotionConfig,
            JumpConfig jumpConfig,
            FluidFlightConfig fluidFlightConfig,
            ICharacterIK ikSystem)
        {
            _context = context;
            _cc = cc;
            _locomotionConfig = locomotionConfig;
            _jumpConfig = jumpConfig;
            _fluidFlightConfig = fluidFlightConfig;
            _ikSystem = ikSystem;
            IsInitialized = true;
        }
    }
}
using ParkourController.Animation;
using ParkourController.Configs;
using ParkourController.Core;
using ParkourController.IK;

namespace ParkourController.HFSM
{
    public sealed class CharacterHFSM
    {
        private readonly CharacterContext _context;
        private readonly AnimatorBridge _animatorBridge;
        private readonly ICharacterIK _ikSystem;
        private readonly LocomotionConfig _locomotionConfig;
        private readonly JumpConfig _jumpConfig;
        private readonly ParkourConfig _parkourConfig;
        private readonly FluidFlightConfig _fluidFlightConfig;

        public CharacterHFSM(
            CharacterContext context,
            AnimatorBridge animatorBridge,
            ICharacterIK ikSystem,
            LocomotionConfig locomotionConfig,
            JumpConfig jumpConfig,
            ParkourConfig parkourConfig,
            FluidFlightConfig fluidFlightConfig)
        {
            _context = context;
            _animatorBridge = animatorBridge;
            _ikSystem = ikSystem;
            _locomotionConfig = locomotionConfig;
            _jumpConfig = jumpConfig;
            _parkourConfig = parkourConfig;
            _fluidFlightConfig = fluidFlightConfig;

            _context.ActiveStateLabel = "Grounded.Idle";
        }

        public void Tick(float dt)
        {
            // Full Priority Matrix transitions wired in Stage 3 (Step 15)
        }

        public void ForceAirborneFall()
        {
            _context.ActiveStateLabel = "Airborne.Fall";
        }

        public void ForceGroundedIdle()
        {
            _context.ActiveStateLabel = "Grounded.Idle";
        }
    }
}
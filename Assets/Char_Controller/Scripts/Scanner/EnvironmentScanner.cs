using ParkourController.Configs;
using ParkourController.Core;
using UnityEngine;

namespace ParkourController.Scanner
{
    public sealed class EnvironmentScanner : MonoBehaviour
    {
        private CharacterContext _context;
        private CharacterController _cc;
        private LocomotionConfig _locomotionConfig;
        private ParkourConfig _parkourConfig;
        private FluidFlightConfig _fluidFlightConfig;

        public bool IsInitialized { get; private set; }

        public void Initialize(
            CharacterContext context,
            CharacterController cc,
            LocomotionConfig locomotionConfig,
            ParkourConfig parkourConfig,
            FluidFlightConfig fluidFlightConfig)
        {
            _context = context;
            _cc = cc;
            _locomotionConfig = locomotionConfig;
            _parkourConfig = parkourConfig;
            _fluidFlightConfig = fluidFlightConfig;
            IsInitialized = true;
        }
    }
}
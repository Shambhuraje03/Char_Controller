using ParkourController.Configs;
using ParkourController.Core;
using UnityEngine;

namespace ParkourController.Input
{
    public sealed class InputReader : MonoBehaviour
    {
        private CharacterContext _context;
        private LocomotionConfig _locomotionConfig;
        private JumpConfig _jumpConfig;

        public bool IsInitialized { get; private set; }

        public void Initialize(CharacterContext context, LocomotionConfig locomotionConfig, JumpConfig jumpConfig)
        {
            _context = context;
            _locomotionConfig = locomotionConfig;
            _jumpConfig = jumpConfig;
            IsInitialized = true;
        }

        public void SetPaused(bool paused)
        {
            if (_context != null)
            {
                _context.IsPaused = paused;
            }
        }
    }
}
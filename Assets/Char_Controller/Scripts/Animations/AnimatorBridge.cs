using ParkourController.Core;
using UnityEngine;

namespace ParkourController.Animation
{
    public sealed class AnimatorBridge
    {
        private readonly Animator _animator;
        private readonly CharacterContext _context;

        public bool HasAnimator => _animator != null;

        public AnimatorBridge(Animator animator, CharacterContext context)
        {
            _animator = animator;
            _context = context;

            if (_animator != null)
            {
                _animator.keepAnimatorStateOnDisable = true;
            }
        }

        public void ResetAllParameters()
        {
            _context.LastRequestedBaseFullPathHash = 0;
            if (_animator == null) return;

            // Manual parameter reset hook populated in Stage 3 (Step 15)
        }
    }
}
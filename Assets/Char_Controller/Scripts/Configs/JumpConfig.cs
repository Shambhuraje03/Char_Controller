using UnityEngine;

namespace ParkourController.Configs
{
    [CreateAssetMenu(fileName = "JumpConfig", menuName = "Parkour/Configs/Jump Config")]
    public sealed class JumpConfig : ScriptableObject
    {
        [Header("Forgiveness Timers (Populated Fully in Stage 1–2)")]
        public float coyoteDuration = 0.12f;
        public float jumpBufferDuration = 0.14f;
        public float rollBufferDuration = 0.18f;

        private void OnEnable() => Precompute();
        private void OnValidate() => Precompute();

        private void Precompute() { }
    }
}
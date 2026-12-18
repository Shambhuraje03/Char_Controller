using UnityEngine;

namespace ParkourController.Configs
{
    [CreateAssetMenu(fileName = "FluidFlightConfig", menuName = "Parkour/Configs/Fluid & Flight Config")]
    public sealed class FluidFlightConfig : ScriptableObject
    {
        [Header("Water Layer Mask")]
        public LayerMask waterMask;

        private void OnEnable() => Precompute();
        private void OnValidate() => Precompute();

        private void Precompute() { }
    }
}
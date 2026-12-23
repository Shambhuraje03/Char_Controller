using ParkourController.Core;
using UnityEngine;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine.InputSystem;
#endif

namespace ParkourController.DebugTools
{
    public sealed class DebugTimeController : MonoBehaviour
    {
        [Header("Debug Impulse & Warp Tests (F5 / F6)")]
        [SerializeField] private CharacterControllerFacade facade;
        [SerializeField] private Transform warpSpawnTarget;
        [SerializeField] private float testKnockbackSpeed = 12.0f;

        [Header("Slow-Motion Tuning")]
        [SerializeField] private float slowMoTimeScale = 0.2f;
        [SerializeField] private float constantFixedDeltaTime = 0.02f;

        public bool IsSlowMoActive { get; private set; }
        public bool IsDebugFrozen { get; private set; }
        public int TargetFpsCap { get; private set; } = -1;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private static readonly int[] FpsCycle = { -1, 30, 60, 144 };
        private int _fpsCycleIndex;
        private bool _steppingSingleFrame;
        private int _stepStartFrame;

        private void Awake()
        {
            Time.fixedDeltaTime = constantFixedDeltaTime;
            Time.timeScale = 1f;
            Application.targetFrameRate = -1;
            TargetFpsCap = -1;
        }

        private void Update()
        {
            if (!Mathf.Approximately(Time.fixedDeltaTime, constantFixedDeltaTime))
            {
                Time.fixedDeltaTime = constantFixedDeltaTime;
            }

            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            // F4: Cycle framerate cap (Uncapped -> 30 -> 60 -> 144 FPS) for cross-framerate QA
            if (kb.f4Key.wasPressedThisFrame)
            {
                _fpsCycleIndex = (_fpsCycleIndex + 1) % FpsCycle.Length;
                TargetFpsCap = FpsCycle[_fpsCycleIndex];
                QualitySettings.vSyncCount = TargetFpsCap > 0 ? 0 : 1;
                Application.targetFrameRate = TargetFpsCap;
            }

            // F5: Seamless Relative Warp to Spawn | Shift+F5: Hard Camera Cut Warp to Spawn
            if (kb.f5Key.wasPressedThisFrame && facade != null && warpSpawnTarget != null)
            {
                bool hardCut = kb.leftShiftKey.isPressed || kb.rightShiftKey.isPressed;
                facade.Teleport(warpSpawnTarget.position, warpSpawnTarget.rotation, hardCut);
            }

            // F6: Apply horizontal 12 m/s knockback impulse along player forward
            if (kb.f6Key.wasPressedThisFrame && facade != null)
            {
                facade.ApplyExternalImpulse(facade.transform.forward * testKnockbackSpeed);
            }

            // F9: Toggle 1.0x <-> 0.2x slow motion
            if (kb.f9Key.wasPressedThisFrame)
            {
                IsSlowMoActive = !IsSlowMoActive;
                if (!IsDebugFrozen)
                {
                    Time.timeScale = IsSlowMoActive ? slowMoTimeScale : 1f;
                }
            }

            // F10: Toggle debug freeze (timeScale = 0)
            if (kb.f10Key.wasPressedThisFrame)
            {
                IsDebugFrozen = !IsDebugFrozen;
                _steppingSingleFrame = false;
                Time.timeScale = IsDebugFrozen ? 0f : (IsSlowMoActive ? slowMoTimeScale : 1f);
            }

            // F11: Advance exactly 1 frame while debug-frozen
            if (IsDebugFrozen && kb.f11Key.wasPressedThisFrame)
            {
                _steppingSingleFrame = true;
                _stepStartFrame = Time.frameCount;
                Time.timeScale = IsSlowMoActive ? slowMoTimeScale : 1f;
            }
        }

        private void LateUpdate()
        {
            if (_steppingSingleFrame && Time.frameCount > _stepStartFrame)
            {
                _steppingSingleFrame = false;
                Time.timeScale = 0f;
            }
        }

        private void OnDisable()
        {
            Time.timeScale = 1f;
            Time.fixedDeltaTime = constantFixedDeltaTime;
            Application.targetFrameRate = -1;
        }
#else
        private void Awake() => enabled = false;
#endif
    }
}
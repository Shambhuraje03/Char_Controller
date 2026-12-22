using ParkourController.Core;
using UnityEngine;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine.InputSystem;
#endif

namespace ParkourController.DebugTools
{
    public sealed class DebugTimeController : MonoBehaviour
    {
        [Header("Debug Impulse Test (F6)")]
        [SerializeField] private CharacterControllerFacade facade;
        [SerializeField] private float testKnockbackSpeed = 12.0f;

        [Header("Slow-Motion Tuning")]
        [SerializeField] private float slowMoTimeScale = 0.2f;
        [SerializeField] private float constantFixedDeltaTime = 0.02f;

        public bool IsSlowMoActive { get; private set; }
        public bool IsDebugFrozen { get; private set; }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private bool _steppingSingleFrame;
        private int _stepStartFrame;

        private void Awake()
        {
            Time.fixedDeltaTime = constantFixedDeltaTime;
            Time.timeScale = 1f;
        }

        private void Update()
        {
            if (!Mathf.Approximately(Time.fixedDeltaTime, constantFixedDeltaTime))
            {
                Time.fixedDeltaTime = constantFixedDeltaTime;
            }

            Keyboard kb = Keyboard.current;
            if (kb == null) return;

            // F6: Apply horizontal 12 m/s knockback impulse along player forward to test ExternalVelocity decay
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
        }
#else
        private void Awake() => enabled = false;
#endif
    }
}
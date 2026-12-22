using System;
using ParkourController.Configs;
using ParkourController.Core;
using Unity.Cinemachine;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ParkourController.Camera
{
    [Serializable]
    public sealed class DualDeviceLookReader : IInputAxisReader
    {
        public InputActionReference mouseDeltaAction;   // Gameplay/LookMouse (<Mouse>/delta)
        public InputActionReference gamepadStickAction; // Gameplay/LookGamepad (<Gamepad>/rightStick)
        public InputActionReference zoomScrollAction;   // Gameplay/Zoom (<Mouse>/scroll)
        public CameraConfig config;
        public bool isZoomAxis;
        public bool ignoreTimeScale = true;

        public float GetValue(UnityEngine.Object context, IInputAxisOwner.AxisDescriptor.Hints hint)
        {
            if (config == null) return 0f;

            float dt = ignoreTimeScale ? Time.unscaledDeltaTime : CinemachineCore.DeltaTime;
            if (dt <= 1e-5f) return 0f;

            // Dedicated "Orbit Scale" zoom channel (immune to Cinemachine 3.1.3+ RadialAxis Hints.Y overlap)
            if (isZoomAxis)
            {
                if (zoomScrollAction == null || zoomScrollAction.action == null) return 0f;

                float rawScrollY = zoomScrollAction.action.ReadValue<Vector2>().y;
                if (Mathf.Abs(rawScrollY) <= 1e-5f) return 0f;

                // Normalize Windows +/-120 wheel notches vs +/-1 trackpad/Linux deltas
                float notch = Mathf.Abs(rawScrollY) > 10f ? (rawScrollY / 120f) : rawScrollY;
                float sign = config.invertZoom ? 1f : -1f; // Wheel up zooms in (reduces Orbit Scale)

                // Divide by dt so DefaultInputAxisDriver's (* dt) cancels cleanly across 30/60/144 FPS
                return (notch * sign * config.zoomSensitivity) / dt;
            }

            Vector2 mouseDelta = (mouseDeltaAction != null && mouseDeltaAction.action != null)
                ? mouseDeltaAction.action.ReadValue<Vector2>()
                : Vector2.zero;

            Vector2 stickRaw = (gamepadStickAction != null && gamepadStickAction.action != null)
                ? gamepadStickAction.action.ReadValue<Vector2>()
                : Vector2.zero;

            // Normalize frame-integrated mouse delta into deg/sec and clamp OS pointer spikes
            float mouseRateX = Mathf.Clamp(
                (mouseDelta.x * config.mouseSensitivityX) / dt,
                -config.maxMouseDegPerSec,
                config.maxMouseDegPerSec);

            float mouseRateY = Mathf.Clamp(
                (mouseDelta.y * config.mouseSensitivityY) / dt,
                -config.maxMouseDegPerSec,
                config.maxMouseDegPerSec);

            // Shape rate-based gamepad stick with radial deadzone + exponential response curve
            float stickMag = stickRaw.magnitude;
            Vector2 stickShaped = Vector2.zero;
            if (stickMag > config.gamepadDeadzone)
            {
                float denom = Mathf.Max(1e-4f, 1f - config.gamepadDeadzone);
                float remapped = Mathf.Clamp01((stickMag - config.gamepadDeadzone) / denom);
                stickShaped = (stickRaw / stickMag) * Mathf.Pow(remapped, config.gamepadResponseExponent);
            }

            float padRateX = stickShaped.x * config.gamepadDegPerSecX * (config.invertPadX ? -1f : 1f);
            float mouseFinalX = mouseRateX * (config.invertMouseX ? -1f : 1f);

            // Standard third-person Y: pushing mouse/stick UP decreases orbital elevation angle (looks up)
            float padRateY = stickShaped.y * config.gamepadDegPerSecY * (config.invertPadY ? 1f : -1f);
            float mouseFinalY = mouseRateY * (config.invertMouseY ? 1f : -1f);

            return hint == IInputAxisOwner.AxisDescriptor.Hints.Y
                ? (mouseFinalY + padRateY)
                : (mouseFinalX + padRateX);
        }
    }

    public sealed class DualDeviceCameraInputController : InputAxisControllerBase<DualDeviceLookReader>
    {
        [Header("Shared References (Auto-Injected Into All Axis Readers)")]
        [SerializeField] private CharacterControllerFacade facade;
        [SerializeField] private CameraConfig cameraConfig;
        [SerializeField] private InputActionReference mouseDeltaAction;
        [SerializeField] private InputActionReference gamepadStickAction;
        [SerializeField] private InputActionReference zoomScrollAction;

        protected override void Reset()
        {
            base.Reset();
            IgnoreTimeScale = true;
            BindAllReaders();
        }

        protected override void OnValidate()
        {
            base.OnValidate();
            BindAllReaders();
        }

        protected override void OnEnable()
        {
            base.OnEnable();
            BindAllReaders();

            if (Application.isPlaying)
            {
                EnableBoundActions(true);
            }
        }

        protected override void OnDisable()
        {
            if (Application.isPlaying)
            {
                EnableBoundActions(false);
            }

            base.OnDisable();
        }

        protected override void InitializeControllerDefaultsForAxis(
            in IInputAxisOwner.AxisDescriptor axis,
            Controller controller)
        {
            bool isOrbitScale = string.Equals(axis.Name, "Orbit Scale", StringComparison.Ordinal);

            controller.Input.mouseDeltaAction = mouseDeltaAction;
            controller.Input.gamepadStickAction = gamepadStickAction;
            controller.Input.zoomScrollAction = zoomScrollAction;
            controller.Input.config = cameraConfig;
            controller.Input.isZoomAxis = isOrbitScale;
            controller.Input.ignoreTimeScale = IgnoreTimeScale;

            // Zero accel/decel on look for direct feel; subtle decel on zoom for smooth scroll stops
            controller.Driver.AccelTime = 0f;
            controller.Driver.DecelTime = isOrbitScale ? 0.06f : 0f;
        }

        private void Update()
        {
            if (!Application.isPlaying) return;
            if (facade != null && facade.Context != null && facade.Context.IsPaused) return;

            UpdateControllers();
        }

        private void BindAllReaders()
        {
            if (Controllers == null) return;

            for (int i = 0; i < Controllers.Count; i++)
            {
                Controller c = Controllers[i];
                if (c == null || c.Input == null) continue;

                c.Input.mouseDeltaAction = mouseDeltaAction;
                c.Input.gamepadStickAction = gamepadStickAction;
                c.Input.zoomScrollAction = zoomScrollAction;
                c.Input.config = cameraConfig;
                c.Input.isZoomAxis = string.Equals(c.Name, "Orbit Scale", StringComparison.Ordinal);
                c.Input.ignoreTimeScale = IgnoreTimeScale;
            }
        }

        private void EnableBoundActions(bool enable)
        {
            ToggleAction(mouseDeltaAction, enable);
            ToggleAction(gamepadStickAction, enable);
            ToggleAction(zoomScrollAction, enable);
        }

        private static void ToggleAction(InputActionReference actionRef, bool enable)
        {
            if (actionRef == null || actionRef.action == null) return;
            if (enable) actionRef.action.Enable();
            else actionRef.action.Disable();
        }
    }
}
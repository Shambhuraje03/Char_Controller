using ParkourController.Configs;
using ParkourController.Core;
using ParkourController.input;
using System;
using UnityEngine;
using UnityEngine.InputSystem;

namespace ParkourController.Input
{
    public sealed class InputReader : MonoBehaviour,
        ParkourInputActions.IGameplayActions,
        ParkourInputActions.IUIActions
    {
        [Header("Accessibility: Per-Action Hold vs. Toggle")]
        [SerializeField] private InputHoldMode sprintMode = InputHoldMode.Hold;
        [SerializeField] private InputHoldMode crouchMode = InputHoldMode.Toggle;
        [SerializeField] private InputHoldMode aimMode = InputHoldMode.Hold;
        [SerializeField] private InputHoldMode climbMode = InputHoldMode.Hold;

        [Header("Cursor Policy")]
        [SerializeField] private bool lockCursorOnStart = true;

        private const float ZeroInputSqrThreshold = 0.0025f; // 0.05^2 deadband for 3-frame Stop history

        private ParkourInputActions _controls;
        private CharacterContext _context;
        private LocomotionConfig _locomotionConfig;
        private JumpConfig _jumpConfig;
        private bool _wasEnabledBeforeInit;

        public bool IsInitialized { get; private set; }
        public event Action<bool> PauseStateChanged;

        public void Initialize(CharacterContext context, LocomotionConfig locomotionConfig, JumpConfig jumpConfig)
        {
            _context = context;
            _locomotionConfig = locomotionConfig;
            _jumpConfig = jumpConfig;

            _controls = new ParkourInputActions();
            _controls.Gameplay.SetCallbacks(this);
            _controls.UI.SetCallbacks(this);

            IsInitialized = true;

            if (isActiveAndEnabled || _wasEnabledBeforeInit)
            {
                ApplyActionMapIsolation(paused: false);
                ApplyCursorState(paused: false);
            }
        }

        private void OnEnable()
        {
            if (!IsInitialized)
            {
                _wasEnabledBeforeInit = true;
                return;
            }

            bool paused = _context != null && _context.IsPaused;
            ApplyActionMapIsolation(paused);
            ApplyCursorState(paused);
        }

        private void OnDisable()
        {
            if (_controls != null)
            {
                _controls.Gameplay.Disable();
                _controls.UI.Disable();
            }

            ClearTransientInputs(clearCrouchToggle: false);
        }

        private void OnDestroy()
        {
            if (_controls != null)
            {
                _controls.Gameplay.RemoveCallbacks(this);
                _controls.UI.RemoveCallbacks(this);
                _controls.Dispose();
                _controls = null;
            }

            PauseStateChanged = null;
        }

        private void Update()
        {
            if (!IsInitialized || _context == null) return;

            if (_context.IsPaused)
            {
                _context.DeltaTime = 0f;
                return;
            }

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            _context.DeltaTime = dt;

            // 1. Shift 3-frame rolling direction history (Horizon Zero Dawn Stop anti-stutter)
            _context.InputHistory[2] = _context.InputHistory[1];
            _context.InputHistory[1] = _context.InputHistory[0];
            _context.InputHistory[0] = _context.RawMoveInput;

            bool allThreeZero =
                _context.InputHistory[0].sqrMagnitude < ZeroInputSqrThreshold &&
                _context.InputHistory[1].sqrMagnitude < ZeroInputSqrThreshold &&
                _context.InputHistory[2].sqrMagnitude < ZeroInputSqrThreshold;

            _context.IsInputZeroFor3Frames = allThreeZero;

            // 2. Auto-cancel Sprint toggle when planar input zeroes across the 3-frame buffer
            if (sprintMode == InputHoldMode.Toggle && _context.SprintToggleActive && allThreeZero)
            {
                _context.SprintToggleActive = false;
            }

            // 3. Resolve effective Hold-vs-Toggle states
            _context.IsSprintActive = sprintMode == InputHoldMode.Hold
                ? _context.SprintHeld
                : _context.SprintToggleActive;

            _context.IsCrouchActive = crouchMode == InputHoldMode.Hold
                ? _context.CrouchHeld
                : _context.CrouchToggleActive;

            _context.IsAimActive = aimMode == InputHoldMode.Hold
                ? _context.AimHeld
                : _context.AimToggleActive;

            _context.IsClimbActive = climbMode == InputHoldMode.Hold
                ? _context.ClimbHeld
                : _context.ClimbToggleActive;

            // 4. Tick real-time float forgiveness & lockout timers (100% framerate-independent)
            if (_context.CoyoteTimer > 0f)
                _context.CoyoteTimer = Mathf.Max(0f, _context.CoyoteTimer - dt);

            if (_context.JumpBufferTimer > 0f)
                _context.JumpBufferTimer = Mathf.Max(0f, _context.JumpBufferTimer - dt);

            if (_context.RollBufferTimer > 0f)
                _context.RollBufferTimer = Mathf.Max(0f, _context.RollBufferTimer - dt);

            if (_context.LedgeDropCooldown > 0f)
                _context.LedgeDropCooldown = Mathf.Max(0f, _context.LedgeDropCooldown - dt);

            if (_context.AirControlLockTimer > 0f)
                _context.AirControlLockTimer = Mathf.Max(0f, _context.AirControlLockTimer - dt);

            _context.TimeSinceLastJump += dt;
        }

        public void SetPaused(bool paused)
        {
            if (_context == null) return;

            _context.IsPaused = paused;
            ClearTransientInputs(clearCrouchToggle: false);
            ApplyActionMapIsolation(paused);
            ApplyCursorState(paused);
        }

        private void OnApplicationFocus(bool hasFocus)
        {
            // Unconditionally wipe held keys, history, timers, and toggles on every focus change
            ClearTransientInputs(clearCrouchToggle: true);

            if (hasFocus && IsInitialized && _context != null)
            {
                ApplyActionMapIsolation(_context.IsPaused);
                ApplyCursorState(_context.IsPaused);
            }
        }

        private void ApplyActionMapIsolation(bool paused)
        {
            if (_controls == null) return;

            // Strict isolation: never leave Gameplay and UI enabled simultaneously
            if (paused)
            {
                _controls.Gameplay.Disable();
                _controls.UI.Enable();
            }
            else
            {
                _controls.UI.Disable();
                _controls.Gameplay.Enable();
            }
        }

        private void ApplyCursorState(bool paused)
        {
            if (!lockCursorOnStart) return;

            if (paused)
            {
                // Confined (not None) prevents multi-monitor cursor escape in borderless fullscreen
                Cursor.lockState = CursorLockMode.Confined;
                Cursor.visible = true;
            }
            else
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }
        }

        private void ClearTransientInputs(bool clearCrouchToggle)
        {
            if (_context == null) return;

            _context.RawMoveInput = Vector2.zero;
            _context.WorldMoveDir = Vector3.zero;
            _context.InputHistory[0] = Vector2.zero;
            _context.InputHistory[1] = Vector2.zero;
            _context.InputHistory[2] = Vector2.zero;
            _context.IsInputZeroFor3Frames = true;

            _context.JumpHeld = false;
            _context.SprintHeld = false;
            _context.CrouchHeld = false;
            _context.ClimbHeld = false;
            _context.AimHeld = false;

            _context.SprintToggleActive = false;
            _context.AimToggleActive = false;
            _context.ClimbToggleActive = false;
            if (clearCrouchToggle)
            {
                _context.CrouchToggleActive = false;
            }

            _context.IsSprintActive = false;
            _context.IsCrouchActive = _context.CrouchToggleActive;
            _context.IsAimActive = false;
            _context.IsClimbActive = false;

            _context.CoyoteTimer = 0f;
            _context.JumpBufferTimer = 0f;
            _context.RollBufferTimer = 0f;
        }

        private void TrackActiveDevice(InputAction.CallbackContext ctx)
        {
            if (_context == null || ctx.control == null) return;

            _context.ActiveInputDevice = ctx.control.device is Gamepad
                ? ActiveInputDeviceType.Gamepad
                : ActiveInputDeviceType.KeyboardMouse;
        }

        // ---------------- IGameplayActions ----------------

        public void OnMove(InputAction.CallbackContext ctx)
        {
            if (_context == null) return;
            TrackActiveDevice(ctx);

            Vector2 raw = ctx.ReadValue<Vector2>();
            _context.RawMoveInput = Vector2.ClampMagnitude(raw, 1f);
        }

        public void OnLookMouse(InputAction.CallbackContext ctx)
        {
            // Consumed directly by DualDeviceLookReader in Stage 2 (Step 6)
            if (ctx.performed) TrackActiveDevice(ctx);
        }

        public void OnLookGamepad(InputAction.CallbackContext ctx)
        {
            // Consumed directly by DualDeviceLookReader in Stage 2 (Step 6)
            if (ctx.performed) TrackActiveDevice(ctx);
        }

        public void OnZoom(InputAction.CallbackContext ctx)
        {
            // Consumed directly by DualDeviceLookReader in Stage 2 (Step 6)
        }

        public void OnJump(InputAction.CallbackContext ctx)
        {
            if (_context == null || _jumpConfig == null) return;
            TrackActiveDevice(ctx);

            if (ctx.performed)
            {
                _context.JumpHeld = true;
                _context.JumpBufferTimer = _jumpConfig.jumpBufferDuration;

                // Crouch auto-cancels on valid jump intent when standing headroom passes
                if (_context.HasStandingHeadroom)
                {
                    _context.CrouchToggleActive = false;
                }
            }
            else if (ctx.canceled)
            {
                _context.JumpHeld = false;
            }
        }

        public void OnSprint(InputAction.CallbackContext ctx)
        {
            if (_context == null) return;
            TrackActiveDevice(ctx);

            if (ctx.performed)
            {
                _context.SprintHeld = true;
                if (sprintMode == InputHoldMode.Toggle)
                {
                    _context.SprintToggleActive = !_context.SprintToggleActive;
                }
            }
            else if (ctx.canceled)
            {
                _context.SprintHeld = false;
            }
        }

        public void OnCrouch(InputAction.CallbackContext ctx)
        {
            if (_context == null || _jumpConfig == null) return;
            TrackActiveDevice(ctx);

            if (ctx.performed)
            {
                _context.CrouchHeld = true;
                _context.RollBufferTimer = _jumpConfig.rollBufferDuration;

                if (crouchMode == InputHoldMode.Toggle)
                {
                    if (!_context.CrouchToggleActive || _context.HasStandingHeadroom)
                    {
                        _context.CrouchToggleActive = !_context.CrouchToggleActive;
                    }
                }
            }
            else if (ctx.canceled)
            {
                _context.CrouchHeld = false;
            }
        }

        public void OnClimb(InputAction.CallbackContext ctx)
        {
            if (_context == null) return;
            TrackActiveDevice(ctx);

            if (ctx.performed)
            {
                _context.ClimbHeld = true;
                if (climbMode == InputHoldMode.Toggle)
                {
                    _context.ClimbToggleActive = !_context.ClimbToggleActive;
                }
            }
            else if (ctx.canceled)
            {
                _context.ClimbHeld = false;
            }
        }

        public void OnAim(InputAction.CallbackContext ctx)
        {
            if (_context == null) return;
            TrackActiveDevice(ctx);

            if (ctx.performed)
            {
                _context.AimHeld = true;
                if (aimMode == InputHoldMode.Toggle)
                {
                    _context.AimToggleActive = !_context.AimToggleActive;
                }
            }
            else if (ctx.canceled)
            {
                _context.AimHeld = false;
            }
        }

        public void OnPause(InputAction.CallbackContext ctx)
        {
            if (!ctx.performed || _context == null) return;
            TrackActiveDevice(ctx);
            PauseStateChanged?.Invoke(true);
        }

        // ---------------- IUIActions ----------------

        public void OnResume(InputAction.CallbackContext ctx)
        {
            if (!ctx.performed || _context == null) return;
            TrackActiveDevice(ctx);
            PauseStateChanged?.Invoke(false);
        }
    }
}
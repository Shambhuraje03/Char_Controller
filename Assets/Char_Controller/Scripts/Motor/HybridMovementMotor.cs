using ParkourController.Configs;
using ParkourController.Core;
using ParkourController.IK;
using UnityEngine;

namespace ParkourController.Motor
{
    public sealed class HybridMovementMotor : MonoBehaviour
    {
        private CharacterContext _context;
        private CharacterController _cc;
        private LocomotionConfig _locomotionConfig;
        private JumpConfig _jumpConfig;
        private FluidFlightConfig _fluidFlightConfig;
        private ICharacterIK _ikSystem;
        private Transform _cameraTransform;

        // Baseline Step-7 contact normal (upgraded to Dual-Probe Grounding in Step 8)
        private Vector3 _tickGroundNormal = Vector3.up;
        private bool _hasWalkableHitThisTick;

        public bool IsInitialized { get; private set; }

        public void Initialize(
            CharacterContext context,
            CharacterController cc,
            LocomotionConfig locomotionConfig,
            JumpConfig jumpConfig,
            FluidFlightConfig fluidFlightConfig,
            ICharacterIK ikSystem)
        {
            _context = context;
            _cc = cc;
            _locomotionConfig = locomotionConfig;
            _jumpConfig = jumpConfig;
            _fluidFlightConfig = fluidFlightConfig;
            _ikSystem = ikSystem;

            if (UnityEngine.Camera.main != null)
            {
                _cameraTransform = UnityEngine.Camera.main.transform;
            }

            IsInitialized = true;
        }

        private void Update()
        {
            if (!IsInitialized || _context == null || _cc == null) return;
            if (_context.IsPaused || _context.UseRootMotion) return;

            float dt = _context.DeltaTime;
            if (dt <= 1e-5f) return;

            // 1. Planar Walk / Run / Sprint velocity integration
            UpdatePlanarVelocity(dt);

            // 2. Speed-scaled yaw rotation (Free-Run vs. StrafeLockOn)
            UpdateYawRotation(dt);

            // 3. Baseline vertical velocity (replaced by 4-phase Verlet in Step 9)
            UpdateBaselineVertical(dt);

            // 4. Frame-rate-independent ExternalVelocity displacement & exponential decay
            Vector3 externalDisp = _context.ExternalVelocity * dt;
            float decayK = _context.IsGrounded
                ? _locomotionConfig.externalGroundDecay
                : _locomotionConfig.externalAirDecay;

            _context.ExternalVelocity *= Mathf.Exp(-decayK * dt);
            if (_context.ExternalVelocity.sqrMagnitude < 0.0004f)
            {
                _context.ExternalVelocity = Vector3.zero;
            }

            // 5. Single-Move()-Per-Tick Invariant
            Vector3 planarDisp = new Vector3(_context.Velocity.x, 0f, _context.Velocity.z) * dt;
            Vector3 totalDisplacement =
                planarDisp +
                new Vector3(0f, _context.VerticalDisplacementY, 0f) +
                _context.PlatformDisplacementDelta +
                externalDisp;

            _hasWalkableHitThisTick = false;
            _tickGroundNormal = Vector3.up;

            Vector3 prevPos = transform.position;
            if (_cc.enabled)
            {
                _context.LastCollisionFlags = _cc.Move(totalDisplacement);
            }
            else
            {
                transform.position += totalDisplacement;
                _context.LastCollisionFlags = CollisionFlags.None;
            }

            // 6. Ceiling head-bonk clamp
            if ((_context.LastCollisionFlags & CollisionFlags.Above) != 0 && _context.VerticalVelocity > 0f)
            {
                _context.VerticalVelocity = 0f;
            }

            // 7. Platform-relative post-collision velocity readback
            Vector3 actualWorldDisp = transform.position - prevPos - _context.PlatformDisplacementDelta;
            Vector3 actualVel = actualWorldDisp / dt;
            _context.ActualVelocity = actualVel;
            _context.ActualPlanarSpeed = new Vector2(actualVel.x, actualVel.z).magnitude;

            _context.IsRunningIntoWall =
                (_context.RawMoveInput.sqrMagnitude > 0.25f) &&
                (_context.ActualPlanarSpeed < _locomotionConfig.pivotMinSpeed * _locomotionConfig.wallPushSpeedRatio) &&
                ((_context.LastCollisionFlags & CollisionFlags.Sides) != 0);

            // 8. Baseline Step-7 grounding snapshot (upgraded to Dual-Probe + SnapToGround in Step 8)
            UpdateBaselineGrounding(dt);

            // 9. Update telemetry state label
            UpdateStateLabel();
        }

        private void UpdatePlanarVelocity(float dt)
        {
            Vector3 desiredDir = _context.WorldMoveDir;
            desiredDir.y = 0f;
            float inputMag = _context.RawMoveInput.magnitude;

            Vector3 targetPlanarVel = Vector3.zero;
            if (desiredDir.sqrMagnitude > 1e-6f && inputMag > 0.01f)
            {
                desiredDir.Normalize();
                float targetSpeed = ResolveTargetSpeed(inputMag);
                targetPlanarVel = desiredDir * targetSpeed;
            }

            Vector3 currentPlanarVel = new Vector3(_context.Velocity.x, 0f, _context.Velocity.z);
            float accel = targetPlanarVel.sqrMagnitude > 1e-4f
                ? (_context.IsGrounded ? _locomotionConfig.groundAcceleration : _locomotionConfig.airAcceleration)
                : (_context.IsGrounded ? _locomotionConfig.groundDeceleration : _locomotionConfig.airAcceleration * 0.5f);

            Vector3 nextPlanarVel = Vector3.MoveTowards(currentPlanarVel, targetPlanarVel, accel * dt);

            _context.Velocity.x = nextPlanarVel.x;
            _context.Velocity.z = nextPlanarVel.z;
            _context.PlanarSpeed = nextPlanarVel.magnitude;
        }

        private float ResolveTargetSpeed(float inputMag)
        {
            if (_context.IsSprintActive && !_context.IsWalkActive)
            {
                return _locomotionConfig.sprintSpeed;
            }

            if (_context.IsWalkActive || inputMag <= _locomotionConfig.analogWalkThreshold)
            {
                float walkScale = _context.IsWalkActive
                    ? 1f
                    : Mathf.Clamp01(inputMag / Mathf.Max(0.05f, _locomotionConfig.analogWalkThreshold));
                return _locomotionConfig.walkSpeed * Mathf.Max(0.35f, walkScale);
            }

            // Smooth ramp from Walk to Run for partial gamepad stick deflection; full 5.5 m/s on keyboard
            float t = Mathf.InverseLerp(_locomotionConfig.analogWalkThreshold, 1f, inputMag);
            return Mathf.Lerp(_locomotionConfig.walkSpeed, _locomotionConfig.runSpeed, t);
        }

        private void UpdateYawRotation(float dt)
        {
            Vector3 targetForward = Vector3.zero;

            if (_context.OrientationMode == CharacterOrientationMode.StrafeLockOn)
            {
                if (_cameraTransform == null && UnityEngine.Camera.main != null)
                {
                    _cameraTransform = UnityEngine.Camera.main.transform;
                }

                if (_cameraTransform != null)
                {
                    targetForward = _cameraTransform.forward;
                    targetForward.y = 0f;
                }
            }
            else if (_context.WorldMoveDir.sqrMagnitude > 1e-4f)
            {
                targetForward = _context.WorldMoveDir;
                targetForward.y = 0f;
            }

            if (targetForward.sqrMagnitude < 1e-6f)
            {
                _context.CurrentYawTurnRate = 0f;
                return;
            }

            targetForward.Normalize();

            // Speed-scaled yaw turn rate: crisp 720 deg/s launch -> 210 deg/s wide sprint arc
            float speedForCurve = Mathf.Max(_context.ActualPlanarSpeed, _context.PlanarSpeed * 0.5f);
            float maxYawRate = _locomotionConfig.EvaluateYawTurnRate(speedForCurve, _context.IsGrounded);
            _context.CurrentYawTurnRate = maxYawRate;

            Quaternion targetRot = Quaternion.LookRotation(targetForward, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, maxYawRate * dt);
        }

        private void UpdateBaselineVertical(float dt)
        {
            if (_context.IsGrounded && _context.VerticalVelocity <= 0f)
            {
                _context.VerticalVelocity = _locomotionConfig.groundedStickVelocity;
                _context.VerticalDisplacementY = _context.VerticalVelocity * dt;
            }
            else
            {
                float prevVelY = _context.VerticalVelocity;
                _context.VerticalVelocity = Mathf.Max(
                    _locomotionConfig.terminalVelocity,
                    prevVelY + _locomotionConfig.baselineGravity * dt);
                _context.VerticalDisplacementY = 0.5f * (prevVelY + _context.VerticalVelocity) * dt;
            }

            _context.Velocity.y = _context.VerticalVelocity;
        }

        private void UpdateBaselineGrounding(float dt)
        {
            bool belowHit = (_context.LastCollisionFlags & CollisionFlags.Below) != 0;
            bool groundedNow = belowHit && (_hasWalkableHitThisTick || _context.VerticalVelocity <= 0.01f);

            _context.IsGrounded = groundedNow;

            if (groundedNow)
            {
                _context.GroundNormal = _hasWalkableHitThisTick ? _tickGroundNormal : Vector3.up;
                _context.SlopeAngle = Vector3.Angle(Vector3.up, _context.GroundNormal);
                _context.TimeSinceLastGrounded = 0f;
                _context.PeakDownwardSpeed = 0f;
                if (_jumpConfig != null)
                {
                    _context.CoyoteTimer = _jumpConfig.coyoteDuration;
                }
            }
            else
            {
                _context.GroundNormal = Vector3.up;
                _context.SlopeAngle = 0f;
                _context.TimeSinceLastGrounded += dt;
                if (_context.VerticalVelocity < 0f)
                {
                    _context.PeakDownwardSpeed = Mathf.Max(_context.PeakDownwardSpeed, -_context.VerticalVelocity);
                }
            }
        }

        private void UpdateStateLabel()
        {
            if (!_context.IsGrounded)
            {
                _context.ActiveStateLabel = "Airborne.Fall";
                return;
            }

            if (_context.IsInputZeroFor3Frames && _context.ActualPlanarSpeed < 0.15f)
            {
                _context.ActiveStateLabel = "Grounded.Idle";
            }
            else if (_context.IsSprintActive && !_context.IsWalkActive)
            {
                _context.ActiveStateLabel = "Grounded.Sprint";
            }
            else if (_context.IsWalkActive || _context.RawMoveInput.magnitude <= _locomotionConfig.analogWalkThreshold)
            {
                _context.ActiveStateLabel = "Grounded.Walk";
            }
            else
            {
                _context.ActiveStateLabel = "Grounded.Run";
            }
        }

        private void OnControllerColliderHit(ControllerColliderHit hit)
        {
            if (_locomotionConfig == null) return;

            if (hit.normal.y >= _locomotionConfig.MinGroundDot)
            {
                _hasWalkableHitThisTick = true;
                _tickGroundNormal = hit.normal;
            }
        }
    }
}
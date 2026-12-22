using ParkourController.Configs;
using ParkourController.Core;
using ParkourController.DebugTools;
using ParkourController.IK;
using UnityEngine;

namespace ParkourController.Motor
{
    public sealed class HybridMovementMotor : MonoBehaviour
    {
        private struct WallContactEntry
        {
            public Vector3 Normal;
            public int LastHitFrame;
        }

        private const int MaxTrackedWalls = 4;
        private readonly WallContactEntry[] _wallContacts = new WallContactEntry[MaxTrackedWalls];
        private int _wallContactCount;

        private CharacterContext _context;
        private CharacterController _cc;
        private LocomotionConfig _locomotionConfig;
        private JumpConfig _jumpConfig;
        private FluidFlightConfig _fluidFlightConfig;
        private ICharacterIK _ikSystem;
        private Transform _cameraTransform;

        private bool _hadWalkableCollisionHit;
        private Vector3 _collisionWalkableNormal = Vector3.up;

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

            // 1. Evaluate Dual-Probe Grounding + SnapToGround() before velocity integration
            bool groundedForTick = EvaluateGroundingAndSnap(dt, out float snapDownDeltaY);

            // 2. Planar Walk / Run / Sprint velocity integration
            UpdatePlanarVelocity(dt, groundedForTick);

            // 3. Speed-scaled yaw rotation (Free-Run vs. StrafeLockOn)
            UpdateYawRotation(dt, groundedForTick);

            // 4. ExternalVelocity exponential decay (frame-rate independent)
            Vector3 externalDisp = _context.ExternalVelocity * dt;
            float decayK = groundedForTick
                ? _locomotionConfig.externalGroundDecay
                : _locomotionConfig.externalAirDecay;

            _context.ExternalVelocity *= Mathf.Exp(-decayK * dt);
            if (_context.ExternalVelocity.sqrMagnitude < 0.0004f)
            {
                _context.ExternalVelocity = Vector3.zero;
            }

            // 5. Build displacement: slope projection, static slope-creep cancellation, or airborne gravity
            Vector3 moveDisp = BuildPrimaryDisplacement(dt, groundedForTick, snapDownDeltaY);

            // 6. Platform edge-floating slide-off when half-off a ledge lip
            Vector3 edgeSlideDisp = ComputeEdgeFloatingSlideOff(dt, groundedForTick);

            // 7. Combine total displacement and apply Acute Concave Wall-Crease projection
            Vector3 totalDisplacement =
                moveDisp +
                edgeSlideDisp +
                _context.PlatformDisplacementDelta +
                externalDisp;

            totalDisplacement = ApplyAcuteWallCreaseProjection(totalDisplacement);

            // 8. Execute Single-Move()-Per-Tick Invariant
            _hadWalkableCollisionHit = false;
            _collisionWalkableNormal = Vector3.up;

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

            // 9. Ceiling head-bonk clamp
            if ((_context.LastCollisionFlags & CollisionFlags.Above) != 0 && _context.VerticalVelocity > 0f)
            {
                _context.VerticalVelocity = 0f;
            }

            // 10. Platform-relative post-collision velocity readback
            Vector3 actualWorldDisp = transform.position - prevPos - _context.PlatformDisplacementDelta;
            Vector3 actualVel = actualWorldDisp / dt;
            _context.ActualVelocity = actualVel;
            _context.ActualPlanarSpeed = new Vector2(actualVel.x, actualVel.z).magnitude;

            _context.IsRunningIntoWall =
                (_context.RawMoveInput.sqrMagnitude > 0.25f) &&
                (_context.ActualPlanarSpeed < _locomotionConfig.pivotMinSpeed * _locomotionConfig.wallPushSpeedRatio) &&
                ((_context.LastCollisionFlags & CollisionFlags.Sides) != 0);

            // 11. Finalize post-move grounding timers & coyote window
            FinalizePostMoveGrounding(dt, groundedForTick);

            // 12. Update telemetry state label
            UpdateStateLabel();
        }

        private bool EvaluateGroundingAndSnap(float dt, out float snapDownDeltaY)
        {
            snapDownDeltaY = 0f;
            _context.SnappedToGroundThisTick = false;

            bool jumpSuppress = _context.TimeSinceLastJump <= _locomotionConfig.jumpSnapSuppressTime;
            bool swimming = _context.Submergence >= 0.5f;

            if (jumpSuppress || swimming || _context.VerticalVelocity > 0.1f)
            {
                return false;
            }

            float contactTol = _locomotionConfig.groundContactTolerance + _cc.skinWidth;

            if (_context.HasWalkableGround && _context.GroundGap <= contactTol)
            {
                return true;
            }

            float descendingExtra = Mathf.Max(0f, -_context.PlatformDisplacementDelta.y);
            float maxSnapDist = _locomotionConfig.snapToGroundMaxDist + descendingExtra;

            bool canSnap =
                _context.TimeSinceLastGrounded <= _locomotionConfig.snapToGroundGraceTime &&
                _context.PlanarSpeed <= _locomotionConfig.snapToGroundMaxSpeed &&
                _context.HasWalkableGround &&
                _context.GroundGap > contactTol &&
                _context.GroundGap <= maxSnapDist;

            if (canSnap)
            {
                _context.SnappedToGroundThisTick = true;
                snapDownDeltaY = -(_context.GroundGap + _cc.skinWidth);
                return true;
            }

            return false;
        }

        private void UpdatePlanarVelocity(float dt, bool groundedForTick)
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
                ? (groundedForTick ? _locomotionConfig.groundAcceleration : _locomotionConfig.airAcceleration)
                : (groundedForTick ? _locomotionConfig.groundDeceleration : _locomotionConfig.airAcceleration * 0.5f);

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

            float t = Mathf.InverseLerp(_locomotionConfig.analogWalkThreshold, 1f, inputMag);
            return Mathf.Lerp(_locomotionConfig.walkSpeed, _locomotionConfig.runSpeed, t);
        }

        private void UpdateYawRotation(float dt, bool groundedForTick)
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

            float speedForCurve = Mathf.Max(_context.ActualPlanarSpeed, _context.PlanarSpeed * 0.5f);
            float maxYawRate = _locomotionConfig.EvaluateYawTurnRate(speedForCurve, groundedForTick);
            _context.CurrentYawTurnRate = maxYawRate;

            Quaternion targetRot = Quaternion.LookRotation(targetForward, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, maxYawRate * dt);
        }

        private Vector3 BuildPrimaryDisplacement(float dt, bool groundedForTick, float snapDownDeltaY)
        {
            Vector3 planarVel = new Vector3(_context.Velocity.x, 0f, _context.Velocity.z);

            if (groundedForTick)
            {
                Vector3 groundNormal = _context.GroundNormal.sqrMagnitude > 0.001f
                    ? _context.GroundNormal.normalized
                    : Vector3.up;

                bool isStaticOnSlope =
                    planarVel.sqrMagnitude < 0.01f &&
                    _context.RawMoveInput.sqrMagnitude < 0.0025f &&
                    _context.ExternalVelocity.sqrMagnitude < 0.0025f &&
                    !_context.SnappedToGroundThisTick;

                if (isStaticOnSlope)
                {
                    // Static Slope-Creep Cancellation: return Vector3.zero so PhysX CharacterController
                    // neither slides downhill nor runs an uphill horizontal step-up sweep.
                    _context.Velocity.x = 0f;
                    _context.Velocity.z = 0f;
                    _context.PlanarSpeed = 0f;
                    _context.VerticalVelocity = 0f;
                    _context.Velocity.y = 0f;
                    _context.VerticalDisplacementY = 0f;
                    return Vector3.zero;
                }

                // Moving on walkable ground: project planar velocity along slope tangent
                Vector3 slopeVel = Vector3.ProjectOnPlane(planarVel, groundNormal);
                if (slopeVel.sqrMagnitude > 1e-6f)
                {
                    slopeVel = slopeVel.normalized * planarVel.magnitude;
                }

                float stickY = _context.SnappedToGroundThisTick
                    ? snapDownDeltaY
                    : _locomotionConfig.groundedStickVelocity * dt;

                // Keep VerticalVelocity at 0 while grounded so uphill slopeVel.y never trips airborne guards
                _context.VerticalVelocity = 0f;
                _context.Velocity.y = slopeVel.y;
                _context.VerticalDisplacementY = slopeVel.y * dt + stickY;

                return slopeVel * dt + new Vector3(0f, stickY, 0f);
            }
            else
            {
                // Airborne baseline Verlet gravity (upgraded to 4-phase Jump/Fall in Step 9)
                float prevVelY = _context.VerticalVelocity;
                _context.VerticalVelocity = Mathf.Max(
                    _locomotionConfig.terminalVelocity,
                    prevVelY + _locomotionConfig.baselineGravity * dt);
                _context.VerticalDisplacementY = 0.5f * (prevVelY + _context.VerticalVelocity) * dt;
                _context.Velocity.y = _context.VerticalVelocity;

                return planarVel * dt + new Vector3(0f, _context.VerticalDisplacementY, 0f);
            }
        }

        private Vector3 ComputeEdgeFloatingSlideOff(float dt, bool groundedForTick)
        {
            _context.IsEdgeFloating = false;
            if (groundedForTick) return Vector3.zero;

            float contactTol = _locomotionConfig.groundContactTolerance + _cc.skinWidth;
            bool centerSupportsFeet = _context.CenterGroundHit && _context.CenterGroundGap <= contactTol;
            bool sphereOnSteepLip =
                _context.SphereGroundHit &&
                _context.SphereGroundGap <= contactTol + 0.08f &&
                _context.SphereGroundNormal.y < _locomotionConfig.MinGroundDot &&
                _context.SphereGroundNormal.y > 0.01f;

            if (!centerSupportsFeet && sphereOnSteepLip)
            {
                Vector3 slideDir = new Vector3(_context.SphereGroundNormal.x, 0f, _context.SphereGroundNormal.z);
                if (slideDir.sqrMagnitude > 1e-4f)
                {
                    slideDir.Normalize();
                    _context.IsEdgeFloating = true;

                    if (ParkourDebugDraw.IsDrawingEnabled)
                    {
                        ParkourDebugDraw.Ray(transform.position + Vector3.up * 0.25f, slideDir, 0.9f, DebugProbeColors.ShortStepAndGrid);
                    }

                    return slideDir * (_locomotionConfig.edgeSlidePushSpeed * dt);
                }
            }

            return Vector3.zero;
        }

        private Vector3 ApplyAcuteWallCreaseProjection(Vector3 displacement)
        {
            _context.IsInAcuteCrease = false;

            int currFrame = Time.frameCount;
            int writeIdx = 0;
            for (int i = 0; i < _wallContactCount; i++)
            {
                if (currFrame - _wallContacts[i].LastHitFrame <= 2)
                {
                    _wallContacts[writeIdx++] = _wallContacts[i];
                }
            }
            _wallContactCount = writeIdx;

            if (_wallContactCount < 2) return displacement;

            Vector3 planarDisp = new Vector3(displacement.x, 0f, displacement.z);
            if (planarDisp.sqrMagnitude < 1e-8f) return displacement;

            for (int i = 0; i < _wallContactCount - 1; i++)
            {
                Vector3 n1 = _wallContacts[i].Normal;
                for (int j = i + 1; j < _wallContactCount; j++)
                {
                    Vector3 n2 = _wallContacts[j].Normal;

                    if (Vector3.Dot(n1, n2) <= _locomotionConfig.acuteCreaseDotThreshold &&
                        Vector3.Dot(planarDisp, n1) < -1e-5f &&
                        Vector3.Dot(planarDisp, n2) < -1e-5f)
                    {
                        Vector3 crease = Vector3.Cross(n1, n2);
                        if (crease.sqrMagnitude > 1e-6f)
                        {
                            crease.Normalize();
                            Vector3 projected = Vector3.Project(displacement, crease);
                            _context.Velocity.x = 0f;
                            _context.Velocity.z = 0f;
                            _context.PlanarSpeed = 0f;
                            _context.IsInAcuteCrease = true;
                            return projected;
                        }
                    }
                }
            }

            return displacement;
        }

        private void FinalizePostMoveGrounding(float dt, bool groundedBeforeMove)
        {
            bool belowFlag = (_context.LastCollisionFlags & CollisionFlags.Below) != 0;
            bool landedOnWalkable = belowFlag && (_hadWalkableCollisionHit || _context.HasWalkableGround);
            bool groundedNow = (groundedBeforeMove || landedOnWalkable) && _context.VerticalVelocity <= 0.1f;

            if (!_context.HasWalkableGround && !_hadWalkableCollisionHit)
            {
                groundedNow = false;
            }

            _context.IsGrounded = groundedNow;

            if (groundedNow)
            {
                if (_hadWalkableCollisionHit && !_context.HasWalkableGround)
                {
                    _context.GroundNormal = _collisionWalkableNormal;
                    _context.SlopeAngle = Vector3.Angle(Vector3.up, _collisionWalkableNormal);
                }

                _context.TimeSinceLastGrounded = 0f;
                _context.PeakDownwardSpeed = 0f;
                if (_jumpConfig != null)
                {
                    _context.CoyoteTimer = _jumpConfig.coyoteDuration;
                }
            }
            else
            {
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
                _context.ActiveStateLabel = _context.IsEdgeFloating ? "Airborne.EdgeSlide" : "Airborne.Fall";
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
                _hadWalkableCollisionHit = true;
                _collisionWalkableNormal = hit.normal;
                return;
            }

            Vector3 wallNormal = hit.normal;
            int currFrame = Time.frameCount;

            for (int i = 0; i < _wallContactCount; i++)
            {
                if (Vector3.Dot(_wallContacts[i].Normal, wallNormal) > 0.98f)
                {
                    _wallContacts[i].Normal = wallNormal;
                    _wallContacts[i].LastHitFrame = currFrame;
                    return;
                }
            }

            if (_wallContactCount < MaxTrackedWalls)
            {
                _wallContacts[_wallContactCount++] = new WallContactEntry
                {
                    Normal = wallNormal,
                    LastHitFrame = currFrame
                };
            }
            else
            {
                int oldestIdx = 0;
                int oldestFrame = _wallContacts[0].LastHitFrame;
                for (int i = 1; i < MaxTrackedWalls; i++)
                {
                    if (_wallContacts[i].LastHitFrame < oldestFrame)
                    {
                        oldestFrame = _wallContacts[i].LastHitFrame;
                        oldestIdx = i;
                    }
                }
                _wallContacts[oldestIdx] = new WallContactEntry
                {
                    Normal = wallNormal,
                    LastHitFrame = currFrame
                };
            }
        }
    }
}
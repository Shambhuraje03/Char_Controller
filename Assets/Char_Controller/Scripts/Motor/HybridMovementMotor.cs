using System;
using ParkourController.Configs;
using ParkourController.Core;
using ParkourController.DebugTools;
using ParkourController.IK;
using UnityEngine;

namespace ParkourController.Motor
{
    public sealed class HybridMovementMotor : MonoBehaviour
    {
        [Header("Greybox Posture Visuals (Stage 2)")]
        [SerializeField] private Transform visualsRoot;
        [SerializeField] private Transform cameraTarget;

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
        private ParkourConfig _parkourConfig;
        private FluidFlightConfig _fluidFlightConfig;
        private ICharacterIK _ikSystem;
        private Action<float> _emitCameraTrauma;
        private Action _onPinchCrushed;
        private Transform _cameraTransform;

        private bool _hadWalkableCollisionHit;
        private Vector3 _collisionWalkableNormal = Vector3.up;
        private Collider _collisionWalkableCollider;

        private Vector3 _lastSteepCollisionNormal;
        private int _lastSteepCollisionFrame = -10;

        public bool IsInitialized { get; private set; }

        public void Initialize(
            CharacterContext context,
            CharacterController cc,
            LocomotionConfig locomotionConfig,
            JumpConfig jumpConfig,
            ParkourConfig parkourConfig,
            FluidFlightConfig fluidFlightConfig,
            ICharacterIK ikSystem,
            Action<float> emitCameraTrauma = null,
            Action onPinchCrushed = null)
        {
            _context = context;
            _cc = cc;
            _locomotionConfig = locomotionConfig;
            _jumpConfig = jumpConfig;
            _parkourConfig = parkourConfig;
            _fluidFlightConfig = fluidFlightConfig;
            _ikSystem = ikSystem;
            _emitCameraTrauma = emitCameraTrauma;
            _onPinchCrushed = onPinchCrushed;

            if (_cc != null && _locomotionConfig != null)
            {
                _cc.slopeLimit = _locomotionConfig.controllerSlopeLimit;
            }

            if (UnityEngine.Camera.main != null)
            {
                _cameraTransform = UnityEngine.Camera.main.transform;
            }

            IsInitialized = true;
        }

        public void ResetPostureVisualsImmediate()
        {
            if (_locomotionConfig == null) return;

            if (visualsRoot != null)
            {
                float h = _locomotionConfig.standingHeight;
                Vector3 scale = visualsRoot.localScale;
                scale.y = h * 0.5f;
                visualsRoot.localScale = scale;

                Vector3 pos = visualsRoot.localPosition;
                pos.y = h * 0.5f;
                visualsRoot.localPosition = pos;
            }

            if (cameraTarget != null)
            {
                Vector3 camPos = cameraTarget.localPosition;
                camPos.y = _locomotionConfig.standingCameraY;
                cameraTarget.localPosition = camPos;
            }
        }

        public void LatchMovingPlatformImmediate(Collider groundCol)
        {
            if (groundCol == null || _context == null || _parkourConfig == null) return;

            bool isMovingPlatformLayer =
                (_parkourConfig.movingPlatformMask.value & (1 << groundCol.gameObject.layer)) != 0;

            if (!isMovingPlatformLayer) return;

            Rigidbody rb = groundCol.attachedRigidbody;
            bool massGuardPass = rb == null || rb.isKinematic || rb.mass >= _locomotionConfig.characterMass;
            if (!massGuardPass) return;

            Transform platformTransform = groundCol.transform;
            _context.ConnectedPlatform = platformTransform;
            _context.ConnectedBody = rb;
            _context.ConnectionWorldPos = transform.position;
            _context.ConnectionLocalPos = platformTransform.InverseTransformPoint(transform.position);
            _context.PrevPlatformRot = platformTransform.rotation;
            _context.IsGrounded = true;
        }

        private void Update()
        {
            if (!IsInitialized || _context == null || _cc == null) return;
            if (_context.IsPaused || _context.UseRootMotion) return;

            float dt = _context.DeltaTime;
            if (dt <= 1e-5f) return;

            if (_context.PinchRecoveryFlashTimer > 0f)
            {
                _context.PinchRecoveryFlashTimer = Mathf.Max(0f, _context.PinchRecoveryFlashTimer - dt);
            }

            bool wasGroundedBeforeTick = _context.IsGrounded;
            bool wasSteepSlidingBeforeTick = _context.IsSteepSlopeSliding;
            bool hadPlatformBeforeTick = _context.ConnectedPlatform != null;
            Vector3 preDetachPlatformVel = _context.PlatformLinearVelocity;

            // 0. Priority 0 Safety: Proactive Moving-Platform Pinch Check
            if (CheckProactivePinchSafety())
            {
                return;
            }

            // 1. Apply Pure-Yaw propagation from rotating moving platform (strictly world-Y, zero pitch/roll tilt)
            if (_context.ConnectedPlatform != null && Mathf.Abs(_context.PlatformYawDeltaDeg) > 1e-5f)
            {
                Quaternion pureYaw = Quaternion.AngleAxis(_context.PlatformYawDeltaDeg, Vector3.up);
                transform.rotation = pureYaw * transform.rotation;
            }

            // 2. Evaluate Dual-Probe Grounding + SnapToGround()
            bool groundedForTick = EvaluateGroundingAndSnap(dt, out float snapDownDeltaY);

            // 3. Walk-off moving platform momentum inheritance
            if (hadPlatformBeforeTick && !groundedForTick)
            {
                InheritPlatformMomentum(preDetachPlatformVel, includeUpwardBoost: false);
                ClearPlatformConnection();
            }

            // 4. Evaluate Steep-Slope Slide contact (0.01 < normal.y < minGroundDot)
            bool steepSlideForTick = EvaluateSteepSlopeContact(groundedForTick, out Vector3 activeSteepNormal);

            // 5. Classify landing impact on Airborne -> Walkable Grounded touchdown
            bool handledLandingThisTick = false;
            if (!wasGroundedBeforeTick && !wasSteepSlidingBeforeTick && groundedForTick)
            {
                HandleLandingImpact();
                handledLandingThisTick = true;
            }

            // 6. Tick active landing recovery timer & 75% HardLand CanExit lock
            TickLandingRecovery(dt, groundedForTick);

            // 7. Evaluate Crouch & Slide state transitions (with HasStandingHeadroom lock)
            EvaluateCrouchAndSlide(dt, groundedForTick, steepSlideForTick);

            // 8. Consume Primary Jump, Steep Kick-Off Jump, or Double Jump
            bool launchedJumpThisTick = EvaluateJumpAndDoubleJump(
                dt,
                ref groundedForTick,
                ref steepSlideForTick,
                activeSteepNormal,
                ref snapDownDeltaY,
                hadPlatformBeforeTick,
                preDetachPlatformVel);

            // 9. Resize capsule (1.80 m <-> 0.90 m), clamp stepOffset by posture (>= 0.001f), and update visuals
            ApplyPostureCapsuleAndStepOffset(dt, groundedForTick, steepSlideForTick);

            // 10. Velocity & Yaw Integration (SteepSlopeSlide vs. Ground Slide vs. Standard Ground/Airborne)
            Vector3 moveDisp;
            if (steepSlideForTick)
            {
                moveDisp = UpdateSteepSlopeSlide(dt, activeSteepNormal, wasSteepSlidingBeforeTick);
            }
            else if (groundedForTick && _context.IsSliding)
            {
                _context.IsSteepSlopeSliding = false;
                _context.SteepSlideSpeed = 0f;

                moveDisp = UpdateGroundSlide(dt, snapDownDeltaY);
                moveDisp = BlockUphillEntryOntoSteepSlope(moveDisp);
            }
            else
            {
                _context.IsSteepSlopeSliding = false;
                _context.SteepSlideSpeed = 0f;
                _context.IsSlidingDownhill = false;

                UpdatePlanarVelocity(dt, groundedForTick);
                UpdateYawRotation(dt, groundedForTick);
                moveDisp = BuildPrimaryDisplacement(dt, groundedForTick, snapDownDeltaY);

                if (groundedForTick)
                {
                    moveDisp = BlockUphillEntryOntoSteepSlope(moveDisp);
                }
            }

            // 11. ExternalVelocity exponential decay (frame-rate independent)
            Vector3 externalDisp = _context.ExternalVelocity * dt;
            float decayK = (groundedForTick || steepSlideForTick)
                ? _locomotionConfig.externalGroundDecay
                : _locomotionConfig.externalAirDecay;

            _context.ExternalVelocity *= Mathf.Exp(-decayK * dt);
            if (_context.ExternalVelocity.sqrMagnitude < 0.0004f)
            {
                _context.ExternalVelocity = Vector3.zero;
            }

            // 12. Platform edge-floating slide-off when half-off a flat ledge lip
            Vector3 edgeSlideDisp = ComputeEdgeFloatingSlideOff(dt, groundedForTick, steepSlideForTick);

            // 13. 3D Overhead Corner Correction nudge folded into the single frame Move()
            Vector3 overheadNudgeDisp = (!groundedForTick && !steepSlideForTick &&
                                         _context.VerticalVelocity > 0f && _context.OverheadCornerNudgeActive)
                ? _context.OverheadNudgeDisplacement
                : Vector3.zero;

            // 14. Combine total displacement and apply Acute Concave Wall-Crease projection
            Vector3 platformDisp = _context.PlatformDisplacementDelta;
            Vector3 totalDisplacement =
                moveDisp +
                edgeSlideDisp +
                overheadNudgeDisp +
                platformDisp +
                externalDisp;

            totalDisplacement = ApplyAcuteWallCreaseProjection(totalDisplacement);

            // 15. Execute Single-Move()-Per-Tick Invariant
            _hadWalkableCollisionHit = false;
            _collisionWalkableNormal = Vector3.up;
            _collisionWalkableCollider = null;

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

            // 16. Reactive Pinch Check: simultaneous Above + Below crush on moving platform
            if (CheckReactivePinchSafety())
            {
                return;
            }

            // 17. Solid ceiling head-bonk clamp (retain velocity during active corner-only nudge)
            if ((_context.LastCollisionFlags & CollisionFlags.Above) != 0 && _context.VerticalVelocity > 0f)
            {
                if (!_context.OverheadCornerNudgeActive || _context.OverheadInnerHit)
                {
                    _context.VerticalVelocity = 0f;
                    _context.Velocity.y = 0f;
                    _context.IsJumpApexEligible = false;
                }
            }

            // 18. Platform-relative post-collision velocity readback
            Vector3 actualWorldDisp = transform.position - prevPos - platformDisp;
            Vector3 actualVel = actualWorldDisp / dt;
            _context.ActualVelocity = actualVel;
            _context.ActualPlanarSpeed = new Vector2(actualVel.x, actualVel.z).magnitude;

            _context.IsRunningIntoWall =
                !steepSlideForTick &&
                (_context.RawMoveInput.sqrMagnitude > 0.25f) &&
                (_context.ActualPlanarSpeed < _locomotionConfig.pivotMinSpeed * _locomotionConfig.wallPushSpeedRatio) &&
                ((_context.LastCollisionFlags & CollisionFlags.Sides) != 0);

            if (_context.IsSliding && _context.SlideTimer > 0.08f &&
                _context.ActualPlanarSpeed < _locomotionConfig.slideExitSpeed * 0.7f &&
                ((_context.LastCollisionFlags & CollisionFlags.Sides) != 0))
            {
                ExitGroundSlide();
            }

            // 19. Finalize post-move grounding & latch next tick's Moving Platform local-space anchor
            FinalizePostMoveGrounding(
                dt,
                groundedForTick,
                steepSlideForTick,
                launchedJumpThisTick,
                wasGroundedBeforeTick,
                wasSteepSlidingBeforeTick,
                handledLandingThisTick);

            UpdateMovingPlatformConnection(launchedJumpThisTick);

            // 20. Update telemetry state label
            UpdateStateLabel();
        }

        private bool CheckProactivePinchSafety()
        {
            if (_context.ConnectedPlatform == null) return false;

            // Step 1: Standing headroom blocked on ascending/moving platform -> auto-crouch to 0.90 m
            if (!_context.HasStandingHeadroom && _context.HasCrouchHeadroom)
            {
                _context.IsCrouching = true;
                _context.CrouchToggleActive = true;
                _context.IsCrouchActive = true;
                _context.SprintToggleActive = false;
                _context.IsSprintActive = false;
                return false;
            }

            // Step 2: Even crouched clearance (0.90 m) fails -> Priority 0 PinchRecovery
            if (!_context.HasCrouchHeadroom)
            {
                _context.IsCrushed = true;
                _context.PinchRecoveryCount++;
                _context.PinchRecoveryFlashTimer = 0.75f;
                _context.ActiveStateLabel = "Safety.PinchRecovery";
                _onPinchCrushed?.Invoke();
                return true;
            }

            return false;
        }

        private bool CheckReactivePinchSafety()
        {
            bool aboveAndBelow = (_context.LastCollisionFlags & (CollisionFlags.Above | CollisionFlags.Below))
                                 == (CollisionFlags.Above | CollisionFlags.Below);

            if (!aboveAndBelow) return false;
            if (_context.ConnectedPlatform == null && _context.PlatformDisplacementDelta.sqrMagnitude < 1e-8f) return false;

            if (_context.HasCrouchHeadroom && !_context.IsCrouching)
            {
                _context.IsCrouching = true;
                _context.CrouchToggleActive = true;
                _context.IsCrouchActive = true;
                return false;
            }

            if (!_context.HasCrouchHeadroom)
            {
                _context.IsCrushed = true;
                _context.PinchRecoveryCount++;
                _context.PinchRecoveryFlashTimer = 0.75f;
                _context.ActiveStateLabel = "Safety.PinchRecovery";
                _onPinchCrushed?.Invoke();
                return true;
            }

            return false;
        }

        private void InheritPlatformMomentum(Vector3 platformVel, bool includeUpwardBoost)
        {
            Vector3 horizVel = new Vector3(platformVel.x, 0f, platformVel.z);
            float horizMag = horizVel.magnitude;
            if (horizMag > 0.05f)
            {
                float clampedMag = Mathf.Min(horizMag, _locomotionConfig.maxInheritedHorizontalSpeed);
                _context.ExternalVelocity += (horizVel / horizMag) * clampedMag;
            }

            if (includeUpwardBoost && platformVel.y > 0.05f)
            {
                float upBoost = Mathf.Min(platformVel.y, _locomotionConfig.maxInheritedVerticalSpeed);
                _context.VerticalVelocity += upBoost;
                _context.Velocity.y = _context.VerticalVelocity;
            }
        }

        private void ClearPlatformConnection()
        {
            _context.ConnectedPlatform = null;
            _context.ConnectedBody = null;
            _context.PlatformDisplacementDelta = Vector3.zero;
            _context.PlatformLinearVelocity = Vector3.zero;
            _context.PlatformYawDeltaDeg = 0f;
        }

        private void UpdateMovingPlatformConnection(bool launchedJumpThisTick)
        {
            if (!_context.IsGrounded || launchedJumpThisTick)
            {
                ClearPlatformConnection();
                return;
            }

            Collider groundCol = _context.GroundCollider != null ? _context.GroundCollider : _collisionWalkableCollider;
            if (groundCol == null)
            {
                ClearPlatformConnection();
                return;
            }

            bool isMovingPlatformLayer = _parkourConfig != null &&
                ((_parkourConfig.movingPlatformMask.value & (1 << groundCol.gameObject.layer)) != 0);

            if (!isMovingPlatformLayer)
            {
                ClearPlatformConnection();
                return;
            }

            Rigidbody rb = groundCol.attachedRigidbody;
            bool massGuardPass = rb == null || rb.isKinematic || rb.mass >= _locomotionConfig.characterMass;
            if (!massGuardPass)
            {
                ClearPlatformConnection();
                return;
            }

            Transform platformTransform = groundCol.transform;
            _context.ConnectedPlatform = platformTransform;
            _context.ConnectedBody = rb;
            _context.ConnectionWorldPos = transform.position;
            _context.ConnectionLocalPos = platformTransform.InverseTransformPoint(transform.position);
            _context.PrevPlatformRot = platformTransform.rotation;
        }

        private void EvaluateCrouchAndSlide(float dt, bool groundedForTick, bool steepSlideForTick)
        {
            if (_context.SlideCooldown > 0f)
            {
                _context.SlideCooldown = Mathf.Max(0f, _context.SlideCooldown - dt);
            }

            if (steepSlideForTick || !groundedForTick)
            {
                if (_context.IsSliding)
                {
                    _context.IsSliding = false;
                    _context.IsSlidingDownhill = false;
                    _context.SlideCooldown = _locomotionConfig.slideCooldown;
                }

                if (!groundedForTick && _context.IsCrouching && _context.HasStandingHeadroom && !_context.CrouchHeld)
                {
                    _context.IsCrouching = false;
                    _context.CrouchToggleActive = false;
                }

                return;
            }

            if (_context.IsLandingRecoveryLocked)
            {
                if (_context.IsSliding)
                {
                    ExitGroundSlide();
                }

                if (!_context.HasStandingHeadroom)
                {
                    _context.IsCrouching = true;
                }
                return;
            }

            bool crouchTriggered = _context.RollBufferTimer > 0f || (_context.IsCrouchActive && !_context.IsCrouching);
            bool fastEnoughToSlide = Mathf.Max(_context.ActualPlanarSpeed, _context.PlanarSpeed) >= _locomotionConfig.slideMinEntrySpeed;

            if (!_context.IsSliding && !_context.IsCrouching && _context.SlideCooldown <= 0f && crouchTriggered && fastEnoughToSlide)
            {
                EnterGroundSlide();
                return;
            }

            if (_context.IsSliding)
            {
                _context.SlideTimer += dt;

                bool manualCancel = _context.SlideTimer >= _locomotionConfig.slideMinDuration && _context.RollBufferTimer > 0f;
                bool tooSlow = _context.SlideSpeed <= _locomotionConfig.slideExitSpeed;
                bool flatTimeout = !_context.IsSlidingDownhill && _context.SlideTimer >= _locomotionConfig.slideMaxFlatDuration;

                if (manualCancel || tooSlow || flatTimeout)
                {
                    _context.RollBufferTimer = 0f;
                    ExitGroundSlide();
                }
                return;
            }

            if (_context.IsCrouchActive)
            {
                _context.IsCrouching = true;
                _context.SprintToggleActive = false;
                _context.IsSprintActive = false;
            }
            else if (_context.IsCrouching)
            {
                _context.IsCrouching = !_context.HasStandingHeadroom;
            }
        }

        private void EnterGroundSlide()
        {
            _context.IsSliding = true;
            _context.IsCrouching = false;
            _context.SlideTimer = 0f;
            _context.RollBufferTimer = 0f;

            _context.CrouchToggleActive = false;
            _context.IsCrouchActive = _context.CrouchHeld;

            Vector3 planarVel = new Vector3(_context.Velocity.x, 0f, _context.Velocity.z);
            Vector3 slideDir = planarVel.sqrMagnitude > 0.04f
                ? planarVel.normalized
                : new Vector3(transform.forward.x, 0f, transform.forward.z).normalized;

            _context.SlideDirection = slideDir;

            float entrySpeed = Mathf.Max(planarVel.magnitude + _locomotionConfig.slideEntryBoost, _locomotionConfig.slideInitialMinSpeed);
            _context.SlideSpeed = Mathf.Min(entrySpeed, _locomotionConfig.slideMaxSpeed);

            _context.Velocity.x = slideDir.x * _context.SlideSpeed;
            _context.Velocity.z = slideDir.z * _context.SlideSpeed;
            _context.PlanarSpeed = _context.SlideSpeed;
        }

        private void ExitGroundSlide()
        {
            _context.IsSliding = false;
            _context.IsSlidingDownhill = false;
            _context.SlideCooldown = _locomotionConfig.slideCooldown;

            if (!_context.HasStandingHeadroom || _context.IsCrouchActive)
            {
                _context.IsCrouching = true;
                _context.CrouchToggleActive = true;
                _context.SprintToggleActive = false;
                _context.IsSprintActive = false;
            }
            else
            {
                _context.IsCrouching = false;
            }
        }

        private Vector3 UpdateGroundSlide(float dt, float snapDownDeltaY)
        {
            _context.JumpPhaseLabel = "None";

            Vector3 groundNormal = _context.GroundNormal.sqrMagnitude > 0.001f
                ? _context.GroundNormal.normalized
                : Vector3.up;

            Vector3 slideDir = _context.SlideDirection.sqrMagnitude > 0.01f
                ? _context.SlideDirection.normalized
                : new Vector3(transform.forward.x, 0f, transform.forward.z).normalized;

            Vector3 desiredHoriz = new Vector3(_context.WorldMoveDir.x, 0f, _context.WorldMoveDir.z);
            if (desiredHoriz.sqrMagnitude > 0.04f)
            {
                float maxRadians = _locomotionConfig.slideSteerRate * Mathf.Deg2Rad * dt;
                slideDir = Vector3.RotateTowards(slideDir, desiredHoriz.normalized, maxRadians, 0f).normalized;
                _context.SlideDirection = slideDir;
            }

            float baseG = _jumpConfig != null
                ? Mathf.Abs(_jumpConfig.BaseGravity)
                : Mathf.Abs(_locomotionConfig.baselineGravity);

            Vector3 downSlope = Vector3.ProjectOnPlane(Vector3.down, groundNormal);
            float cosTheta = Mathf.Clamp01(groundNormal.y);
            float sinTheta = Mathf.Sqrt(Mathf.Max(0f, 1f - cosTheta * cosTheta));
            float downAlign = downSlope.sqrMagnitude > 1e-4f
                ? Vector3.Dot(slideDir, downSlope.normalized)
                : 0f;

            bool slidingDownhill = _context.SlopeAngle > 3.0f && downAlign > 0.15f;
            _context.IsSlidingDownhill = slidingDownhill;

            float speedDelta;
            if (slidingDownhill)
            {
                float downhillGravityAccel = baseG * sinTheta * downAlign;
                speedDelta = (downhillGravityAccel - _locomotionConfig.slideDownhillDrag) * dt;
            }
            else
            {
                float uphillPenalty = downAlign < -0.1f ? (baseG * sinTheta * (-downAlign)) : 0f;
                speedDelta = -(_locomotionConfig.slideFlatDeceleration + uphillPenalty) * dt;
            }

            _context.SlideSpeed = Mathf.Clamp(_context.SlideSpeed + speedDelta, 0f, _locomotionConfig.slideMaxSpeed);

            Vector3 planarVel = slideDir * _context.SlideSpeed;
            _context.Velocity.x = planarVel.x;
            _context.Velocity.z = planarVel.z;
            _context.PlanarSpeed = _context.SlideSpeed;

            Vector3 slopeVel = Vector3.ProjectOnPlane(planarVel, groundNormal);
            if (slopeVel.sqrMagnitude > 1e-6f)
            {
                slopeVel = slopeVel.normalized * _context.SlideSpeed;
            }

            Quaternion targetRot = Quaternion.LookRotation(slideDir, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, 480f * dt);

            bool onAscendingPlatform = _context.ConnectedPlatform != null && _context.PlatformDisplacementDelta.y > 0.0001f;
            float stickY = _context.SnappedToGroundThisTick
                ? snapDownDeltaY
                : (onAscendingPlatform ? 0f : _locomotionConfig.groundedStickVelocity * dt);

            _context.VerticalVelocity = 0f;
            _context.Velocity.y = slopeVel.y;
            _context.VerticalDisplacementY = slopeVel.y * dt + stickY;

            return slopeVel * dt + new Vector3(0f, stickY, 0f);
        }

        private void ApplyPostureCapsuleAndStepOffset(float dt, bool groundedForTick, bool steepSlideForTick)
        {
            bool lowPosture = _context.IsCrouching || _context.IsSliding;
            float targetHeight = lowPosture ? _locomotionConfig.crouchHeight : _locomotionConfig.standingHeight;

            if (!Mathf.Approximately(_cc.height, targetHeight))
            {
                _cc.height = targetHeight;
                _cc.center = new Vector3(0f, targetHeight * 0.5f, 0f);
            }

            float minStep = Mathf.Max(0.001f, _locomotionConfig.minStepOffset);
            if (!groundedForTick || steepSlideForTick || _context.IsSliding)
            {
                _cc.stepOffset = Mathf.Max(minStep, _locomotionConfig.slideStepOffset);
            }
            else
            {
                float maxSafeStep = Mathf.Max(minStep, _cc.height - 2f * _cc.radius - _cc.skinWidth);
                _cc.stepOffset = Mathf.Clamp(_locomotionConfig.baseStepOffset, minStep, maxSafeStep);
            }

            float lerpFactor = 1f - Mathf.Exp(-_locomotionConfig.postureVisualLerpSpeed * dt);

            if (visualsRoot != null)
            {
                float targetScaleY = targetHeight * 0.5f;
                Vector3 scale = visualsRoot.localScale;
                scale.y = Mathf.Lerp(scale.y, targetScaleY, lerpFactor);
                visualsRoot.localScale = scale;

                Vector3 pos = visualsRoot.localPosition;
                pos.y = Mathf.Lerp(pos.y, targetHeight * 0.5f, lerpFactor);
                visualsRoot.localPosition = pos;
            }

            if (cameraTarget != null)
            {
                float targetCamY = lowPosture ? _locomotionConfig.crouchCameraY : _locomotionConfig.standingCameraY;
                Vector3 camPos = cameraTarget.localPosition;
                camPos.y = Mathf.Lerp(camPos.y, targetCamY, lerpFactor);
                cameraTarget.localPosition = camPos;
            }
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

            float descendingExtra = Mathf.Max(0f, -_context.PlatformDisplacementDelta.y) + 0.08f;
            float maxSnapDist = _locomotionConfig.snapToGroundMaxDist + descendingExtra;
            float maxSnapSpeed = _context.IsSliding
                ? Mathf.Max(_locomotionConfig.snapToGroundMaxSpeed, _locomotionConfig.slideMaxSpeed + 2f)
                : _locomotionConfig.snapToGroundMaxSpeed;

            bool canSnap =
                _context.TimeSinceLastGrounded <= _locomotionConfig.snapToGroundGraceTime &&
                _context.PlanarSpeed <= maxSnapSpeed &&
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

        private bool EvaluateSteepSlopeContact(bool groundedForTick, out Vector3 steepNormal)
        {
            steepNormal = Vector3.zero;

            if (groundedForTick) return false;
            if (_context.Submergence >= 0.5f) return false;
            if (_context.TimeSinceLastJump <= _locomotionConfig.jumpSnapSuppressTime) return false;
            if (_context.VerticalVelocity > 0.1f) return false;

            float steepTol = _locomotionConfig.steepContactTolerance + _cc.skinWidth;
            bool hasRecentSteepCollision = (Time.frameCount - _lastSteepCollisionFrame) <= 1 &&
                                           _lastSteepCollisionNormal.y > 0.01f &&
                                           _lastSteepCollisionNormal.y < _locomotionConfig.MinGroundDot;

            bool scannerSteepNear = _context.HasSteepContact &&
                                    _context.SteepPerpGap <= steepTol &&
                                    (_context.CenterGroundHit || hasRecentSteepCollision);

            if (scannerSteepNear)
            {
                steepNormal = _context.SteepNormal;
                return true;
            }

            if (hasRecentSteepCollision && _context.HasSteepContact && _context.SteepPerpGap <= steepTol + 0.12f)
            {
                steepNormal = _lastSteepCollisionNormal;
                return true;
            }

            if (hasRecentSteepCollision && ((_context.LastCollisionFlags & CollisionFlags.Below) != 0 || _context.IsSteepSlopeSliding))
            {
                steepNormal = _lastSteepCollisionNormal;
                return true;
            }

            return false;
        }

        private Vector3 UpdateSteepSlopeSlide(float dt, Vector3 steepNormal, bool wasAlreadySliding)
        {
            _context.IsSteepSlopeSliding = true;
            _context.JumpPhaseLabel = "None";
            _context.PeakDownwardSpeed = 0f;
            _context.SteepNormal = steepNormal;
            _context.SlopeAngle = Vector3.Angle(Vector3.up, steepNormal);

            Vector3 downSlopeDir = Vector3.ProjectOnPlane(Vector3.down, steepNormal);
            if (downSlopeDir.sqrMagnitude < 1e-6f)
            {
                downSlopeDir = Vector3.down;
            }
            downSlopeDir.Normalize();

            Vector3 lateralAxis = Vector3.Cross(steepNormal, Vector3.up);
            if (lateralAxis.sqrMagnitude > 1e-6f)
            {
                lateralAxis.Normalize();
            }

            float baseG = _jumpConfig != null
                ? Mathf.Abs(_jumpConfig.BaseGravity)
                : Mathf.Abs(_locomotionConfig.baselineGravity);

            float cosTheta = Mathf.Clamp01(steepNormal.y);
            float sinTheta = Mathf.Sqrt(Mathf.Max(0f, 1f - cosTheta * cosTheta));
            float netDownAccel = baseG * Mathf.Max(0f, sinTheta - _locomotionConfig.steepSlideFriction * cosTheta);

            Vector3 currentVel = _context.Velocity;
            float currentDownSpeed = wasAlreadySliding
                ? _context.SteepSlideSpeed
                : Mathf.Max(0f, Vector3.Dot(currentVel, downSlopeDir));

            float nextDownSpeed = Mathf.Min(_locomotionConfig.steepSlideMaxSpeed, currentDownSpeed + netDownAccel * dt);
            _context.SteepSlideSpeed = nextDownSpeed;

            float currentLateralSpeed = Vector3.Dot(currentVel, lateralAxis);
            float targetLateralSpeed = 0f;
            if (lateralAxis.sqrMagnitude > 0.5f && _context.WorldMoveDir.sqrMagnitude > 1e-4f)
            {
                Vector3 desiredHoriz = new Vector3(_context.WorldMoveDir.x, 0f, _context.WorldMoveDir.z);
                float lateralInput = Mathf.Clamp(Vector3.Dot(desiredHoriz, lateralAxis), -1f, 1f);
                targetLateralSpeed = lateralInput * _locomotionConfig.steepSlideLateralSpeed;
            }

            float nextLateralSpeed = Mathf.MoveTowards(
                currentLateralSpeed,
                targetLateralSpeed,
                _locomotionConfig.steepSlideLateralAccel * dt);

            Vector3 slideVel = downSlopeDir * nextDownSpeed + lateralAxis * nextLateralSpeed;

            _context.Velocity = slideVel;
            _context.VerticalVelocity = slideVel.y;
            _context.PlanarSpeed = new Vector2(slideVel.x, slideVel.z).magnitude;
            _context.VerticalDisplacementY = slideVel.y * dt;

            Vector3 facingDir = new Vector3(slideVel.x, 0f, slideVel.z);
            if (facingDir.sqrMagnitude > 0.04f)
            {
                Quaternion targetRot = Quaternion.LookRotation(facingDir.normalized, Vector3.up);
                transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, 360f * dt);
            }

            if (ParkourDebugDraw.IsDrawingEnabled)
            {
                ParkourDebugDraw.Ray(transform.position + Vector3.up * 0.4f, downSlopeDir, 1.2f, DebugProbeColors.SlopeSteep);
            }

            return slideVel * dt + Vector3.down * (1.25f * dt);
        }

        private Vector3 BlockUphillEntryOntoSteepSlope(Vector3 moveDisp)
        {
            bool recentSteepHit = (Time.frameCount - _lastSteepCollisionFrame) <= 1 &&
                                  _lastSteepCollisionNormal.y > 0.01f &&
                                  _lastSteepCollisionNormal.y < _locomotionConfig.MinGroundDot;

            if (!recentSteepHit) return moveDisp;

            Vector3 steepHoriz = new Vector3(_lastSteepCollisionNormal.x, 0f, _lastSteepCollisionNormal.z);
            if (steepHoriz.sqrMagnitude < 1e-4f) return moveDisp;
            steepHoriz.Normalize();

            Vector3 planarDisp = new Vector3(moveDisp.x, 0f, moveDisp.z);
            float intoSlope = Vector3.Dot(planarDisp, steepHoriz);

            if (intoSlope < 0f)
            {
                planarDisp -= steepHoriz * intoSlope;
                moveDisp.x = planarDisp.x;
                moveDisp.z = planarDisp.z;

                Vector3 planarVel = new Vector3(_context.Velocity.x, 0f, _context.Velocity.z);
                float velIntoSlope = Vector3.Dot(planarVel, steepHoriz);
                if (velIntoSlope < 0f)
                {
                    planarVel -= steepHoriz * velIntoSlope;
                    _context.Velocity.x = planarVel.x;
                    _context.Velocity.z = planarVel.z;
                    _context.PlanarSpeed = planarVel.magnitude;
                }
            }

            return moveDisp;
        }

        private void HandleLandingImpact()
        {
            if (_jumpConfig == null) return;

            float impactSpeed = Mathf.Max(_context.PeakDownwardSpeed, -_context.VerticalVelocity);
            _context.PeakDownwardSpeed = 0f;

            if (impactSpeed < _jumpConfig.softLandMinSpeed)
            {
                return;
            }

            _context.LastLandingImpactSpeed = impactSpeed;

            if (impactSpeed < _jumpConfig.softLandMaxSpeed)
            {
                _context.ActiveLandingTier = LandingImpactTier.SoftLand;
                _context.LastLandingTier = LandingImpactTier.SoftLand;
                _context.LandingRecoveryDuration = _jumpConfig.softLandVisualDuration;
                _context.LandingRecoveryTimer = _jumpConfig.softLandVisualDuration;
                _context.IsLandingRecoveryLocked = false;
                _context.LastLandingTraumaSquared = 0f;
            }
            else if (impactSpeed < _jumpConfig.hardLandMinSpeed)
            {
                _context.ActiveLandingTier = LandingImpactTier.HeavyStumble;
                _context.LastLandingTier = LandingImpactTier.HeavyStumble;
                _context.LandingRecoveryDuration = _jumpConfig.heavyStumbleDuration;
                _context.LandingRecoveryTimer = _jumpConfig.heavyStumbleDuration;
                _context.IsLandingRecoveryLocked = false;

                _context.Velocity.x *= _jumpConfig.heavyStumbleSpeedRetention;
                _context.Velocity.z *= _jumpConfig.heavyStumbleSpeedRetention;
                _context.PlanarSpeed = new Vector2(_context.Velocity.x, _context.Velocity.z).magnitude;

                float t = Mathf.InverseLerp(_jumpConfig.softLandMaxSpeed, _jumpConfig.hardLandMinSpeed, impactSpeed);
                float trauma = Mathf.Lerp(0.265f, 0.50f, t);
                _context.LastLandingTraumaSquared = trauma * trauma;
                _emitCameraTrauma?.Invoke(trauma);
            }
            else
            {
                _context.ActiveLandingTier = LandingImpactTier.HardLand;
                _context.LastLandingTier = LandingImpactTier.HardLand;
                _context.LandingRecoveryDuration = _jumpConfig.hardLandDuration;
                _context.LandingRecoveryTimer = _jumpConfig.hardLandDuration;
                _context.IsLandingRecoveryLocked = true;

                _context.Velocity.x = 0f;
                _context.Velocity.z = 0f;
                _context.PlanarSpeed = 0f;
                _context.SprintToggleActive = false;
                _context.IsSprintActive = false;
                _context.JumpBufferTimer = 0f;

                float t = Mathf.InverseLerp(_jumpConfig.hardLandMinSpeed, _jumpConfig.traumaMaxSpeed, impactSpeed);
                float trauma = Mathf.Lerp(0.50f, 0.995f, t);
                _context.LastLandingTraumaSquared = trauma * trauma;
                _emitCameraTrauma?.Invoke(trauma);
            }
        }

        private void TickLandingRecovery(float dt, bool groundedForTick)
        {
            if (_context.LandingRecoveryTimer <= 0f)
            {
                _context.ActiveLandingTier = LandingImpactTier.None;
                _context.IsLandingRecoveryLocked = false;
                return;
            }

            if (!groundedForTick)
            {
                _context.LandingRecoveryTimer = 0f;
                _context.ActiveLandingTier = LandingImpactTier.None;
                _context.IsLandingRecoveryLocked = false;
                return;
            }

            _context.LandingRecoveryTimer = Mathf.Max(0f, _context.LandingRecoveryTimer - dt);

            float duration = Mathf.Max(0.01f, _context.LandingRecoveryDuration);
            float normalizedTime = 1f - (_context.LandingRecoveryTimer / duration);

            if (_context.ActiveLandingTier == LandingImpactTier.HardLand)
            {
                bool locked = _jumpConfig != null && normalizedTime < _jumpConfig.hardLandUnlockNormalizedTime;
                _context.IsLandingRecoveryLocked = locked;

                if (locked)
                {
                    _context.JumpBufferTimer = 0f;
                }
                else if (_context.RawMoveInput.sqrMagnitude > 0.04f || _context.JumpBufferTimer > 0f)
                {
                    _context.LandingRecoveryTimer = 0f;
                    _context.ActiveLandingTier = LandingImpactTier.None;
                    _context.IsLandingRecoveryLocked = false;
                    return;
                }
            }
            else
            {
                _context.IsLandingRecoveryLocked = false;
            }

            if (_context.LandingRecoveryTimer <= 0f)
            {
                _context.ActiveLandingTier = LandingImpactTier.None;
                _context.IsLandingRecoveryLocked = false;
            }
        }

        private bool EvaluateJumpAndDoubleJump(
            float dt,
            ref bool groundedForTick,
            ref bool steepSlideForTick,
            Vector3 activeSteepNormal,
            ref float snapDownDeltaY,
            bool hadPlatformBeforeTick,
            Vector3 preDetachPlatformVel)
        {
            if (_context.DoubleJumpYawBoostTimer > 0f)
            {
                _context.DoubleJumpYawBoostTimer = Mathf.Max(0f, _context.DoubleJumpYawBoostTimer - dt);
            }

            if (_jumpConfig == null || _context.JumpBufferTimer <= 0f || _context.IsLandingRecoveryLocked)
            {
                return false;
            }

            if ((_context.IsCrouching || _context.IsSliding) && !_context.HasStandingHeadroom)
            {
                _context.JumpBufferTimer = 0f;
                return false;
            }

            // 1. Primary Jump (Walkable Grounded or Coyote Window — inherits Moving Platform momentum)
            bool canPrimaryJump =
                (groundedForTick || _context.CoyoteTimer > 0f) &&
                !steepSlideForTick &&
                _context.TimeSinceLastJump > _locomotionConfig.jumpSnapSuppressTime;

            if (canPrimaryJump)
            {
                if (_context.IsSliding)
                {
                    _context.IsSliding = false;
                    _context.IsSlidingDownhill = false;
                    _context.SlideCooldown = _locomotionConfig.slideCooldown;
                }

                _context.IsCrouching = false;
                _context.CrouchToggleActive = false;
                _context.VerticalVelocity = _jumpConfig.PrimaryJumpVelocity;
                _context.Velocity.y = _context.VerticalVelocity;

                if (hadPlatformBeforeTick && _context.ConnectedPlatform != null)
                {
                    InheritPlatformMomentum(preDetachPlatformVel, includeUpwardBoost: true);
                    ClearPlatformConnection();
                }

                _context.JumpBufferTimer = 0f;
                _context.CoyoteTimer = 0f;
                _context.TimeSinceLastJump = 0f;
                _context.IsJumpApexEligible = true;
                _context.IsDoubleJumping = false;
                _context.AirJumpsRemaining = _jumpConfig.maxAirJumps;
                _context.JumpTakeoffY = transform.position.y;
                _context.PeakJumpHeight = 0f;
                _context.PeakDownwardSpeed = 0f;
                _context.ActiveLandingTier = LandingImpactTier.None;
                _context.LandingRecoveryTimer = 0f;
                _context.IsLandingRecoveryLocked = false;
                _context.SnappedToGroundThisTick = false;

                groundedForTick = false;
                snapDownDeltaY = 0f;
                return true;
            }

            // 2. Normal-Biased Steep-Slope Kick-Off Jump
            bool canSteepKickOff =
                steepSlideForTick &&
                _context.TimeSinceLastJump > _locomotionConfig.jumpSnapSuppressTime;

            if (canSteepKickOff)
            {
                Vector3 kickNormal = activeSteepNormal.sqrMagnitude > 0.01f ? activeSteepNormal.normalized : Vector3.up;
                Vector3 kickDir = (
                    _locomotionConfig.steepKickOffNormalWeight * kickNormal +
                    _locomotionConfig.steepKickOffUpWeight * Vector3.up).normalized;

                float kickSpeed = _jumpConfig.PrimaryJumpVelocity * _locomotionConfig.steepKickOffSpeedRatio;
                Vector3 launchVel = kickDir * kickSpeed;

                _context.Velocity = launchVel;
                _context.VerticalVelocity = launchVel.y;
                _context.PlanarSpeed = new Vector2(launchVel.x, launchVel.z).magnitude;

                Vector3 uphill = new Vector3(-kickNormal.x, 0f, -kickNormal.z);
                _context.LockedUphillDir = uphill.sqrMagnitude > 1e-4f ? uphill.normalized : Vector3.zero;
                _context.AirControlLockTimer = _locomotionConfig.steepKickOffAirLockDuration;

                _context.JumpBufferTimer = 0f;
                _context.CoyoteTimer = 0f;
                _context.TimeSinceLastJump = 0f;
                _context.IsJumpApexEligible = true;
                _context.IsDoubleJumping = false;
                _context.IsSteepSlopeSliding = false;
                _context.SteepSlideSpeed = 0f;
                _context.JumpTakeoffY = transform.position.y;
                _context.PeakJumpHeight = 0f;
                _context.PeakDownwardSpeed = 0f;

                steepSlideForTick = false;
                return true;
            }

            // 3. Double Jump
            bool canDoubleJump =
                !groundedForTick &&
                !steepSlideForTick &&
                _context.CoyoteTimer <= 0f &&
                _context.AirControlLockTimer <= 0f &&
                _context.AirJumpsRemaining > 0 &&
                _context.TimeSinceLastJump > _jumpConfig.doubleJumpLockoutAfterJump;

            if (canDoubleJump)
            {
                _context.AirJumpsRemaining--;
                _context.VerticalVelocity = _jumpConfig.DoubleJumpVelocity;
                _context.Velocity.y = _context.VerticalVelocity;
                _context.JumpBufferTimer = 0f;
                _context.TimeSinceLastJump = 0f;
                _context.IsJumpApexEligible = true;
                _context.IsDoubleJumping = true;
                _context.DoubleJumpYawBoostTimer = _jumpConfig.doubleJumpYawBoostDuration;
                _context.JumpTakeoffY = transform.position.y;
                _context.PeakJumpHeight = 0f;
                _context.PeakDownwardSpeed = 0f;
                return true;
            }

            return false;
        }

        private void UpdatePlanarVelocity(float dt, bool groundedForTick)
        {
            if (_context.IsLandingRecoveryLocked)
            {
                _context.Velocity.x = 0f;
                _context.Velocity.z = 0f;
                _context.PlanarSpeed = 0f;
                return;
            }

            Vector3 desiredDir = _context.WorldMoveDir;
            desiredDir.y = 0f;
            float inputMag = _context.RawMoveInput.magnitude;

            bool uphillAirLocked = !groundedForTick &&
                                   _context.AirControlLockTimer > 0f &&
                                   _context.LockedUphillDir.sqrMagnitude > 0.5f;

            if (uphillAirLocked)
            {
                Vector3 lockedUphill = _context.LockedUphillDir;
                if (desiredDir.sqrMagnitude > 1e-6f)
                {
                    float uphillDot = Vector3.Dot(desiredDir, lockedUphill);
                    if (uphillDot > 0f)
                    {
                        desiredDir -= lockedUphill * uphillDot;
                    }
                }

                Vector3 curPlanar = new Vector3(_context.Velocity.x, 0f, _context.Velocity.z);
                float curOutward = Vector3.Dot(curPlanar, -lockedUphill);
                Vector3 lateralAxis = Vector3.Cross(Vector3.up, lockedUphill).normalized;
                float curLat = Vector3.Dot(curPlanar, lateralAxis);

                float targetLat = desiredDir.sqrMagnitude > 1e-4f
                    ? Vector3.Dot(desiredDir.normalized * ResolveTargetSpeed(inputMag), lateralAxis)
                    : curLat;

                float nextLat = Mathf.MoveTowards(curLat, targetLat, _locomotionConfig.airAcceleration * dt);
                Vector3 lockedVel = (-lockedUphill) * Mathf.Max(0f, curOutward) + lateralAxis * nextLat;

                _context.Velocity.x = lockedVel.x;
                _context.Velocity.z = lockedVel.z;
                _context.PlanarSpeed = lockedVel.magnitude;
                return;
            }

            Vector3 targetPlanarVel = Vector3.zero;
            if (desiredDir.sqrMagnitude > 1e-6f && inputMag > 0.01f)
            {
                desiredDir.Normalize();
                float targetSpeed = ResolveTargetSpeed(inputMag);

                if (groundedForTick && _context.ActiveLandingTier == LandingImpactTier.HeavyStumble && _jumpConfig != null)
                {
                    targetSpeed *= _jumpConfig.heavyStumbleSpeedRetention;
                }

                targetPlanarVel = desiredDir * targetSpeed;
            }

            Vector3 currentPlanarVel = new Vector3(_context.Velocity.x, 0f, _context.Velocity.z);
            float airAccel = (_context.DoubleJumpYawBoostTimer > 0f && _jumpConfig != null)
                ? _jumpConfig.doubleJumpAirAccelBoost
                : _locomotionConfig.airAcceleration;

            float accel = targetPlanarVel.sqrMagnitude > 1e-4f
                ? (groundedForTick ? _locomotionConfig.groundAcceleration : airAccel)
                : (groundedForTick ? _locomotionConfig.groundDeceleration : airAccel * 0.5f);

            Vector3 nextPlanarVel = Vector3.MoveTowards(currentPlanarVel, targetPlanarVel, accel * dt);

            _context.Velocity.x = nextPlanarVel.x;
            _context.Velocity.z = nextPlanarVel.z;
            _context.PlanarSpeed = nextPlanarVel.magnitude;
        }

        private float ResolveTargetSpeed(float inputMag)
        {
            if (_context.IsCrouching)
            {
                return _locomotionConfig.crouchSpeed * Mathf.Clamp01(inputMag);
            }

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
            if (_context.IsLandingRecoveryLocked)
            {
                _context.CurrentYawTurnRate = 0f;
                return;
            }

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
            else if (!groundedForTick && _context.AirControlLockTimer > 0f)
            {
                targetForward = new Vector3(_context.Velocity.x, 0f, _context.Velocity.z);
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

            float maxYawRate;
            if (!groundedForTick && _context.DoubleJumpYawBoostTimer > 0f && _jumpConfig != null)
            {
                maxYawRate = _jumpConfig.doubleJumpYawBoostRate;
            }
            else
            {
                float speedForCurve = Mathf.Max(_context.ActualPlanarSpeed, _context.PlanarSpeed * 0.5f);
                maxYawRate = _locomotionConfig.EvaluateYawTurnRate(speedForCurve, groundedForTick);
            }

            _context.CurrentYawTurnRate = maxYawRate;

            Quaternion targetRot = Quaternion.LookRotation(targetForward, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(transform.rotation, targetRot, maxYawRate * dt);
        }

        private Vector3 BuildPrimaryDisplacement(float dt, bool groundedForTick, float snapDownDeltaY)
        {
            Vector3 planarVel = new Vector3(_context.Velocity.x, 0f, _context.Velocity.z);

            if (groundedForTick)
            {
                _context.JumpPhaseLabel = "None";

                Vector3 groundNormal = _context.GroundNormal.sqrMagnitude > 0.001f
                    ? _context.GroundNormal.normalized
                    : Vector3.up;

                bool onMovingPlatform = _context.ConnectedPlatform != null;
                bool onAscendingPlatform = onMovingPlatform && _context.PlatformDisplacementDelta.y > 0.0001f;

                bool isStaticOnSlope =
                    planarVel.sqrMagnitude < 0.01f &&
                    (_context.RawMoveInput.sqrMagnitude < 0.0025f || _context.IsLandingRecoveryLocked) &&
                    _context.ExternalVelocity.sqrMagnitude < 0.0025f &&
                    !_context.SnappedToGroundThisTick;

                if (isStaticOnSlope)
                {
                    _context.Velocity.x = 0f;
                    _context.Velocity.z = 0f;
                    _context.PlanarSpeed = 0f;
                    _context.VerticalVelocity = 0f;
                    _context.Velocity.y = 0f;

                    float surfaceCorrectionY = 0f;
                    if (onMovingPlatform && Mathf.Abs(_context.SignedGroundGap) > 0.002f)
                    {
                        surfaceCorrectionY = Mathf.Clamp(-_context.SignedGroundGap, -0.08f, 0.08f);
                    }

                    _context.VerticalDisplacementY = surfaceCorrectionY;
                    return new Vector3(0f, surfaceCorrectionY, 0f);
                }

                Vector3 slopeVel = Vector3.ProjectOnPlane(planarVel, groundNormal);
                if (slopeVel.sqrMagnitude > 1e-6f)
                {
                    slopeVel = slopeVel.normalized * planarVel.magnitude;
                }

                float stickY = _context.SnappedToGroundThisTick
                    ? snapDownDeltaY
                    : (onAscendingPlatform ? 0f : _locomotionConfig.groundedStickVelocity * dt);

                _context.VerticalVelocity = 0f;
                _context.Velocity.y = slopeVel.y;
                _context.VerticalDisplacementY = slopeVel.y * dt + stickY;

                return slopeVel * dt + new Vector3(0f, stickY, 0f);
            }
            else
            {
                float currentGravity = EvaluateFourPhaseGravity();
                float terminalVel = _jumpConfig != null ? _jumpConfig.terminalVelocity : _locomotionConfig.terminalVelocity;

                float prevVelY = _context.VerticalVelocity;
                _context.VerticalVelocity = Mathf.Max(terminalVel, prevVelY + currentGravity * dt);
                _context.VerticalDisplacementY = 0.5f * (prevVelY + _context.VerticalVelocity) * dt;
                _context.Velocity.y = _context.VerticalVelocity;

                return planarVel * dt + new Vector3(0f, _context.VerticalDisplacementY, 0f);
            }
        }

        private float EvaluateFourPhaseGravity()
        {
            if (_jumpConfig == null)
            {
                _context.JumpPhaseLabel = "Fall";
                return _locomotionConfig.baselineGravity;
            }

            float baseG = _jumpConfig.BaseGravity;
            float vy = _context.VerticalVelocity;
            float apexV = _jumpConfig.ApexVelocityThreshold;

            if (_context.IsJumpApexEligible && Mathf.Abs(vy) <= apexV)
            {
                _context.JumpPhaseLabel = "Apex";
                return baseG * _jumpConfig.apexHangGravityMultiplier;
            }

            if (vy > 0f)
            {
                if (!_context.JumpHeld)
                {
                    _context.JumpPhaseLabel = "ShortHop";
                    return baseG * _jumpConfig.shortHopGravityMultiplier;
                }

                _context.JumpPhaseLabel = "Ascent";
                return baseG * _jumpConfig.ascentGravityMultiplier;
            }

            _context.JumpPhaseLabel = "Fall";
            return baseG * _jumpConfig.fallGravityMultiplier;
        }

        private Vector3 ComputeEdgeFloatingSlideOff(float dt, bool groundedForTick, bool steepSlideForTick)
        {
            _context.IsEdgeFloating = false;
            if (groundedForTick || steepSlideForTick || _context.VerticalVelocity > 0f) return Vector3.zero;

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

        private void FinalizePostMoveGrounding(
            float dt,
            bool groundedBeforeMove,
            bool steepSlideBeforeMove,
            bool launchedJumpThisTick,
            bool wasGroundedBeforeTick,
            bool wasSteepSlidingBeforeTick,
            bool handledLandingThisTick)
        {
            bool belowFlag = (_context.LastCollisionFlags & CollisionFlags.Below) != 0;
            bool landedOnWalkable = belowFlag && (_hadWalkableCollisionHit || _context.HasWalkableGround);
            bool groundedNow = !launchedJumpThisTick &&
                               (groundedBeforeMove || landedOnWalkable) &&
                               _context.VerticalVelocity <= 0.1f;

            if (!_context.HasWalkableGround && !_hadWalkableCollisionHit)
            {
                groundedNow = false;
            }

            _context.IsGrounded = groundedNow;

            if (groundedNow)
            {
                _context.IsSteepSlopeSliding = false;
                _context.SteepSlideSpeed = 0f;
                _context.AirControlLockTimer = 0f;
                _context.LockedUphillDir = Vector3.zero;

                if (!wasGroundedBeforeTick && !wasSteepSlidingBeforeTick && !handledLandingThisTick)
                {
                    HandleLandingImpact();
                }

                if (_hadWalkableCollisionHit && !_context.HasWalkableGround)
                {
                    _context.GroundNormal = _collisionWalkableNormal;
                    _context.SlopeAngle = Vector3.Angle(Vector3.up, _collisionWalkableNormal);
                }

                _context.TimeSinceLastGrounded = 0f;
                _context.IsJumpApexEligible = false;
                _context.IsDoubleJumping = false;
                _context.DoubleJumpYawBoostTimer = 0f;
                if (_jumpConfig != null)
                {
                    _context.CoyoteTimer = _jumpConfig.coyoteDuration;
                    _context.AirJumpsRemaining = _jumpConfig.maxAirJumps;
                }
            }
            else if (steepSlideBeforeMove && !launchedJumpThisTick)
            {
                _context.IsSteepSlopeSliding = true;
                _context.TimeSinceLastGrounded += dt;
                _context.PeakDownwardSpeed = 0f;
            }
            else
            {
                _context.IsSteepSlopeSliding = false;
                _context.TimeSinceLastGrounded += dt;

                float relH = transform.position.y - _context.JumpTakeoffY;
                if (relH > _context.PeakJumpHeight)
                {
                    _context.PeakJumpHeight = relH;
                }

                if (_context.VerticalVelocity < 0f)
                {
                    _context.PeakDownwardSpeed = Mathf.Max(_context.PeakDownwardSpeed, -_context.VerticalVelocity);
                }
            }
        }

        private void UpdateStateLabel()
        {
            if (_context.PinchRecoveryFlashTimer > 0f)
            {
                _context.ActiveStateLabel = "Safety.PinchRecovery";
                return;
            }

            if (_context.IsSteepSlopeSliding)
            {
                _context.ActiveStateLabel = "Grounded.SteepSlopeSlide";
                return;
            }

            if (!_context.IsGrounded)
            {
                if (_context.VerticalVelocity > 0.05f)
                {
                    _context.ActiveStateLabel = _context.IsDoubleJumping ? "Airborne.DoubleJump" : "Airborne.Jump";
                }
                else
                {
                    _context.ActiveStateLabel = _context.IsEdgeFloating ? "Airborne.EdgeSlide" : "Airborne.Fall";
                }
                return;
            }

            if (_context.ActiveLandingTier == LandingImpactTier.HardLand)
            {
                _context.ActiveStateLabel = "Airborne.HardLand";
                return;
            }

            if (_context.ActiveLandingTier == LandingImpactTier.HeavyStumble)
            {
                _context.ActiveStateLabel = "Airborne.HeavyStumble";
                return;
            }

            if (_context.IsSliding)
            {
                _context.ActiveStateLabel = _context.IsSlidingDownhill ? "Grounded.Slide (Downhill)" : "Grounded.Slide";
                return;
            }

            if (_context.IsCrouching)
            {
                _context.ActiveStateLabel = "Grounded.Crouch";
                return;
            }

            if (_context.ActiveLandingTier == LandingImpactTier.SoftLand)
            {
                _context.ActiveStateLabel = "Airborne.SoftLand";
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
                _collisionWalkableCollider = hit.collider;
                return;
            }

            int currFrame = Time.frameCount;

            if (hit.normal.y > 0.01f && IsVerifiedSteepSlopeFace(hit, out Vector3 verifiedSteepNormal))
            {
                _lastSteepCollisionNormal = verifiedSteepNormal;
                _lastSteepCollisionFrame = currFrame;
            }

            Vector3 wallNormal = hit.normal;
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

        private bool IsVerifiedSteepSlopeFace(ControllerColliderHit hit, out Vector3 faceNormal)
        {
            faceNormal = Vector3.zero;
            if (hit.collider == null) return false;

            Vector3 inward = new Vector3(-hit.normal.x, 0f, -hit.normal.z);
            if (inward.sqrMagnitude < 1e-4f) return false;
            inward.Normalize();

            Vector3 rayOrigin = hit.point - inward * 0.08f + Vector3.up * 0.02f;
            Ray verifyRay = new Ray(rayOrigin, inward);

            if (hit.collider.Raycast(verifyRay, out RaycastHit faceHit, 0.22f) &&
                faceHit.normal.y > 0.01f &&
                faceHit.normal.y < _locomotionConfig.MinGroundDot)
            {
                faceNormal = faceHit.normal;
                return true;
            }

            return false;
        }
    }
}
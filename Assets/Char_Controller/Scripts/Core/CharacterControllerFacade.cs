using System;
using ParkourController.Animation;
using ParkourController.Configs;
using ParkourController.HFSM;
using ParkourController.IK;
using ParkourController.Input;
using ParkourController.Motor;
using ParkourController.Scanner;
using UnityEngine;

namespace ParkourController.Core
{
    public sealed class CharacterControllerFacade : MonoBehaviour
    {
        [Header("Read-Only Config Assets")]
        [SerializeField] private LocomotionConfig locomotionConfig;
        [SerializeField] private JumpConfig jumpConfig;
        [SerializeField] private ParkourConfig parkourConfig;
        [SerializeField] private FluidFlightConfig fluidFlightConfig;
        [SerializeField] private CameraConfig cameraConfig;

        [Header("Scene Subsystems")]
        [SerializeField] private CharacterController cc;
        [SerializeField] private Animator animator;
        [SerializeField] private InputReader inputReader;
        [SerializeField] private EnvironmentScanner scanner;
        [SerializeField] private HybridMovementMotor motor;
        [SerializeField] private MonoBehaviour ikProviderBehaviour;

        [Header("Safety Respawn Fallback")]
        [SerializeField] private Transform fallbackRespawnPoint;

        public CharacterContext Context { get; private set; }
        public CameraConfig CameraConfig => cameraConfig;
        public CharacterController Controller => cc;
        public Animator Animator => animator;

        public event Action<Vector3, bool> CameraWarpRequested;
        public event Action<float> CameraTraumaRequested;
        public event Action<Vector3> OnCharacterCrushed;

        private AnimatorBridge _animatorBridge;
        private CharacterHFSM _hfsm;
        private ICharacterIK _ikSystem;

        private void Awake()
        {
            ValidateReferences();

            Context = new CharacterContext();
            Context.AirJumpsRemaining = jumpConfig.maxAirJumps;

            _ikSystem = ikProviderBehaviour as ICharacterIK;
            _animatorBridge = new AnimatorBridge(animator, Context);

            inputReader.Initialize(Context, locomotionConfig, jumpConfig);
            inputReader.PauseStateChanged += HandlePauseStateChanged;

            scanner.Initialize(Context, cc, locomotionConfig, jumpConfig, parkourConfig, fluidFlightConfig);
            motor.Initialize(
                Context,
                cc,
                locomotionConfig,
                jumpConfig,
                parkourConfig,
                fluidFlightConfig,
                _ikSystem,
                EmitCameraTrauma,
                HandlePinchRecovery);

            _ikSystem?.Initialize(Context, animator, transform);

            _hfsm = new CharacterHFSM(
                Context,
                _animatorBridge,
                _ikSystem,
                locomotionConfig,
                jumpConfig,
                parkourConfig,
                fluidFlightConfig);
        }

        private void Update()
        {
            if (Context.IsPaused) return;

            float dt = Context.DeltaTime > 0f ? Context.DeltaTime : Mathf.Min(Time.deltaTime, 0.05f);
            Context.DeltaTime = dt;
            _hfsm.Tick(dt);
        }

        public void SetPaused(bool paused)
        {
            if (Context == null) return;
            Context.IsPaused = paused;
            MovingPlatformMover.IsSimulationPaused = paused;
            inputReader.SetPaused(paused);
        }

        public void EmitCameraTrauma(float trauma)
        {
            if (trauma <= 0.001f) return;
            CameraTraumaRequested?.Invoke(Mathf.Clamp01(trauma));
        }

        private void HandlePauseStateChanged(bool paused)
        {
            SetPaused(paused);
        }

        private void HandlePinchRecovery()
        {
            Vector3 crushPos = transform.position;
            OnCharacterCrushed?.Invoke(crushPos);

            if (animator != null && animator.isMatchingTarget)
            {
                animator.InterruptMatchTarget(false);
            }

            if (scanner != null &&
                scanner.TryFindSafePinchEjectPosition(
                    crushPos,
                    locomotionConfig.pinchSideEjectDistance,
                    out Vector3 safePos,
                    out Collider safeFloorCollider))
            {
                Teleport(safePos, transform.rotation, hardCameraCut: false);
                if (safeFloorCollider != null)
                {
                    motor.LatchMovingPlatformImmediate(safeFloorCollider);
                }

                Context.PinchRecoveryFlashTimer = 0.75f;
                EmitCameraTrauma(0.45f);
                return;
            }

            Vector3 respawnPos = fallbackRespawnPoint != null ? fallbackRespawnPoint.position : Vector3.zero;
            Quaternion respawnRot = fallbackRespawnPoint != null ? fallbackRespawnPoint.rotation : Quaternion.identity;
            Teleport(respawnPos, respawnRot, hardCameraCut: true);
            Context.PinchRecoveryFlashTimer = 0.75f;
            EmitCameraTrauma(0.65f);
        }

        public void ApplyExternalImpulse(Vector3 impulse, bool interruptParkour = false)
        {
            if (interruptParkour && animator != null && animator.isMatchingTarget)
            {
                animator.InterruptMatchTarget(false);
            }

            Context.ExternalVelocity += new Vector3(impulse.x, 0f, impulse.z);
            if (impulse.y > 0.5f)
            {
                Context.VerticalVelocity = impulse.y;
                Context.CoyoteTimer = 0f;
                Context.TimeSinceLastJump = 0f;
                Context.IsJumpApexEligible = true;
                Context.JumpTakeoffY = transform.position.y;
                Context.PeakJumpHeight = 0f;
                Context.PeakDownwardSpeed = 0f;
                Context.ActiveLandingTier = LandingImpactTier.None;
                Context.LandingRecoveryTimer = 0f;
                Context.IsLandingRecoveryLocked = false;
                _hfsm.ForceAirborneFall();
            }
        }

        public void Teleport(Vector3 destPos, Quaternion destRot, bool hardCameraCut)
        {
            Vector3 delta = destPos - transform.position;
            if (animator != null && animator.isMatchingTarget)
            {
                animator.InterruptMatchTarget(false);
            }

            cc.enabled = false;
            cc.height = locomotionConfig.standingHeight;
            cc.center = new Vector3(0f, locomotionConfig.standingHeight * 0.5f, 0f);
            cc.stepOffset = Mathf.Max(locomotionConfig.minStepOffset, locomotionConfig.baseStepOffset);
            transform.SetPositionAndRotation(destPos, destRot);
            cc.enabled = true;
            Physics.SyncTransforms();

            Context.ResetTransientKinematics();
            Context.AirJumpsRemaining = jumpConfig.maxAirJumps;
            motor.ResetPostureVisualsImmediate();
            _animatorBridge.ResetAllParameters();
            _ikSystem?.ResetAllWeightsImmediate();
            _hfsm.ForceGroundedIdle();

            CameraWarpRequested?.Invoke(delta, hardCameraCut);
        }

        private void OnDestroy()
        {
            MovingPlatformMover.IsSimulationPaused = false;

            if (inputReader != null)
            {
                inputReader.PauseStateChanged -= HandlePauseStateChanged;
            }

            CameraWarpRequested = null;
            CameraTraumaRequested = null;
            OnCharacterCrushed = null;
        }

        private void ValidateReferences()
        {
            Debug.Assert(locomotionConfig != null, "[Facade] Missing LocomotionConfig.", this);
            Debug.Assert(jumpConfig != null, "[Facade] Missing JumpConfig.", this);
            Debug.Assert(parkourConfig != null, "[Facade] Missing ParkourConfig.", this);
            Debug.Assert(fluidFlightConfig != null, "[Facade] Missing FluidFlightConfig.", this);
            Debug.Assert(cameraConfig != null, "[Facade] Missing CameraConfig.", this);
            Debug.Assert(cc != null, "[Facade] Missing CharacterController.", this);
            Debug.Assert(inputReader != null, "[Facade] Missing InputReader.", this);
            Debug.Assert(scanner != null, "[Facade] Missing EnvironmentScanner.", this);
            Debug.Assert(motor != null, "[Facade] Missing HybridMovementMotor.", this);
            if (ikProviderBehaviour != null)
            {
                Debug.Assert(ikProviderBehaviour is ICharacterIK, "[Facade] ikProviderBehaviour must implement ICharacterIK.", this);
            }
        }
    }
}
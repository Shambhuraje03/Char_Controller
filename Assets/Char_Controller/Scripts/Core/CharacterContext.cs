using UnityEngine;

namespace ParkourController.Core
{
    public enum ActiveInputDeviceType
    {
        KeyboardMouse = 0,
        Gamepad = 1
    }

    public enum CharacterOrientationMode
    {
        FreeRun = 0,
        StrafeLockOn = 1
    }

    public enum InputHoldMode
    {
        Hold = 0,
        Toggle = 1
    }

    public enum LandingImpactTier
    {
        None = 0,
        SoftLand = 1,
        HeavyStumble = 2,
        HardLand = 3
    }

    public struct ParkourCandidateData
    {
        public bool IsValid;
        public Vector3 WallPoint;
        public Vector3 WallNormal;
        public Vector3 TopPoint;
        public float ObstacleHeight;
        public float ObstacleThickness;
        public bool HasDropOffBehind;
        public bool IsUltraThinRailing;
    }

    public struct LedgeHopCandidateData
    {
        public bool IsValid;
        public Vector3 TargetLipPoint;
        public Vector3 TargetWallNormal;
    }

    public struct DropToHangCandidateData
    {
        public bool IsValid;
        public Vector3 LipPoint;
        public Vector3 WallNormal;
    }

    public sealed class CharacterContext
    {
        // 1. Input & Forgiveness
        public Vector2 RawMoveInput;
        public Vector3 WorldMoveDir;
        public readonly Vector2[] InputHistory = new Vector2[3];
        public ActiveInputDeviceType ActiveInputDevice;
        public bool WalkHeld;
        public bool WalkToggleActive;
        public bool SprintHeld;
        public bool SprintToggleActive;
        public bool CrouchHeld;
        public bool CrouchToggleActive;
        public bool JumpHeld;
        public bool ClimbHeld;
        public bool ClimbToggleActive;
        public bool AimHeld;
        public bool AimToggleActive;
        public bool IsWalkActive;
        public bool IsSprintActive;
        public bool IsCrouchActive;
        public bool IsClimbActive;
        public bool IsAimActive;
        public bool IsInputZeroFor3Frames = true;
        public bool IsPaused;
        public float CoyoteTimer;
        public float JumpBufferTimer;
        public float RollBufferTimer;
        public float LedgeDropCooldown;
        public float AirControlLockTimer;
        public Vector3 LockedUphillDir;
        public int LatchedShimmySign;
        public Vector2 LatchedRawStickDir;
        public bool IsShimmyInputLatched;

        // 2. Kinematics, Platforms & Impulses
        public float DeltaTime;
        public Vector3 Velocity;
        public Vector3 ActualVelocity;
        public Vector3 ExternalVelocity;
        public float VerticalVelocity;
        public float VerticalDisplacementY;
        public float PeakDownwardSpeed;
        public float PlanarSpeed;
        public float ActualPlanarSpeed;
        public float CurrentYawTurnRate;
        public bool IsGrounded;
        public bool IsCrouching;
        public bool IsSliding;
        public float SlideTimer;
        public float SlideCooldown;
        public float SlideSpeed;
        public Vector3 SlideDirection;
        public bool IsSlidingDownhill;
        public bool IsSteepSlopeSliding;
        public float SteepSlideSpeed;
        public bool IsRunningIntoWall;
        public bool IsCrushed;
        public int PinchRecoveryCount;
        public float PinchRecoveryFlashTimer;
        public bool SnappedToGroundThisTick;
        public bool IsEdgeFloating;
        public bool IsInAcuteCrease;
        public bool IsJumpApexEligible;
        public bool IsDoubleJumping;
        public float DoubleJumpYawBoostTimer;
        public float JumpTakeoffY;
        public float PeakJumpHeight;

        // Landing Impact & Recovery State
        public LandingImpactTier ActiveLandingTier;
        public LandingImpactTier LastLandingTier;
        public float LastLandingImpactSpeed;
        public float LastLandingTraumaSquared;
        public float LandingRecoveryTimer;
        public float LandingRecoveryDuration;
        public bool IsLandingRecoveryLocked;

        public CollisionFlags LastCollisionFlags;
        public float TimeSinceLastGrounded;
        public float TimeSinceLastJump = 999f;
        public Vector3 GroundNormal = Vector3.up;
        public Vector3 SteepNormal;
        public float SlopeAngle;

        // Moving Platform Connection State (Local-Space Delta + Pure-Yaw)
        public Rigidbody ConnectedBody;
        public Transform ConnectedPlatform;
        public Vector3 ConnectionWorldPos;
        public Vector3 ConnectionLocalPos;
        public Quaternion PrevPlatformRot = Quaternion.identity;
        public Vector3 PlatformDisplacementDelta;
        public Vector3 PlatformLinearVelocity;
        public float PlatformYawDeltaDeg;

        // 3. Spatial Scanner Snapshots (Dual-Probe Grounding + Overhead Nudge + Headroom + Parkour + Water)
        public bool SphereGroundHit;
        public Vector3 SphereGroundNormal = Vector3.up;
        public Vector3 SphereGroundPoint;
        public float SphereGroundGap = float.MaxValue;
        public bool CenterGroundHit;
        public Vector3 CenterGroundNormal = Vector3.up;
        public Vector3 CenterGroundPoint;
        public float CenterGroundGap = float.MaxValue;
        public bool HasWalkableGround;
        public bool HasSteepContact;
        public float GroundGap = float.MaxValue;
        public float SignedGroundGap;
        public float SteepPerpGap = float.MaxValue;
        public Collider GroundCollider;

        public bool OverheadInnerHit;
        public int OverheadOuterHitCount;
        public bool OverheadCornerNudgeActive;
        public Vector3 OverheadNudgeDisplacement;

        public ParkourCandidateData ParkourCandidate;
        public ScriptableObject ActiveParkourAction;
        public bool IsCrouchMantle;
        public bool LedgeHit;
        public Vector3 LedgeWallNormal;
        public Vector3 LedgeLeftHandPos;
        public Vector3 LedgeRightHandPos;
        public LedgeHopCandidateData LedgeHopCandidate;
        public DropToHangCandidateData DropToHangCandidate;
        public float Submergence;
        public float WaterSurfaceY;
        public bool HasStandingHeadroom = true;
        public bool HasCrouchHeadroom = true;
        public bool IsCameraUnderwater;

        // 4. Motor & IK Ownership
        public bool UseRootMotion;
        public bool RootMotionControlsVertical;
        public bool RootMotionControlsRotation;
        public float RootMotionMultiplier = 1f;
        public CharacterOrientationMode OrientationMode = CharacterOrientationMode.FreeRun;
        public int AirJumpsRemaining;
        public bool AllowWallHandIK;
        public bool AllowFootIK;
        public bool AllowLedgeHandIK;
        public int LastRequestedBaseFullPathHash;

        // Telemetry Labels (constant string literals only — zero GC)
        public string ActiveStateLabel = "Boot";
        public string JumpPhaseLabel = "None";

        public void ResetTransientKinematics()
        {
            Velocity = Vector3.zero;
            ActualVelocity = Vector3.zero;
            ExternalVelocity = Vector3.zero;
            VerticalVelocity = 0f;
            VerticalDisplacementY = 0f;
            PeakDownwardSpeed = 0f;
            PlanarSpeed = 0f;
            ActualPlanarSpeed = 0f;
            CurrentYawTurnRate = 0f;
            IsGrounded = false;
            IsCrouching = false;
            IsSliding = false;
            SlideTimer = 0f;
            SlideCooldown = 0f;
            SlideSpeed = 0f;
            SlideDirection = Vector3.zero;
            IsSlidingDownhill = false;
            IsSteepSlopeSliding = false;
            SteepSlideSpeed = 0f;
            IsRunningIntoWall = false;
            IsCrushed = false;
            SnappedToGroundThisTick = false;
            IsEdgeFloating = false;
            IsInAcuteCrease = false;
            IsJumpApexEligible = false;
            IsDoubleJumping = false;
            DoubleJumpYawBoostTimer = 0f;
            JumpTakeoffY = 0f;
            PeakJumpHeight = 0f;
            ActiveLandingTier = LandingImpactTier.None;
            LastLandingTier = LandingImpactTier.None;
            LastLandingImpactSpeed = 0f;
            LastLandingTraumaSquared = 0f;
            LandingRecoveryTimer = 0f;
            LandingRecoveryDuration = 0f;
            IsLandingRecoveryLocked = false;
            LastCollisionFlags = CollisionFlags.None;
            TimeSinceLastGrounded = 0f;
            TimeSinceLastJump = 999f;
            GroundNormal = Vector3.up;
            SteepNormal = Vector3.zero;
            SlopeAngle = 0f;
            SphereGroundHit = false;
            SphereGroundNormal = Vector3.up;
            SphereGroundPoint = Vector3.zero;
            SphereGroundGap = float.MaxValue;
            CenterGroundHit = false;
            CenterGroundNormal = Vector3.up;
            CenterGroundPoint = Vector3.zero;
            CenterGroundGap = float.MaxValue;
            HasWalkableGround = false;
            HasSteepContact = false;
            GroundGap = float.MaxValue;
            SignedGroundGap = 0f;
            SteepPerpGap = float.MaxValue;
            GroundCollider = null;
            OverheadInnerHit = false;
            OverheadOuterHitCount = 0;
            OverheadCornerNudgeActive = false;
            OverheadNudgeDisplacement = Vector3.zero;
            ConnectedBody = null;
            ConnectedPlatform = null;
            ConnectionWorldPos = Vector3.zero;
            ConnectionLocalPos = Vector3.zero;
            PrevPlatformRot = Quaternion.identity;
            PlatformDisplacementDelta = Vector3.zero;
            PlatformLinearVelocity = Vector3.zero;
            PlatformYawDeltaDeg = 0f;
            CoyoteTimer = 0f;
            JumpBufferTimer = 0f;
            RollBufferTimer = 0f;
            LedgeDropCooldown = 0f;
            AirControlLockTimer = 0f;
            LockedUphillDir = Vector3.zero;
            IsShimmyInputLatched = false;
            LatchedShimmySign = 0;
            LatchedRawStickDir = Vector2.zero;
            UseRootMotion = false;
            RootMotionControlsVertical = false;
            RootMotionControlsRotation = false;
            RootMotionMultiplier = 1f;
            LastRequestedBaseFullPathHash = 0;
            WalkToggleActive = false;
            IsWalkActive = false;
            SprintToggleActive = false;
            IsSprintActive = false;
            CrouchToggleActive = false;
            IsCrouchActive = false;
            AimToggleActive = false;
            IsAimActive = false;
            HasStandingHeadroom = true;
            HasCrouchHeadroom = true;
            JumpPhaseLabel = "None";
        }
    }
}
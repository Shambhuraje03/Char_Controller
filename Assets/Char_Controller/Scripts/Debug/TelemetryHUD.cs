using System.Text;
using ParkourController.Core;
using TMPro;
using UnityEngine;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine.InputSystem;
#endif

namespace ParkourController.DebugTools
{
    public sealed class TelemetryHUD : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private CharacterControllerFacade facade;
        [SerializeField] private TMP_Text hudText;
        [SerializeField] private GameObject hudRoot;

        [Header("Display")]
        [SerializeField] private bool hudVisible = true;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private const int BufferCapacity = 1152;
        private readonly StringBuilder _sb = new StringBuilder(BufferCapacity);
        private readonly char[] _charBuffer = new char[BufferCapacity];
        private readonly char[] _digitScratch = new char[12];
        private float _smoothedFps = 60f;

        private void Awake()
        {
            if (hudRoot != null)
            {
                hudRoot.SetActive(hudVisible);
            }
        }

        private void Update()
        {
            if (Time.unscaledDeltaTime > 1e-5f)
            {
                float instFps = 1f / Time.unscaledDeltaTime;
                _smoothedFps = Mathf.Lerp(_smoothedFps, instFps, 0.1f);
            }

            if (Keyboard.current != null && Keyboard.current.f7Key.wasPressedThisFrame)
            {
                hudVisible = !hudVisible;
                if (hudRoot != null)
                {
                    hudRoot.SetActive(hudVisible);
                }
            }
        }

        // Invoked at Execution Order +200 from PostCameraDriver.LateUpdate()
        public void RefreshHUD()
        {
            if (!hudVisible || hudText == null || facade == null || facade.Context == null) return;

            CharacterContext ctx = facade.Context;
            CharacterController cc = facade.Controller;
            Animator anim = facade.Animator;

            _sb.Clear();

            _sb.Append("STATE  : ").Append(ctx.ActiveStateLabel ?? "None").Append('\n');
            _sb.Append("TIME   : fps=").AppendInt(Mathf.RoundToInt(_smoothedFps), _digitScratch)
               .Append(" | scale=").AppendFloat2(Time.timeScale, _digitScratch)
               .Append(" | fixedDt=").AppendFloat3(Time.fixedDeltaTime, _digitScratch)
               .Append(" | dt=").AppendFloat3(ctx.DeltaTime, _digitScratch).Append('\n');

            _sb.Append("INPUT  : raw=(").AppendFloat2(ctx.RawMoveInput.x, _digitScratch)
               .Append(", ").AppendFloat2(ctx.RawMoveInput.y, _digitScratch)
               .Append(") | dev=").Append(ctx.ActiveInputDevice == ActiveInputDeviceType.Gamepad ? "PAD" : "KBM")
               .Append(" | pause=").AppendBool(ctx.IsPaused).Append('\n');

            _sb.Append("FLAGS  : spr=").AppendBool(ctx.IsSprintActive)
               .Append(" | crch=").AppendBool(ctx.IsCrouchActive)
               .Append(" | clmb=").AppendBool(ctx.IsClimbActive)
               .Append(" | zero3=").AppendBool(ctx.IsInputZeroFor3Frames).Append('\n');

            _sb.Append("WDIR   : (").AppendFloat2(ctx.WorldMoveDir.x, _digitScratch)
               .Append(", ").AppendFloat2(ctx.WorldMoveDir.y, _digitScratch)
               .Append(", ").AppendFloat2(ctx.WorldMoveDir.z, _digitScratch)
               .Append(") | mag=").AppendFloat2(ctx.WorldMoveDir.magnitude, _digitScratch).Append('\n');

            _sb.Append("PLANAR : speed=").AppendFloat2(ctx.ActualPlanarSpeed, _digitScratch)
               .Append(" m/s | wallPush=").AppendBool(ctx.IsRunningIntoWall).Append('\n');

            _sb.Append("VERT   : velY=").AppendFloat2(ctx.VerticalVelocity, _digitScratch)
               .Append(" | peakDown=").AppendFloat2(ctx.PeakDownwardSpeed, _digitScratch)
               .Append(" | peakH=").AppendFloat2(ctx.PeakJumpHeight, _digitScratch).Append("m\n");

            _sb.Append("JUMP   : phase=").Append(ctx.JumpPhaseLabel ?? "None")
               .Append(" | airJmp=").AppendInt(ctx.AirJumpsRemaining, _digitScratch)
               .Append(" | nudge=").AppendBool(ctx.OverheadCornerNudgeActive).Append('\n');

            _sb.Append("LAND   : tier=").Append(GetLandingTierLabel(ctx.LastLandingTier))
               .Append(" | spd=").AppendFloat2(ctx.LastLandingImpactSpeed, _digitScratch)
               .Append(" | trm2=").AppendFloat2(ctx.LastLandingTraumaSquared, _digitScratch)
               .Append(" | lock=").AppendBool(ctx.IsLandingRecoveryLocked).Append('\n');

            _sb.Append("EXTVEL : (").AppendFloat2(ctx.ExternalVelocity.x, _digitScratch)
               .Append(", ").AppendFloat2(ctx.ExternalVelocity.y, _digitScratch)
               .Append(", ").AppendFloat2(ctx.ExternalVelocity.z, _digitScratch).Append(")\n");

            _sb.Append("GROUND : gnd=").AppendBool(ctx.IsGrounded)
               .Append(" | snap=").AppendBool(ctx.SnappedToGroundThisTick)
               .Append(" | edge=").AppendBool(ctx.IsEdgeFloating)
               .Append(" | crease=").AppendBool(ctx.IsInAcuteCrease).Append('\n');

            _sb.Append("PLATF  : ride=").AppendBool(ctx.ConnectedPlatform != null)
               .Append(" | v=(").AppendFloat2(ctx.PlatformLinearVelocity.x, _digitScratch)
               .Append(",").AppendFloat2(ctx.PlatformLinearVelocity.y, _digitScratch)
               .Append(",").AppendFloat2(ctx.PlatformLinearVelocity.z, _digitScratch)
               .Append(") | pinch=").AppendInt(ctx.PinchRecoveryCount, _digitScratch).Append('\n');

            _sb.Append("SLOPE  : angle=").AppendFloat2(ctx.SlopeAngle, _digitScratch)
               .Append(" deg | n.y=").AppendFloat2(ctx.GroundNormal.y, _digitScratch)
               .Append(" | stepOff=").AppendFloat3(cc != null ? cc.stepOffset : 0f, _digitScratch).Append('\n');

            _sb.Append("POSTUR : H=").AppendFloat2(cc != null ? cc.height : 0f, _digitScratch)
               .Append("m | standClr=").AppendBool(ctx.HasStandingHeadroom)
               .Append(" | crch=").AppendBool(ctx.IsCrouching)
               .Append(" | sld=").AppendBool(ctx.IsSliding).Append('\n');

            _sb.Append("STEEP  : slide=").AppendBool(ctx.IsSteepSlopeSliding)
               .Append(" | spd=").AppendFloat2(ctx.SteepSlideSpeed, _digitScratch)
               .Append(" | airLock=").AppendFloat2(ctx.AirControlLockTimer, _digitScratch).Append("s\n");

            _sb.Append("WATER  : S=").AppendFloat2(ctx.Submergence, _digitScratch)
               .Append(" | camUnder=").AppendBool(ctx.IsCameraUnderwater).Append('\n');

            bool isMatching = anim != null && anim.isMatchingTarget;
            _sb.Append("ANIM   : RM=").AppendBool(ctx.UseRootMotion)
               .Append(" | matchTgt=").AppendBool(isMatching)
               .Append(" | shimLatch=").AppendBool(ctx.IsShimmyInputLatched).Append('\n');

            _sb.Append("COYOTE : ");
            AppendBar(_sb, ctx.CoyoteTimer, 0.15f, _digitScratch);
            _sb.Append('\n');

            _sb.Append("J-BUF  : ");
            AppendBar(_sb, ctx.JumpBufferTimer, 0.15f, _digitScratch);
            _sb.Append('\n');

            _sb.Append("R-BUF  : ");
            AppendBar(_sb, ctx.RollBufferTimer, 0.20f, _digitScratch);
            _sb.Append('\n');

            _sb.Append("L-DROP : ");
            AppendBar(_sb, ctx.LedgeDropCooldown, 0.35f, _digitScratch);
            _sb.Append('\n');

            _sb.Append("[F4 FPS | F5 Warp | F6 Knock | F7 HUD | F8 Giz | F9 Slow]");

            int len = Mathf.Min(_sb.Length, BufferCapacity);
            _sb.CopyTo(0, _charBuffer, 0, len);
            hudText.SetCharArray(_charBuffer, 0, len);
        }

        private static string GetLandingTierLabel(LandingImpactTier tier)
        {
            switch (tier)
            {
                case LandingImpactTier.SoftLand: return "Soft";
                case LandingImpactTier.HeavyStumble: return "Stumble";
                case LandingImpactTier.HardLand: return "Hard";
                default: return "None";
            }
        }

        private static void AppendBar(StringBuilder sb, float current, float max, char[] scratch)
        {
            const int width = 10;
            float norm = max > 1e-4f ? Mathf.Clamp01(current / max) : 0f;
            int filled = Mathf.RoundToInt(norm * width);

            sb.Append('[');
            for (int i = 0; i < width; i++)
            {
                sb.Append(i < filled ? '#' : '-');
            }
            sb.Append("] ");
            sb.AppendFloat2(current, scratch);
            sb.Append('s');
        }
#else
        private void Awake()
        {
            if (hudRoot != null) hudRoot.SetActive(false);
            enabled = false;
        }

        public void RefreshHUD() { }
#endif
    }

#if UNITY_EDITOR || DEVELOPMENT_BUILD
    internal static class ZeroGCStringBuilderExtensions
    {
        public static StringBuilder AppendBool(this StringBuilder sb, bool value)
        {
            return sb.Append(value ? "ON" : "OFF");
        }

        public static StringBuilder AppendInt(this StringBuilder sb, int value, char[] scratch)
        {
            if (value == 0) return sb.Append('0');

            if (value < 0)
            {
                sb.Append('-');
                value = value == int.MinValue ? int.MaxValue : -value;
            }

            int count = 0;
            while (value > 0 && count < scratch.Length)
            {
                scratch[count++] = (char)('0' + (value % 10));
                value /= 10;
            }

            for (int i = count - 1; i >= 0; i--)
            {
                sb.Append(scratch[i]);
            }

            return sb;
        }

        public static StringBuilder AppendFloat2(this StringBuilder sb, float value, char[] scratch)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return sb.Append("NaN");

            if (value < 0f)
            {
                sb.Append('-');
                value = -value;
            }

            int scaled = Mathf.RoundToInt(value * 100f);
            int whole = scaled / 100;
            int frac = scaled % 100;

            sb.AppendInt(whole, scratch);
            sb.Append('.');
            sb.Append((char)('0' + (frac / 10)));
            sb.Append((char)('0' + (frac % 10)));
            return sb;
        }

        public static StringBuilder AppendFloat3(this StringBuilder sb, float value, char[] scratch)
        {
            if (float.IsNaN(value) || float.IsInfinity(value)) return sb.Append("NaN");

            if (value < 0f)
            {
                sb.Append('-');
                value = -value;
            }

            int scaled = Mathf.RoundToInt(value * 1000f);
            int whole = scaled / 1000;
            int frac = scaled % 1000;

            sb.AppendInt(whole, scratch);
            sb.Append('.');
            sb.Append((char)('0' + (frac / 100)));
            sb.Append((char)('0' + ((frac / 10) % 10)));
            sb.Append((char)('0' + (frac % 10)));
            return sb;
        }
    }
#endif
}
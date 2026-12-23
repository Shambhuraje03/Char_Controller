using ParkourController.Configs;
using ParkourController.Core;
using ParkourController.DebugTools;
using UnityEngine;

namespace ParkourController.Scanner
{
    public sealed class EnvironmentScanner : MonoBehaviour
    {
        private const int HitBufferSize = 8;
        private const float SphereOriginClearance = 0.15f;
        private const float CenterRayOriginHeight = 0.25f;
        private const float MinSteepProbeDepth = 0.70f;

        private static readonly Vector3[] CrownUnitDirs = new Vector3[8];

        static EnvironmentScanner()
        {
            for (int i = 0; i < 8; i++)
            {
                float rad = i * 45f * Mathf.Deg2Rad;
                CrownUnitDirs[i] = new Vector3(Mathf.Cos(rad), 0f, Mathf.Sin(rad));
            }
        }

        private readonly RaycastHit[] _sphereHits = new RaycastHit[HitBufferSize];
        private readonly RaycastHit[] _centerHits = new RaycastHit[HitBufferSize];
        private readonly RaycastHit[] _capsuleHits = new RaycastHit[HitBufferSize];
        private readonly Collider[] _overlapBuffer = new Collider[HitBufferSize];
        private readonly bool[] _crownOuterHits = new bool[8];

        private CharacterContext _context;
        private CharacterController _cc;
        private LocomotionConfig _locomotionConfig;
        private JumpConfig _jumpConfig;
        private ParkourConfig _parkourConfig;
        private FluidFlightConfig _fluidFlightConfig;

        public bool IsInitialized { get; private set; }

        public void Initialize(
            CharacterContext context,
            CharacterController cc,
            LocomotionConfig locomotionConfig,
            JumpConfig jumpConfig,
            ParkourConfig parkourConfig,
            FluidFlightConfig fluidFlightConfig)
        {
            _context = context;
            _cc = cc;
            _locomotionConfig = locomotionConfig;
            _jumpConfig = jumpConfig;
            _parkourConfig = parkourConfig;
            _fluidFlightConfig = fluidFlightConfig;
            IsInitialized = true;
        }

        private void Update()
        {
            if (!IsInitialized || _context == null || _cc == null || _context.IsPaused) return;

            ScanDualProbeGround();
            ScanHeadroomClearance();
            ScanOverheadCornerNudge();
        }

        private void ScanHeadroomClearance()
        {
            int solidMask = _parkourConfig.solidEnvironmentMask;
            Vector3 footPos = transform.position;
            float r = _cc.radius;

            bool standingClear = HasCapsuleClearance(footPos, _locomotionConfig.standingHeight, r, solidMask);
            bool crouchClear = HasCapsuleClearance(footPos, _locomotionConfig.crouchHeight, r, solidMask);

            _context.HasStandingHeadroom = standingClear;
            _context.HasCrouchHeadroom = crouchClear;

            // Visualize Trace 4 standing clearance wireframe (Green = Pass, Red = Blocked) while low or blocked
            if (ParkourDebugDraw.IsDrawingEnabled && (_context.IsCrouching || _context.IsSliding || !standingClear))
            {
                float checkRadius = Mathf.Max(0.05f, r - 0.02f);
                Vector3 p0 = footPos + Vector3.up * (r + 0.04f);
                Vector3 p1 = footPos + Vector3.up * Mathf.Max(r + 0.05f, _locomotionConfig.standingHeight - checkRadius);
                Color col = standingClear ? DebugProbeColors.ClearancePass : DebugProbeColors.ClearanceBlocked;
                ParkourDebugDraw.Capsule(p0, p1, checkRadius, col);
            }
        }

        public bool HasCapsuleClearance(Vector3 footPos, float targetHeight, float ccRadius, int solidMask)
        {
            float checkRadius = Mathf.Max(0.05f, ccRadius - 0.02f); // 0.33 m for R = 0.35 m
            Vector3 point0 = footPos + Vector3.up * (ccRadius + 0.04f); // y = 0.39 m (bottom crown at +0.06 m)
            Vector3 point1 = footPos + Vector3.up * Mathf.Max(ccRadius + 0.05f, targetHeight - checkRadius);
            // Standing (1.80 m): point1.y = 1.47 m -> exact top crown at 1.80 m
            // Crouch   (0.90 m): point1.y = 0.57 m -> exact top crown at 0.90 m

            int hits = Physics.OverlapCapsuleNonAlloc(
                point0,
                point1,
                checkRadius,
                _overlapBuffer,
                solidMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hits; i++)
            {
                if (_overlapBuffer[i] != null && _overlapBuffer[i] != _cc)
                {
                    return false;
                }
            }

            return true;
        }

        private void ScanDualProbeGround()
        {
            int solidMask = _parkourConfig.solidEnvironmentMask;
            float minGroundDot = _locomotionConfig.MinGroundDot;
            float contactTol = _locomotionConfig.groundContactTolerance + _cc.skinWidth;

            float descendingExtra = Mathf.Max(0f, -_context.PlatformDisplacementDelta.y);
            float probeDepth = Mathf.Max(_locomotionConfig.snapToGroundMaxDist + descendingExtra, MinSteepProbeDepth);

            Vector3 rootPos = transform.position;
            float sphereRadius = _cc.radius * _locomotionConfig.sphereCastRadiusRatio;

            Vector3 sphereOrigin = rootPos + Vector3.up * (sphereRadius + SphereOriginClearance);
            float sphereCastDist = SphereOriginClearance + probeDepth;

            bool sphereHitValid = TrySphereCastSolid(
                sphereOrigin,
                sphereRadius,
                Vector3.down,
                sphereCastDist,
                solidMask,
                out RaycastHit bestSphereHit);

            Vector3 centerOrigin = rootPos + Vector3.up * CenterRayOriginHeight;
            float centerCastDist = CenterRayOriginHeight + probeDepth;

            bool centerHitValid = TryRaycastSolid(
                centerOrigin,
                Vector3.down,
                centerCastDist,
                solidMask,
                out RaycastHit bestCenterHit);

            _context.SphereGroundHit = sphereHitValid;
            if (sphereHitValid)
            {
                _context.SphereGroundNormal = bestSphereHit.normal;
                _context.SphereGroundPoint = bestSphereHit.point;
                _context.SphereGroundGap = bestSphereHit.distance - SphereOriginClearance;
            }
            else
            {
                _context.SphereGroundNormal = Vector3.up;
                _context.SphereGroundPoint = rootPos;
                _context.SphereGroundGap = float.MaxValue;
            }

            _context.CenterGroundHit = centerHitValid;
            if (centerHitValid)
            {
                _context.CenterGroundNormal = bestCenterHit.normal;
                _context.CenterGroundPoint = bestCenterHit.point;
                _context.CenterGroundGap = bestCenterHit.distance - CenterRayOriginHeight;
            }
            else
            {
                _context.CenterGroundNormal = Vector3.up;
                _context.CenterGroundPoint = rootPos;
                _context.CenterGroundGap = float.MaxValue;
            }

            bool centerWalkable = centerHitValid && bestCenterHit.normal.y >= minGroundDot;
            bool sphereWalkable = sphereHitValid && bestSphereHit.normal.y >= minGroundDot;
            bool centerNearFeet = centerWalkable && _context.CenterGroundGap <= contactTol;

            _context.HasWalkableGround = false;
            _context.HasSteepContact = false;
            _context.GroundGap = float.MaxValue;
            _context.SteepPerpGap = float.MaxValue;
            _context.GroundCollider = null;
            _context.SteepNormal = Vector3.zero;

            if (centerNearFeet)
            {
                _context.HasWalkableGround = true;
                _context.GroundNormal = bestCenterHit.normal;
                _context.GroundGap = Mathf.Max(0f, _context.CenterGroundGap);
                _context.GroundCollider = bestCenterHit.collider;
            }
            else if (sphereWalkable)
            {
                bool useCenterForSlope = centerWalkable &&
                    Mathf.Abs(_context.CenterGroundGap - _context.SphereGroundGap) <= 0.12f;

                _context.HasWalkableGround = true;
                _context.GroundNormal = useCenterForSlope ? bestCenterHit.normal : bestSphereHit.normal;
                _context.GroundGap = Mathf.Max(0f, useCenterForSlope ? _context.CenterGroundGap : _context.SphereGroundGap);
                _context.GroundCollider = useCenterForSlope ? bestCenterHit.collider : bestSphereHit.collider;
            }
            else if (centerWalkable)
            {
                _context.HasWalkableGround = true;
                _context.GroundNormal = bestCenterHit.normal;
                _context.GroundGap = Mathf.Max(0f, _context.CenterGroundGap);
                _context.GroundCollider = bestCenterHit.collider;
            }
            else
            {
                Vector3 bottomHemiCenter = rootPos + Vector3.up * _cc.radius;

                if (sphereHitValid && bestSphereHit.normal.y > 0.01f && bestSphereHit.normal.y < minGroundDot)
                {
                    _context.HasSteepContact = true;
                    _context.SteepNormal = bestSphereHit.normal;
                    _context.GroundGap = Mathf.Max(0f, _context.SphereGroundGap);
                    _context.SteepPerpGap = Mathf.Max(0f,
                        Vector3.Dot(bottomHemiCenter - bestSphereHit.point, bestSphereHit.normal) - _cc.radius);
                    _context.GroundCollider = bestSphereHit.collider;
                }
                else if (centerHitValid && bestCenterHit.normal.y > 0.01f && bestCenterHit.normal.y < minGroundDot)
                {
                    _context.HasSteepContact = true;
                    _context.SteepNormal = bestCenterHit.normal;
                    _context.GroundGap = Mathf.Max(0f, _context.CenterGroundGap);
                    _context.SteepPerpGap = Mathf.Max(0f,
                        Vector3.Dot(bottomHemiCenter - bestCenterHit.point, bestCenterHit.normal) - _cc.radius);
                    _context.GroundCollider = bestCenterHit.collider;
                }

                _context.GroundNormal = Vector3.up;
            }

            Vector3 activeNormal = _context.HasWalkableGround
                ? _context.GroundNormal
                : (_context.HasSteepContact ? _context.SteepNormal : Vector3.up);
            _context.SlopeAngle = Vector3.Angle(Vector3.up, activeNormal);

            DrawGroundDebugProbes(centerOrigin, centerCastDist);
        }

        private void ScanOverheadCornerNudge()
        {
            _context.OverheadInnerHit = false;
            _context.OverheadOuterHitCount = 0;
            _context.OverheadCornerNudgeActive = false;
            _context.OverheadNudgeDisplacement = Vector3.zero;

            if (_jumpConfig == null) return;

            bool risingAirborne = !_context.IsGrounded && _context.VerticalVelocity > 0.05f;
            bool imminentJump = _context.IsGrounded && _context.JumpBufferTimer > 0f && _context.HasStandingHeadroom;
            if (!risingAirborne && !imminentJump) return;

            int solidMask = _parkourConfig.solidEnvironmentMask;
            float dt = Mathf.Max(_context.DeltaTime, 1e-4f);
            float projectedVy = risingAirborne ? _context.VerticalVelocity : _jumpConfig.PrimaryJumpVelocity;
            float lookahead = Mathf.Max(
                _jumpConfig.overheadMinLookahead,
                projectedVy * dt + _jumpConfig.overheadExtraLookahead);

            Vector3 rootPos = transform.position;
            float rCap = _cc.radius;
            float rInner = rCap * _jumpConfig.overheadInnerRadiusRatio;
            Vector3 topHemiCenter = rootPos + Vector3.up * Mathf.Max(rCap, _cc.height - rCap);

            float innerCastDist = (rCap - rInner) + lookahead;
            bool innerHit = TrySphereCastSolid(
                topHemiCenter,
                rInner,
                Vector3.up,
                innerCastDist,
                solidMask,
                out RaycastHit innerHitInfo) && innerHitInfo.normal.y < -0.25f;

            _context.OverheadInnerHit = innerHit;

            if (ParkourDebugDraw.IsDrawingEnabled)
            {
                Color innerColor = innerHit ? DebugProbeColors.ClearanceBlocked : DebugProbeColors.OverheadAndDrop;
                ParkourDebugDraw.Line(topHemiCenter, topHemiCenter + Vector3.up * (rCap + lookahead), innerColor);
            }

            float outerCastDist = rCap + lookahead;
            int hitCount = 0;
            Vector3 sumHitDirs = Vector3.zero;

            for (int i = 0; i < 8; i++)
            {
                Vector3 radialDir = CrownUnitDirs[i];
                Vector3 rayOrigin = topHemiCenter + radialDir * rCap;

                bool hit = TryRaycastSolid(
                    rayOrigin,
                    Vector3.up,
                    outerCastDist,
                    solidMask,
                    out RaycastHit outerHitInfo) && outerHitInfo.normal.y < -0.25f;

                _crownOuterHits[i] = hit;
                if (hit)
                {
                    hitCount++;
                    sumHitDirs += radialDir;
                }

                if (ParkourDebugDraw.IsDrawingEnabled)
                {
                    Color rayColor = hit ? DebugProbeColors.ClearanceBlocked : DebugProbeColors.OverheadAndDrop;
                    float drawLen = hit ? outerHitInfo.distance : outerCastDist;
                    ParkourDebugDraw.Line(rayOrigin, rayOrigin + Vector3.up * drawLen, rayColor);
                }
            }

            _context.OverheadOuterHitCount = hitCount;

            if (innerHit || hitCount < 1 || hitCount > 3 || sumHitDirs.sqrMagnitude < 1e-4f)
            {
                return;
            }

            int contiguousRuns = 0;
            for (int i = 0; i < 8; i++)
            {
                if (_crownOuterHits[i] && !_crownOuterHits[(i + 1) & 7])
                {
                    contiguousRuns++;
                }
            }

            if (contiguousRuns != 1) return;

            Vector3 escapeDir = (-sumHitDirs).normalized;
            float desiredNudge = Mathf.Min(_jumpConfig.overheadMaxNudgeStep, 0.08f);
            float castRadius = Mathf.Max(0.05f, rCap - 0.01f);
            Vector3 p0 = rootPos + Vector3.up * (rCap + 0.02f);
            Vector3 p1 = rootPos + Vector3.up * Mathf.Max(rCap + 0.03f, _cc.height - rCap);

            float safeNudge = desiredNudge;
            if (TryCapsuleCastSolid(p0, p1, castRadius, escapeDir, desiredNudge + _cc.skinWidth, solidMask, out RaycastHit sideHit))
            {
                safeNudge = Mathf.Max(0f, sideHit.distance - _cc.skinWidth);
            }

            if (safeNudge > 0.002f)
            {
                _context.OverheadCornerNudgeActive = true;
                _context.OverheadNudgeDisplacement = escapeDir * safeNudge;

                if (ParkourDebugDraw.IsDrawingEnabled)
                {
                    ParkourDebugDraw.Ray(topHemiCenter + Vector3.up * rCap, escapeDir, 0.65f, DebugProbeColors.ClearancePass);
                }
            }
        }

        private void DrawGroundDebugProbes(Vector3 centerOrigin, float centerCastDist)
        {
            if (!ParkourDebugDraw.IsDrawingEnabled) return;

            if (_context.HasWalkableGround)
            {
                Vector3 hitPt = _context.CenterGroundHit && _context.CenterGroundNormal.y >= _locomotionConfig.MinGroundDot
                    ? _context.CenterGroundPoint
                    : _context.SphereGroundPoint;
                ParkourDebugDraw.Ray(hitPt, _context.GroundNormal, 0.85f, DebugProbeColors.GroundWalkable);
            }
            else if (_context.HasSteepContact)
            {
                Vector3 hitPt = _context.SphereGroundHit ? _context.SphereGroundPoint : _context.CenterGroundPoint;
                ParkourDebugDraw.Ray(hitPt, _context.SteepNormal, 0.85f, DebugProbeColors.SlopeSteep);
            }
            else
            {
                ParkourDebugDraw.Line(centerOrigin, centerOrigin + Vector3.down * Mathf.Min(centerCastDist, 0.65f), DebugProbeColors.ShortStepAndGrid);
            }

            if (_context.CenterGroundHit)
            {
                Color rayColor = _context.CenterGroundNormal.y >= _locomotionConfig.MinGroundDot
                    ? DebugProbeColors.GroundWalkable
                    : DebugProbeColors.SlopeSteep;
                ParkourDebugDraw.Line(centerOrigin, _context.CenterGroundPoint, rayColor);
            }
        }

        // ---------------- Explicit QueryTriggerInteraction.Ignore Wrappers ----------------

        public bool TryRaycastSolid(
            Vector3 origin,
            Vector3 direction,
            float maxDistance,
            int layerMask,
            out RaycastHit closestHit)
        {
            int count = Physics.RaycastNonAlloc(
                origin,
                direction,
                _centerHits,
                maxDistance,
                layerMask,
                QueryTriggerInteraction.Ignore);

            return SelectClosestValidHit(_centerHits, count, out closestHit);
        }

        public bool TrySphereCastSolid(
            Vector3 origin,
            float radius,
            Vector3 direction,
            float maxDistance,
            int layerMask,
            out RaycastHit closestHit)
        {
            int count = Physics.SphereCastNonAlloc(
                origin,
                radius,
                direction,
                _sphereHits,
                maxDistance,
                layerMask,
                QueryTriggerInteraction.Ignore);

            return SelectClosestValidHit(_sphereHits, count, out closestHit);
        }

        public bool TryCapsuleCastSolid(
            Vector3 point1,
            Vector3 point2,
            float radius,
            Vector3 direction,
            float maxDistance,
            int layerMask,
            out RaycastHit closestHit)
        {
            int count = Physics.CapsuleCastNonAlloc(
                point1,
                point2,
                radius,
                direction,
                _capsuleHits,
                maxDistance,
                layerMask,
                QueryTriggerInteraction.Ignore);

            return SelectClosestValidHit(_capsuleHits, count, out closestHit);
        }

        private bool SelectClosestValidHit(RaycastHit[] buffer, int count, out RaycastHit closestHit)
        {
            closestHit = default;
            float bestDist = float.MaxValue;
            bool found = false;

            for (int i = 0; i < count; i++)
            {
                RaycastHit candidate = buffer[i];
                if (candidate.collider == null || candidate.collider == _cc) continue;
                if (candidate.distance <= 0f) continue;

                if (candidate.distance < bestDist)
                {
                    bestDist = candidate.distance;
                    closestHit = candidate;
                    found = true;
                }
            }

            return found;
        }
    }
}
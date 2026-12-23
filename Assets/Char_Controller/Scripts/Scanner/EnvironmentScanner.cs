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
        private static readonly float[] EjectDistanceSteps = { 0.85f, 1.25f, 1.65f, 2.05f };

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

            // 1. Compute local-space PlatformDisplacementDelta + Pure-Yaw BEFORE ground/headroom probes run
            EvaluateConnectedPlatformDelta();

            // 2. Dual-Probe Grounding with ascending/descending vertical elevator probe offsets
            ScanDualProbeGround();

            // 3. Standing & Crouch headroom clearance (ignores own platform deck, adds ascending lookahead)
            ScanHeadroomClearance();

            // 4. 3D 8-ray crown overhead corner correction
            ScanOverheadCornerNudge();
        }

        private void EvaluateConnectedPlatformDelta()
        {
            Transform platform = _context.ConnectedPlatform;
            float dt = _context.DeltaTime;

            if (platform == null || !platform.gameObject.activeInHierarchy || dt <= 1e-5f)
            {
                _context.ConnectedPlatform = null;
                _context.ConnectedBody = null;
                _context.PlatformDisplacementDelta = Vector3.zero;
                _context.PlatformLinearVelocity = Vector3.zero;
                _context.PlatformYawDeltaDeg = 0f;
                return;
            }

            Vector3 newWorldPos = platform.TransformPoint(_context.ConnectionLocalPos);
            Vector3 delta = newWorldPos - _context.ConnectionWorldPos;
            _context.PlatformDisplacementDelta = delta;
            _context.PlatformLinearVelocity = delta / dt;

            Quaternion currRot = platform.rotation;
            Quaternion deltaRot = currRot * Quaternion.Inverse(_context.PrevPlatformRot);
            Vector3 rotFwd = deltaRot * Vector3.forward;
            rotFwd.y = 0f;

            float yawDeg = 0f;
            if (rotFwd.sqrMagnitude > 1e-6f)
            {
                yawDeg = Mathf.Atan2(rotFwd.x, rotFwd.z) * Mathf.Rad2Deg;
            }

            _context.PlatformYawDeltaDeg = yawDeg;
        }

        private void ScanHeadroomClearance()
        {
            int solidMask = _parkourConfig.solidEnvironmentMask;
            Transform ownPlatform = _context.ConnectedPlatform;
            Vector3 projectedFootPos = transform.position + _context.PlatformDisplacementDelta;
            float r = _cc.radius;

            // On ascending lifts, extend standing headroom lookahead so Auto-Crouch triggers visibly
            // before the capsule's head reaches an oncoming beam
            float ascendingLookahead = ownPlatform != null && _context.PlatformLinearVelocity.y > 0.5f
                ? Mathf.Min(0.45f, _context.PlatformLinearVelocity.y * 0.06f)
                : 0f;

            bool standingClear = HasCapsuleClearance(
                projectedFootPos,
                _locomotionConfig.standingHeight + ascendingLookahead,
                r,
                solidMask,
                ownPlatform);

            bool crouchClear = HasCapsuleClearance(
                projectedFootPos,
                _locomotionConfig.crouchHeight,
                r,
                solidMask,
                ownPlatform);

            _context.HasStandingHeadroom = standingClear;
            _context.HasCrouchHeadroom = crouchClear;

            if (ParkourDebugDraw.IsDrawingEnabled && (_context.IsCrouching || _context.IsSliding || !standingClear))
            {
                float checkRadius = Mathf.Max(0.05f, r - 0.02f);
                Vector3 p0 = projectedFootPos + Vector3.up * (r + 0.04f);
                Vector3 p1 = projectedFootPos + Vector3.up * Mathf.Max(r + 0.05f, _locomotionConfig.standingHeight - checkRadius);
                Color col = standingClear ? DebugProbeColors.ClearancePass : DebugProbeColors.ClearanceBlocked;
                ParkourDebugDraw.Capsule(p0, p1, checkRadius, col);
            }
        }

        public bool HasCapsuleClearance(
            Vector3 footPos,
            float targetHeight,
            float ccRadius,
            int solidMask,
            Transform ignoredPlatformRoot = null)
        {
            float checkRadius = Mathf.Max(0.05f, ccRadius - 0.02f); // 0.33 m for R = 0.35 m
            Vector3 point0 = footPos + Vector3.up * (ccRadius + 0.04f); // y = 0.39 m (bottom crown at +0.06 m)
            Vector3 point1 = footPos + Vector3.up * Mathf.Max(ccRadius + 0.05f, targetHeight - checkRadius);

            int hits = Physics.OverlapCapsuleNonAlloc(
                point0,
                point1,
                checkRadius,
                _overlapBuffer,
                solidMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < hits; i++)
            {
                Collider col = _overlapBuffer[i];
                if (col == null || col == _cc) continue;
                if (ignoredPlatformRoot != null &&
                    (col.transform == ignoredPlatformRoot || col.transform.IsChildOf(ignoredPlatformRoot)))
                {
                    continue;
                }

                return false;
            }

            return true;
        }

        public bool TryFindSafePinchEjectPosition(
            Vector3 originFootPos,
            float baseEjectDistance,
            out Vector3 safeFootPos,
            out Collider safeFloorCollider)
        {
            safeFootPos = originFootPos;
            safeFloorCollider = null;

            int solidMask = _parkourConfig.solidEnvironmentMask;
            Transform ownPlatform = _context.ConnectedPlatform;
            float r = _cc.radius;
            float minGroundDot = _locomotionConfig.MinGroundDot;

            // Evaluate at the elevator's current height so grounded probes find the deck cleanly
            Vector3 evalOrigin = originFootPos + _context.PlatformDisplacementDelta;

            // Pass 0: Grounded + Standing clearance (keeps player safely on the open side of the elevator)
            // Pass 1: Grounded + Crouched clearance
            // Pass 2: Ungrounded Air fallback + Standing clearance (only if no walkable floor exists nearby)
            for (int pass = 0; pass < 3; pass++)
            {
                bool requireGround = pass < 2;
                float targetHeight = pass == 1 ? _locomotionConfig.crouchHeight : _locomotionConfig.standingHeight;

                for (int d = 0; d < EjectDistanceSteps.Length; d++)
                {
                    float dist = Mathf.Max(EjectDistanceSteps[d], d == 0 ? 0.85f : baseEjectDistance * (0.75f + 0.35f * d));

                    for (int i = 0; i < 8; i++)
                    {
                        Vector3 dir = CrownUnitDirs[i];

                        // Waist-height thin horizontal check: blocks ejecting through solid vertical walls,
                        // but never lets the overhead crushing beam block sliding out from underneath it
                        if (IsHorizontallyObstructed(evalOrigin, dir, dist, solidMask, ownPlatform))
                        {
                            continue;
                        }

                        Vector3 candidateFoot = evalOrigin + dir * dist;

                        if (requireGround)
                        {
                            Vector3 downOrigin = candidateFoot + Vector3.up * 0.45f;
                            if (!TryRaycastSolid(downOrigin, Vector3.down, 0.90f, solidMask, out RaycastHit floorHit))
                            {
                                continue;
                            }

                            if (floorHit.normal.y < minGroundDot)
                            {
                                continue;
                            }

                            candidateFoot.y = floorHit.point.y + 0.02f;
                            Transform floorRoot = floorHit.collider != null ? floorHit.collider.transform : ownPlatform;

                            if (HasCapsuleClearance(candidateFoot, targetHeight, r, solidMask, floorRoot))
                            {
                                safeFootPos = candidateFoot;
                                safeFloorCollider = floorHit.collider;
                                return true;
                            }
                        }
                        else if (HasCapsuleClearance(candidateFoot, targetHeight, r, solidMask, ownPlatform))
                        {
                            safeFootPos = candidateFoot;
                            safeFloorCollider = null;
                            return true;
                        }
                    }
                }
            }

            return false;
        }

        private bool IsHorizontallyObstructed(
            Vector3 footOrigin,
            Vector3 direction,
            float distance,
            int solidMask,
            Transform ignoredPlatformRoot)
        {
            Vector3 waistOrigin = footOrigin + Vector3.up * 0.28f;
            int count = Physics.SphereCastNonAlloc(
                waistOrigin,
                0.12f,
                direction,
                _sphereHits,
                distance,
                solidMask,
                QueryTriggerInteraction.Ignore);

            for (int i = 0; i < count; i++)
            {
                RaycastHit hit = _sphereHits[i];
                if (hit.collider == null || hit.collider == _cc || hit.distance <= 0f) continue;
                if (ignoredPlatformRoot != null &&
                    (hit.collider.transform == ignoredPlatformRoot || hit.collider.transform.IsChildOf(ignoredPlatformRoot)))
                {
                    continue;
                }

                // Ignore overhead ceilings/beams above 0.65 m; only block on true vertical walls
                if (hit.collider.bounds.min.y > footOrigin.y + 0.65f) continue;

                if (Mathf.Abs(hit.normal.y) < 0.5f)
                {
                    return true;
                }
            }

            return false;
        }

        private void ScanDualProbeGround()
        {
            int solidMask = _parkourConfig.solidEnvironmentMask;
            float minGroundDot = _locomotionConfig.MinGroundDot;
            float contactTol = _locomotionConfig.groundContactTolerance + _cc.skinWidth;

            Vector3 platDelta = _context.PlatformDisplacementDelta;
            float ascendingExtra = platDelta.y > 0.0001f ? (platDelta.y + 0.06f) : 0f;
            float descendingExtra = platDelta.y < -0.0001f ? (-platDelta.y + 0.08f) : 0f;
            float probeDepth = Mathf.Max(_locomotionConfig.snapToGroundMaxDist + descendingExtra, MinSteepProbeDepth);

            Vector3 rootPos = transform.position;
            Vector3 probeBasePos = rootPos + new Vector3(platDelta.x, 0f, platDelta.z);
            float sphereRadius = _cc.radius * _locomotionConfig.sphereCastRadiusRatio;

            Vector3 sphereOrigin = probeBasePos + Vector3.up * (sphereRadius + SphereOriginClearance + ascendingExtra);
            float sphereCastDist = SphereOriginClearance + ascendingExtra + probeDepth;

            bool sphereHitValid = TrySphereCastSolid(
                sphereOrigin,
                sphereRadius,
                Vector3.down,
                sphereCastDist,
                solidMask,
                out RaycastHit bestSphereHit);

            Vector3 centerOrigin = probeBasePos + Vector3.up * (CenterRayOriginHeight + ascendingExtra);
            float centerCastDist = CenterRayOriginHeight + ascendingExtra + probeDepth;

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
                _context.SphereGroundGap = bestSphereHit.distance - SphereOriginClearance - ascendingExtra + platDelta.y;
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
                _context.CenterGroundGap = bestCenterHit.distance - CenterRayOriginHeight - ascendingExtra + platDelta.y;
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
            _context.SignedGroundGap = 0f;
            _context.SteepPerpGap = float.MaxValue;
            _context.GroundCollider = null;
            _context.SteepNormal = Vector3.zero;

            if (centerNearFeet)
            {
                _context.HasWalkableGround = true;
                _context.GroundNormal = bestCenterHit.normal;
                _context.SignedGroundGap = _context.CenterGroundGap;
                _context.GroundGap = Mathf.Max(0f, _context.CenterGroundGap);
                _context.GroundCollider = bestCenterHit.collider;
            }
            else if (sphereWalkable)
            {
                bool useCenterForSlope = centerWalkable &&
                    Mathf.Abs(_context.CenterGroundGap - _context.SphereGroundGap) <= 0.12f;

                float chosenGap = useCenterForSlope ? _context.CenterGroundGap : _context.SphereGroundGap;
                _context.HasWalkableGround = true;
                _context.GroundNormal = useCenterForSlope ? bestCenterHit.normal : bestSphereHit.normal;
                _context.SignedGroundGap = chosenGap;
                _context.GroundGap = Mathf.Max(0f, chosenGap);
                _context.GroundCollider = useCenterForSlope ? bestCenterHit.collider : bestSphereHit.collider;
            }
            else if (centerWalkable)
            {
                _context.HasWalkableGround = true;
                _context.GroundNormal = bestCenterHit.normal;
                _context.SignedGroundGap = _context.CenterGroundGap;
                _context.GroundGap = Mathf.Max(0f, _context.CenterGroundGap);
                _context.GroundCollider = bestCenterHit.collider;
            }
            else
            {
                Vector3 bottomHemiCenter = probeBasePos + Vector3.up * (_cc.radius + platDelta.y);

                if (sphereHitValid && bestSphereHit.normal.y > 0.01f && bestSphereHit.normal.y < minGroundDot)
                {
                    _context.HasSteepContact = true;
                    _context.SteepNormal = bestSphereHit.normal;
                    _context.SignedGroundGap = _context.SphereGroundGap;
                    _context.GroundGap = Mathf.Max(0f, _context.SphereGroundGap);
                    _context.SteepPerpGap = Mathf.Max(0f,
                        Vector3.Dot(bottomHemiCenter - bestSphereHit.point, bestSphereHit.normal) - _cc.radius);
                    _context.GroundCollider = bestSphereHit.collider;
                }
                else if (centerHitValid && bestCenterHit.normal.y > 0.01f && bestCenterHit.normal.y < minGroundDot)
                {
                    _context.HasSteepContact = true;
                    _context.SteepNormal = bestCenterHit.normal;
                    _context.SignedGroundGap = _context.CenterGroundGap;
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
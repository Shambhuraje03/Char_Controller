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

        private readonly RaycastHit[] _sphereHits = new RaycastHit[HitBufferSize];
        private readonly RaycastHit[] _centerHits = new RaycastHit[HitBufferSize];

        private CharacterContext _context;
        private CharacterController _cc;
        private LocomotionConfig _locomotionConfig;
        private ParkourConfig _parkourConfig;
        private FluidFlightConfig _fluidFlightConfig;

        public bool IsInitialized { get; private set; }

        public void Initialize(
            CharacterContext context,
            CharacterController cc,
            LocomotionConfig locomotionConfig,
            ParkourConfig parkourConfig,
            FluidFlightConfig fluidFlightConfig)
        {
            _context = context;
            _cc = cc;
            _locomotionConfig = locomotionConfig;
            _parkourConfig = parkourConfig;
            _fluidFlightConfig = fluidFlightConfig;
            IsInitialized = true;
        }

        private void Update()
        {
            if (!IsInitialized || _context == null || _cc == null || _context.IsPaused) return;

            ScanDualProbeGround();
        }

        private void ScanDualProbeGround()
        {
            int solidMask = _parkourConfig.solidEnvironmentMask;
            float minGroundDot = _locomotionConfig.MinGroundDot;
            float contactTol = _locomotionConfig.groundContactTolerance + _cc.skinWidth;

            // Extend probe depth for descending elevators/platforms (wired fully in Step 13)
            float descendingExtra = Mathf.Max(0f, -_context.PlatformDisplacementDelta.y);
            float probeDepth = _locomotionConfig.snapToGroundMaxDist + descendingExtra;

            Vector3 rootPos = transform.position;
            float sphereRadius = _cc.radius * _locomotionConfig.sphereCastRadiusRatio;

            // 1. Primary downward SphereCast originating cleanly inside the capsule
            Vector3 sphereOrigin = rootPos + Vector3.up * (sphereRadius + SphereOriginClearance);
            float sphereCastDist = SphereOriginClearance + probeDepth;

            bool sphereHitValid = TrySphereCastSolid(
                sphereOrigin,
                sphereRadius,
                Vector3.down,
                sphereCastDist,
                solidMask,
                out RaycastHit bestSphereHit);

            // 2. Secondary center Raycast directly beneath the feet
            Vector3 centerOrigin = rootPos + Vector3.up * CenterRayOriginHeight;
            float centerCastDist = CenterRayOriginHeight + probeDepth;

            bool centerHitValid = TryRaycastSolid(
                centerOrigin,
                Vector3.down,
                centerCastDist,
                solidMask,
                out RaycastHit bestCenterHit);

            // Publish raw dual-probe telemetry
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

            // 3. Resolve combined walkable vs. steep classification
            // Center ray overrides interpolated box-edge sphere normals whenever center hits a walkable surface
            bool centerWalkable = centerHitValid && bestCenterHit.normal.y >= minGroundDot;
            bool sphereWalkable = sphereHitValid && bestSphereHit.normal.y >= minGroundDot;
            bool centerNearFeet = centerWalkable && _context.CenterGroundGap <= contactTol;

            _context.HasWalkableGround = false;
            _context.HasSteepContact = false;
            _context.GroundGap = float.MaxValue;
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
                // Prefer center normal if center also hits the same walkable surface within snap range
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
                // Check for non-walkable steep slope contact (0.01 < normal.y < minGroundDot)
                if (sphereHitValid && bestSphereHit.normal.y > 0.01f && bestSphereHit.normal.y < minGroundDot)
                {
                    _context.HasSteepContact = true;
                    _context.SteepNormal = bestSphereHit.normal;
                    _context.GroundGap = Mathf.Max(0f, _context.SphereGroundGap);
                    _context.GroundCollider = bestSphereHit.collider;
                }
                else if (centerHitValid && bestCenterHit.normal.y > 0.01f && bestCenterHit.normal.y < minGroundDot)
                {
                    _context.HasSteepContact = true;
                    _context.SteepNormal = bestCenterHit.normal;
                    _context.GroundGap = Mathf.Max(0f, _context.CenterGroundGap);
                    _context.GroundCollider = bestCenterHit.collider;
                }

                _context.GroundNormal = Vector3.up;
            }

            // Publish slope angle from active surface normal
            Vector3 activeNormal = _context.HasWalkableGround
                ? _context.GroundNormal
                : (_context.HasSteepContact ? _context.SteepNormal : Vector3.up);
            _context.SlopeAngle = Vector3.Angle(Vector3.up, activeNormal);

            // 4. Draw color-coded debug vectors (Lime = Walkable, Crimson = Steep)
            DrawGroundDebugProbes(rootPos, sphereOrigin, sphereCastDist, centerOrigin, centerCastDist);
        }

        private void DrawGroundDebugProbes(
            Vector3 rootPos,
            Vector3 sphereOrigin,
            float sphereCastDist,
            Vector3 centerOrigin,
            float centerCastDist)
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

            // Show subtle vertical center ray down to hit point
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

        private bool SelectClosestValidHit(RaycastHit[] buffer, int count, out RaycastHit closestHit)
        {
            closestHit = default;
            float bestDist = float.MaxValue;
            bool found = false;

            for (int i = 0; i < count; i++)
            {
                RaycastHit candidate = buffer[i];
                if (candidate.collider == null || candidate.collider == _cc) continue;
                if (candidate.distance <= 0f) continue; // Ignore degenerate initial overlap hits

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
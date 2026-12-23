using System.Collections.Generic;
using UnityEngine;

namespace ParkourController.Motor
{
    public sealed class MovingPlatformMover : MonoBehaviour
    {
        public enum PlatformMotionMode
        {
            LinearPingPong = 0,
            TurntableSpin = 1
        }

        [Header("Motion Mode")]
        [SerializeField] private PlatformMotionMode motionMode = PlatformMotionMode.LinearPingPong;

        [Header("Linear Ping-Pong (Vertical Elevator / Horizontal Shuttle)")]
        [SerializeField] private Vector3 localTravelOffset = new Vector3(0f, 8f, 0f);
        [Min(0.1f)][SerializeField] private float linearSpeed = 8.0f;
        [Min(0f)][SerializeField] private float endpointWaitSeconds = 1.0f;

        [Header("Tilted Spinning Turntable")]
        [SerializeField] private float spinDegreesPerSecond = 90f;
        [Range(-25f, 25f)][SerializeField] private float deckTiltDegrees = 8f;

        private static readonly List<MovingPlatformMover> ActivePlatforms = new List<MovingPlatformMover>(16);
        private static int _lastSteppedFrame = -1;

        public static bool IsSimulationPaused { get; set; }

        private Vector3 _startWorldPos;
        private Vector3 _endWorldPos;
        private Quaternion _baseRotation;
        private float _travelLength;
        private float _distanceAlongPath;
        private int _travelDirection = 1;
        private float _waitTimer;
        private float _spinAngleDeg;
        private bool _initialized;

        private void Awake()
        {
            CacheOrigin();
        }

        private void OnEnable()
        {
            if (!_initialized) CacheOrigin();

            if (!ActivePlatforms.Contains(this))
            {
                ActivePlatforms.Add(this);
            }
        }

        private void OnDisable()
        {
            ActivePlatforms.Remove(this);
        }

        private void Update()
        {
            if (IsSimulationPaused) return;
            if (_lastSteppedFrame == Time.frameCount) return;
            _lastSteppedFrame = Time.frameCount;

            float dt = Mathf.Min(Time.deltaTime, 0.05f);
            if (dt <= 1e-5f) return;

            bool anyMoved = false;
            for (int i = 0; i < ActivePlatforms.Count; i++)
            {
                MovingPlatformMover platform = ActivePlatforms[i];
                if (platform != null && platform.isActiveAndEnabled)
                {
                    if (platform.StepPlatform(dt))
                    {
                        anyMoved = true;
                    }
                }
            }

            // Single batched PhysX collider sync per tick at -200 (before -100 probes run)
            if (anyMoved)
            {
                Physics.SyncTransforms();
            }
        }

        private void CacheOrigin()
        {
            _startWorldPos = transform.position;
            _endWorldPos = _startWorldPos + localTravelOffset;
            _baseRotation = transform.rotation;
            _travelLength = localTravelOffset.magnitude;
            _distanceAlongPath = 0f;
            _travelDirection = 1;
            _waitTimer = 0f;
            _spinAngleDeg = 0f;
            _initialized = true;
        }

        private bool StepPlatform(float dt)
        {
            if (motionMode == PlatformMotionMode.LinearPingPong)
            {
                if (_travelLength <= 1e-4f || linearSpeed <= 1e-4f) return false;

                if (_waitTimer > 0f)
                {
                    _waitTimer = Mathf.Max(0f, _waitTimer - dt);
                    return false;
                }

                _distanceAlongPath += _travelDirection * linearSpeed * dt;

                if (_distanceAlongPath >= _travelLength)
                {
                    _distanceAlongPath = _travelLength;
                    _travelDirection = -1;
                    _waitTimer = endpointWaitSeconds;
                }
                else if (_distanceAlongPath <= 0f)
                {
                    _distanceAlongPath = 0f;
                    _travelDirection = 1;
                    _waitTimer = endpointWaitSeconds;
                }

                float t = _distanceAlongPath / _travelLength;
                transform.position = Vector3.Lerp(_startWorldPos, _endWorldPos, t);
                return true;
            }
            else
            {
                if (Mathf.Abs(spinDegreesPerSecond) <= 1e-4f) return false;

                _spinAngleDeg = (_spinAngleDeg + spinDegreesPerSecond * dt) % 360f;

                // Tilted deck spinning around its local up axis: deltaRot contains pitch + roll + yaw,
                // directly stress-testing pure-yaw extraction with zero capsule tilt
                Quaternion tiltRot = Quaternion.Euler(deckTiltDegrees, 0f, 0f);
                Quaternion spinRot = Quaternion.AngleAxis(_spinAngleDeg, Vector3.up);
                transform.rotation = _baseRotation * tiltRot * spinRot;
                return true;
            }
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            if (motionMode != PlatformMotionMode.LinearPingPong) return;

            Vector3 a = Application.isPlaying ? _startWorldPos : transform.position;
            Vector3 b = a + localTravelOffset;
            Gizmos.color = Color.yellow;
            Gizmos.DrawLine(a, b);
            Gizmos.DrawWireSphere(b, 0.25f);
        }
#endif
    }
}
using ParkourController.Core;
using UnityEngine;
#if UNITY_EDITOR || DEVELOPMENT_BUILD
using UnityEngine.InputSystem;
using UnityEngine.Rendering;
#endif

namespace ParkourController.DebugTools
{
    public static class DebugProbeColors
    {
        public static readonly Color Trace1Wall = Color.cyan;                             // Cyan: Trace 1 Wall Ray
        public static readonly Color Trace2Lip = Color.yellow;                            // Yellow: Multi-Inset Trace 2 Lip Rays
        public static readonly Color Trace3Depth = new Color(1f, 0.5f, 0f, 1f);           // Orange: Trace 3 Depth Ray
        public static readonly Color ClearancePass = Color.green;                         // Green: Trace 4 Clearance Pass
        public static readonly Color ClearanceBlocked = Color.red;                        // Red: Trace 4 Clearance Blocked
        public static readonly Color OverheadAndDrop = Color.magenta;                     // Magenta: 3D Overhead Nudge & Drop-to-Hang
        public static readonly Color ShortStepAndGrid = Color.white;                      // White: Short-Step & LedgeHop Grid
        public static readonly Color CornerWrap = new Color(0.2f, 0.55f, 1f, 1f);         // Blue: 90-Degree Corner Probes
        public static readonly Color GroundWalkable = new Color(0.55f, 1f, 0.15f, 1f);    // Lime: Walkable Ground Normal
        public static readonly Color SlopeSteep = new Color(0.86f, 0.08f, 0.24f, 1f);     // Crimson: Steep Slope Normal
    }

    public sealed class ParkourDebugDraw : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private CharacterControllerFacade facade;

        [Header("Display Options")]
        [SerializeField] private bool drawEnabled = true;
        [SerializeField] private bool drawSelfTestProbes = true;

#if UNITY_EDITOR || DEVELOPMENT_BUILD
        private struct LineCmd
        {
            public Vector3 Start;
            public Vector3 End;
            public Color Color;
        }

        private struct CapsuleCmd
        {
            public Vector3 BottomCenter;
            public Vector3 TopCenter;
            public float Radius;
            public Color Color;
        }

        private const int MaxLines = 1024;
        private const int MaxCapsules = 64;
        private const int CircleSegments = 16;

        private static readonly LineCmd[] _lines = new LineCmd[MaxLines];
        private static readonly CapsuleCmd[] _capsules = new CapsuleCmd[MaxCapsules];
        private static int _lineCount;
        private static int _capsuleCount;
        private static int _writeFrame = -1;

        private Material _glMaterial;

        public static bool IsDrawingEnabled { get; private set; } = true;

        private static void EnsureCurrentFrameBuffer()
        {
            int frame = Time.frameCount;
            if (_writeFrame != frame)
            {
                _lineCount = 0;
                _capsuleCount = 0;
                _writeFrame = frame;
            }
        }

        public static void Line(Vector3 start, Vector3 end, Color color)
        {
            if (!IsDrawingEnabled) return;
            EnsureCurrentFrameBuffer();
            if (_lineCount >= MaxLines) return;

            _lines[_lineCount++] = new LineCmd
            {
                Start = start,
                End = end,
                Color = color
            };
        }

        public static void Ray(Vector3 origin, Vector3 direction, float length, Color color)
        {
            Line(origin, origin + direction.normalized * length, color);
        }

        public static void Capsule(Vector3 bottomSphereCenter, Vector3 topSphereCenter, float radius, Color color)
        {
            if (!IsDrawingEnabled) return;
            EnsureCurrentFrameBuffer();
            if (_capsuleCount >= MaxCapsules) return;

            _capsules[_capsuleCount++] = new CapsuleCmd
            {
                BottomCenter = bottomSphereCenter,
                TopCenter = topSphereCenter,
                Radius = radius,
                Color = color
            };
        }

        private void OnEnable()
        {
            IsDrawingEnabled = drawEnabled;
            EnsureGLMaterial();
            RenderPipelineManager.endCameraRendering += OnEndCameraRendering;
        }

        private void OnDisable()
        {
            RenderPipelineManager.endCameraRendering -= OnEndCameraRendering;
            if (_glMaterial != null)
            {
                Destroy(_glMaterial);
                _glMaterial = null;
            }
        }

        private void Update()
        {
            if (Keyboard.current != null && Keyboard.current.f8Key.wasPressedThisFrame)
            {
                drawEnabled = !drawEnabled;
            }

            IsDrawingEnabled = drawEnabled;

            if (drawEnabled && drawSelfTestProbes && facade != null && facade.Controller != null)
            {
                PushBaselinePlayerWireframe();
            }
        }

        private void PushBaselinePlayerWireframe()
        {
            Transform root = facade.transform;
            CharacterController cc = facade.Controller;
            float r = cc.radius;
            float h = cc.height;
            Vector3 basePos = root.position;

            Vector3 p0 = basePos + Vector3.up * r;
            Vector3 p1 = basePos + Vector3.up * Mathf.Max(r, h - r);
            Capsule(p0, p1, r, DebugProbeColors.ClearancePass);

            // Preview Trace 1 height (0.40 m) forward ray & ground normal vector
            Ray(basePos + Vector3.up * 0.40f, root.forward, 1.25f, DebugProbeColors.Trace1Wall);
            Vector3 normal = facade.Context != null ? facade.Context.GroundNormal : Vector3.up;
            Ray(basePos, normal, 0.75f, DebugProbeColors.GroundWalkable);

            if (facade.Context != null && facade.Context.WorldMoveDir.sqrMagnitude > 0.001f)
            {
                Ray(basePos + Vector3.up * 0.95f, facade.Context.WorldMoveDir, 1.5f, DebugProbeColors.Trace2Lip);
            }
        }

        private void EnsureGLMaterial()
        {
            if (_glMaterial != null) return;
            Shader shader = Shader.Find("Hidden/Internal-Colored");
            if (shader == null) return;

            _glMaterial = new Material(shader)
            {
                hideFlags = HideFlags.HideAndDontSave
            };
            _glMaterial.SetInt("_SrcBlend", (int)BlendMode.SrcAlpha);
            _glMaterial.SetInt("_DstBlend", (int)BlendMode.OneMinusSrcAlpha);
            _glMaterial.SetInt("_Cull", (int)CullMode.Off);
            _glMaterial.SetInt("_ZWrite", 0);
        }

        private void OnEndCameraRendering(ScriptableRenderContext ctx, UnityEngine.Camera cam)
        {
            if (!drawEnabled || _glMaterial == null) return;
            if (cam.cameraType != CameraType.Game) return;
            if (Time.frameCount - _writeFrame > 1) return;
            if (_lineCount == 0 && _capsuleCount == 0) return;

            GL.PushMatrix();
            GL.LoadProjectionMatrix(cam.projectionMatrix);
            GL.modelview = cam.worldToCameraMatrix;

            _glMaterial.SetPass(0);
            GL.Begin(GL.LINES);

            for (int i = 0; i < _lineCount; i++)
            {
                LineCmd cmd = _lines[i];
                GL.Color(cmd.Color);
                GL.Vertex(cmd.Start);
                GL.Vertex(cmd.End);
            }

            for (int i = 0; i < _capsuleCount; i++)
            {
                DrawCapsuleGL(_capsules[i]);
            }

            GL.End();
            GL.PopMatrix();
        }

        private void OnDrawGizmos()
        {
            if (!Application.isPlaying || !drawEnabled) return;
            if (Time.frameCount - _writeFrame > 1) return;

            for (int i = 0; i < _lineCount; i++)
            {
                LineCmd cmd = _lines[i];
                Gizmos.color = cmd.Color;
                Gizmos.DrawLine(cmd.Start, cmd.End);
            }

            for (int i = 0; i < _capsuleCount; i++)
            {
                DrawCapsuleGizmo(_capsules[i]);
            }
        }

        private static void DrawCapsuleGL(CapsuleCmd c)
        {
            GL.Color(c.Color);
            DrawRingGL(c.BottomCenter, c.Radius);
            DrawRingGL(c.TopCenter, c.Radius);
            DrawStrutsAndCapsGL(c.BottomCenter, c.TopCenter, c.Radius);
        }

        private static void DrawRingGL(Vector3 center, float radius)
        {
            float step = (Mathf.PI * 2f) / CircleSegments;
            for (int i = 0; i < CircleSegments; i++)
            {
                float a0 = i * step;
                float a1 = (i + 1) * step;
                Vector3 v0 = center + new Vector3(Mathf.Cos(a0) * radius, 0f, Mathf.Sin(a0) * radius);
                Vector3 v1 = center + new Vector3(Mathf.Cos(a1) * radius, 0f, Mathf.Sin(a1) * radius);
                GL.Vertex(v0);
                GL.Vertex(v1);
            }
        }

        private static void DrawStrutsAndCapsGL(Vector3 bottom, Vector3 top, float radius)
        {
            Vector3[] axes = { Vector3.right, Vector3.left, Vector3.forward, Vector3.back };
            for (int i = 0; i < 4; i++)
            {
                Vector3 offset = axes[i] * radius;
                GL.Vertex(bottom + offset);
                GL.Vertex(top + offset);
            }

            DrawHalfArcGL(top, Vector3.right, Vector3.up, radius);
            DrawHalfArcGL(top, Vector3.forward, Vector3.up, radius);
            DrawHalfArcGL(bottom, Vector3.right, Vector3.down, radius);
            DrawHalfArcGL(bottom, Vector3.forward, Vector3.down, radius);
        }

        private static void DrawHalfArcGL(Vector3 center, Vector3 axis, Vector3 upAxis, float radius)
        {
            const int halfSegs = 8;
            float step = Mathf.PI / halfSegs;
            for (int i = 0; i < halfSegs; i++)
            {
                float a0 = i * step;
                float a1 = (i + 1) * step;
                Vector3 v0 = center + (axis * Mathf.Cos(a0) + upAxis * Mathf.Sin(a0)) * radius;
                Vector3 v1 = center + (axis * Mathf.Cos(a1) + upAxis * Mathf.Sin(a1)) * radius;
                GL.Vertex(v0);
                GL.Vertex(v1);
            }
        }

        private static void DrawCapsuleGizmo(CapsuleCmd c)
        {
            Gizmos.color = c.Color;
            DrawRingGizmo(c.BottomCenter, c.Radius);
            DrawRingGizmo(c.TopCenter, c.Radius);

            Vector3 rX = Vector3.right * c.Radius;
            Vector3 rZ = Vector3.forward * c.Radius;
            Gizmos.DrawLine(c.BottomCenter + rX, c.TopCenter + rX);
            Gizmos.DrawLine(c.BottomCenter - rX, c.TopCenter - rX);
            Gizmos.DrawLine(c.BottomCenter + rZ, c.TopCenter + rZ);
            Gizmos.DrawLine(c.BottomCenter - rZ, c.TopCenter - rZ);

            DrawHalfArcGizmo(c.TopCenter, Vector3.right, Vector3.up, c.Radius);
            DrawHalfArcGizmo(c.TopCenter, Vector3.forward, Vector3.up, c.Radius);
            DrawHalfArcGizmo(c.BottomCenter, Vector3.right, Vector3.down, c.Radius);
            DrawHalfArcGizmo(c.BottomCenter, Vector3.forward, Vector3.down, c.Radius);
        }

        private static void DrawRingGizmo(Vector3 center, float radius)
        {
            float step = (Mathf.PI * 2f) / CircleSegments;
            for (int i = 0; i < CircleSegments; i++)
            {
                float a0 = i * step;
                float a1 = (i + 1) * step;
                Vector3 v0 = center + new Vector3(Mathf.Cos(a0) * radius, 0f, Mathf.Sin(a0) * radius);
                Vector3 v1 = center + new Vector3(Mathf.Cos(a1) * radius, 0f, Mathf.Sin(a1) * radius);
                Gizmos.DrawLine(v0, v1);
            }
        }

        private static void DrawHalfArcGizmo(Vector3 center, Vector3 axis, Vector3 upAxis, float radius)
        {
            const int halfSegs = 8;
            float step = Mathf.PI / halfSegs;
            for (int i = 0; i < halfSegs; i++)
            {
                float a0 = i * step;
                float a1 = (i + 1) * step;
                Vector3 v0 = center + (axis * Mathf.Cos(a0) + upAxis * Mathf.Sin(a0)) * radius;
                Vector3 v1 = center + (axis * Mathf.Cos(a1) + upAxis * Mathf.Sin(a1)) * radius;
                Gizmos.DrawLine(v0, v1);
            }
        }
#else
        public static bool IsDrawingEnabled => false;
        public static void Line(Vector3 start, Vector3 end, Color color) { }
        public static void Ray(Vector3 origin, Vector3 direction, float length, Color color) { }
        public static void Capsule(Vector3 bottomSphereCenter, Vector3 topSphereCenter, float radius, Color color) { }
        private void Awake() => enabled = false;
#endif
    }
}
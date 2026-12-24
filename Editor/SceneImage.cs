// Drawn into the Scene view the way Glim does it (z3y, MIT license). See ThirdParty/README.md
using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BakeryGlimPreview
{
    /// <summary>Draws the preview over the Scene view, before post processing.</summary>
    internal static class SceneImage
    {
        const double ResizeDelay = 0.15;
        const float MaxPixels = 4096f * 2160f; // when rendering above the view's own resolution
        const uint ThrottleMs = 4;
        const string ScaleKey = "BakeryGlimPreview.Scale";

        public static float Exposure = 1f;
        public static float Compare; // how much of the view shows the normal scene, from the right
        public static NativeRenderer.Stats Stats;

        static SceneView _view;
        static Texture2D _texture;
        static Material _material;
        static Mesh _quad;
        static Vector2Int _size;
        static Vector2Int _wantedSize;
        static double _wantedSince;
        static Action _onEscape;

        public static float Scale
        {
            get { return Mathf.Clamp(EditorPrefs.GetFloat(ScaleKey, 1f), 0.25f, 2f); }
            set
            {
                if (value != Scale)
                {
                    EditorPrefs.SetFloat(ScaleKey, value);
                }
            }
        }

        /// <summary>More samples give less grain, but take longer to finish.</summary>
        static uint Samples
        {
            get
            {
                switch (PreviewSession.Quality)
                {
                    case Quality.Low: return 512;
                    case Quality.High: return 2048;
                    default: return 1024;
                }
            }
        }

        public static NativeRenderer.ViewSettings Settings(uint bounces)
        {
            return new NativeRenderer.ViewSettings { samples = Samples, bounces = bounces, throttleMs = ThrottleMs };
        }

        public static void Begin(Action onEscape)
        {
            _onEscape = onEscape;
            _size = Vector2Int.zero;
            Stats = new NativeRenderer.Stats();
            SceneView.beforeSceneGui -= Draw;
            SceneView.beforeSceneGui += Draw;
        }

        public static void End()
        {
            SceneView.beforeSceneGui -= Draw;
            foreach (var o in new Object[] { _texture, _material, _quad })
            {
                if (o)
                {
                    Object.DestroyImmediate(o);
                }
            }
            _texture = null;
            _material = null;
            _quad = null;
            _view = null;
            SceneView.RepaintAll();
        }

        /// <summary>Sends the Scene camera and picks up a new image. False if there's no Scene view left.</summary>
        public static bool Update(uint bounces)
        {
            var last = SceneView.lastActiveSceneView;
            if (last && last != _view)
            {
                // follows the Scene view that was used last
                if (_view)
                {
                    _view.Repaint();
                }
                _view = last;
                _size = Vector2Int.zero;
            }
            if (!_view || !_view.camera)
            {
                return false;
            }

            var camera = _view.camera;
            UpdateSize(camera);

            var transform = camera.transform;
            NativeRenderer.Stats stats;
            bool changed = NativeRenderer.Exchange(Settings(bounces), new NativeRenderer.View
            {
                position = transform.position,
                forward = transform.forward,
                up = transform.up,
                fieldOfView = camera.fieldOfView,
                orthographicSize = camera.orthographic ? camera.orthographicSize : 0f,
            }, (uint)_size.x, (uint)_size.y, out stats, CopyFrame);

            Stats = stats;
            if (changed)
            {
                _view.Repaint();
            }
            return true;
        }

        static void UpdateSize(Camera camera)
        {
            float scale = Scale;
            if (scale > 1f)
            {
                float pixels = Mathf.Max(1f, (float)camera.pixelWidth * camera.pixelHeight);
                scale = Mathf.Clamp(Mathf.Sqrt(MaxPixels / pixels), 1f, scale);
            }
            var wanted = new Vector2Int(
                Mathf.Max(1, Mathf.RoundToInt(camera.pixelWidth * scale)),
                Mathf.Max(1, Mathf.RoundToInt(camera.pixelHeight * scale)));

            double time = EditorApplication.timeSinceStartup;
            if (wanted != _wantedSize)
            {
                _wantedSize = wanted;
                _wantedSince = time;
            }

            // wait until the window edge is let go, a new size starts the image over
            if (_size == Vector2Int.zero || (_wantedSize != _size && time - _wantedSince > ResizeDelay))
            {
                _size = _wantedSize;
            }
        }

        static void CopyFrame(NativeRenderer.Frame frame)
        {
            int width = (int)frame.width;
            int height = (int)frame.height;
            if (_texture && (_texture.width != width || _texture.height != height))
            {
                Object.DestroyImmediate(_texture);
            }
            if (!_texture)
            {
                _texture = new Texture2D(width, height, TextureFormat.RGBAHalf, false, true);
                _texture.hideFlags = HideFlags.HideAndDontSave;
                _texture.wrapMode = TextureWrapMode.Clamp;
            }
            _texture.LoadRawTextureData(frame.pixels, width * height * 8);
            _texture.Apply(false, false);
        }

        public static bool HasImage
        {
            get { return _texture; }
        }

        /// <summary>The current image as a PNG, with the exposure applied.</summary>
        public static byte[] ToPng()
        {
            var colors = _texture.GetPixels();
            int width = _texture.width;
            int height = _texture.height;
            var pixels = new Color32[colors.Length];
            for (int y = 0; y < height; y++)
            {
                for (int x = 0; x < width; x++)
                {
                    // the first row is the top of the image, but PNGs are written from the last one
                    var c = colors[(height - 1 - y) * width + x];
                    pixels[y * width + x] = new Color32(ToByte(c.r), ToByte(c.g), ToByte(c.b), 255);
                }
            }

            var picture = new Texture2D(width, height, TextureFormat.RGB24, false);
            try
            {
                picture.SetPixels32(pixels);
                return picture.EncodeToPNG();
            }
            finally
            {
                Object.DestroyImmediate(picture);
            }
        }

        static byte ToByte(float linear)
        {
            float value = float.IsNaN(linear) ? 0f : Mathf.Clamp01(linear * Exposure);
            return (byte)Mathf.RoundToInt(Mathf.LinearToGammaSpace(value) * 255f);
        }

        static void Draw(SceneView view)
        {
            if (view != _view)
            {
                return;
            }

            var e = Event.current;
            if (e.type == EventType.KeyDown && e.keyCode == KeyCode.Escape)
            {
                e.Use();
                _onEscape();
                return;
            }
            if (e.type != EventType.Repaint || !_texture || !CreateResources())
            {
                return;
            }

            // Built-in: after the opaques but before post processing's ambient occlusion, writing depth so
            // the skybox and transparents don't draw over it. URP: on top of everything.
            bool builtIn = GraphicsSettings.currentRenderPipeline == null;
            _material.mainTexture = _texture;
            _material.renderQueue = (int)(builtIn ? RenderQueue.GeometryLast : RenderQueue.Overlay);
            _material.SetFloat("_ZWrite", builtIn ? 1f : 0f);
            _material.SetFloat("_Exposure", Exposure);
            _material.SetFloat("_Split", 1f - Compare);
            Graphics.DrawMesh(_quad, Matrix4x4.identity, _material, 0, view.camera, 0, null, false, false, false);
        }

        static bool CreateResources()
        {
            if (!_material)
            {
                var shader = Shader.Find("Hidden/BakeryGlimPreview/SceneImage");
                if (!shader)
                {
                    return false;
                }
                _material = new Material(shader);
                _material.hideFlags = HideFlags.HideAndDontSave;
            }
            if (!_quad)
            {
                // already in clip space, so it covers the whole view and must never be culled
                _quad = new Mesh();
                _quad.hideFlags = HideFlags.HideAndDontSave;
                _quad.vertices = new[]
                {
                    new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f)
                };
                _quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
                _quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e7f);
            }
            return true;
        }
    }
}

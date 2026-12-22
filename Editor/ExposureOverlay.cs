using Glim;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace BakeryGlimPreview
{
    /// <summary>Brightens or darkens the preview image. Draws nothing at the default of 1.</summary>
    internal static class ExposureOverlay
    {
        const string ShaderPath = "Packages/com.community.bakery-glim-preview/Editor/Exposure.shader";

        public static float Value = 1f;

        static Material _material;
        static Mesh _quad;

        public static void Enable()
        {
            SceneView.beforeSceneGui -= Draw;
            SceneView.beforeSceneGui += Draw;
        }

        public static void Disable()
        {
            SceneView.beforeSceneGui -= Draw;
            if (_material)
            {
                Object.DestroyImmediate(_material);
            }
            if (_quad)
            {
                Object.DestroyImmediate(_quad);
            }
            _material = null;
            _quad = null;
        }

        static void Draw(SceneView view)
        {
            if (Event.current.type != EventType.Repaint || view != ScenePreview.Target || Mathf.Approximately(Value, 1f))
            {
                return;
            }

            if (!_material)
            {
                var shader = AssetDatabase.LoadAssetAtPath<Shader>(ShaderPath);
                if (!shader)
                {
                    return;
                }
                _material = new Material(shader);
                _material.hideFlags = HideFlags.HideAndDontSave;
            }

            if (!_quad)
            {
                _quad = new Mesh();
                _quad.hideFlags = HideFlags.HideAndDontSave;
                _quad.vertices = new[]
                {
                    new Vector3(-1f, -1f, 0f), new Vector3(1f, -1f, 0f), new Vector3(1f, 1f, 0f), new Vector3(-1f, 1f, 0f)
                };
                _quad.triangles = new[] { 0, 2, 1, 0, 3, 2 };
                _quad.bounds = new Bounds(Vector3.zero, Vector3.one * 1e7f);
            }

            // one queue after Glim's own image
            bool builtIn = GraphicsSettings.currentRenderPipeline == null;
            _material.renderQueue = 1 + (int)(builtIn ? RenderQueue.GeometryLast : RenderQueue.Overlay);
            _material.SetFloat("_Exposure", Value);
            Graphics.DrawMesh(_quad, Matrix4x4.identity, _material, 0, view.camera, 0, null, false, false, false);
        }
    }
}

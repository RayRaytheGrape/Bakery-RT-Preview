// Draws materials through their META pass the way Glim does (z3y, MIT license). See ThirdParty/README.md
using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using UnityEngine.Rendering;
using Object = UnityEngine.Object;

namespace BakeryGlimPreview
{
    /// <summary>
    /// Reads the color and emission of materials into atlas pages. Puts back the global shader values and
    /// editor state it needs, because Bakery captures materials through the same META pass.
    /// </summary>
    internal sealed class MaterialCapture : IDisposable
    {
        // one texel in every direction first, so tile edges are filled, then the exact position on top
        static readonly Vector2[] Offsets =
        {
            new Vector2(-1f, -1f), new Vector2(1f, -1f), new Vector2(-1f, 1f), new Vector2(1f, 1f),
            new Vector2(-1f, 0f), new Vector2(1f, 0f), new Vector2(0f, -1f), new Vector2(0f, 1f),
            new Vector2(0f, 0f)
        };

        static readonly Vector2[] EmissionOffsets = FineOffsets();

        static readonly string[] Vectors = { "unity_MetaVertexControl", "unity_MetaFragmentControl", "unity_LightmapST" };
        static readonly string[] Floats =
        {
            "unity_OneOverOutputBoost", "unity_MaxOutputValue", "unity_UseLinearSpace", "unity_VisualizationMode"
        };

        readonly Vector4[] _vectors = new Vector4[Vectors.Length];
        readonly float[] _floats = new float[Floats.Length];
        readonly bool _asyncCompilation = ShaderUtil.allowAsyncCompilation;
        readonly RenderTexture _active = RenderTexture.active;
        Material _terrainMaterial;
        Mesh _quad;
        byte[] _black;

        static readonly Color PlainWhite = new Color(0.8f, 0.8f, 0.8f, 1f);

        public MaterialCapture()
        {
            for (int i = 0; i < Vectors.Length; i++)
            {
                _vectors[i] = Shader.GetGlobalVector(Vectors[i]);
            }
            for (int i = 0; i < Floats.Length; i++)
            {
                _floats[i] = Shader.GetGlobalFloat(Floats[i]);
            }

            // otherwise a shader that's still compiling would be captured as a placeholder
            ShaderUtil.allowAsyncCompilation = false;
        }

        public void Dispose()
        {
            for (int i = 0; i < Vectors.Length; i++)
            {
                Shader.SetGlobalVector(Vectors[i], _vectors[i]);
            }
            for (int i = 0; i < Floats.Length; i++)
            {
                Shader.SetGlobalFloat(Floats[i], _floats[i]);
            }
            ShaderUtil.allowAsyncCompilation = _asyncCompilation;
            RenderTexture.active = _active;

            if (_terrainMaterial)
            {
                Object.DestroyImmediate(_terrainMaterial);
            }
            if (_quad)
            {
                Object.DestroyImmediate(_quad);
            }
        }

        /// <summary>
        /// Adds steps smaller than a texel, or a glowing strip that's thinner than one could slip between
        /// the pixels and give no light at all.
        /// </summary>
        static Vector2[] FineOffsets()
        {
            var offsets = new List<Vector2>(Offsets);
            offsets.RemoveAt(offsets.Count - 1);
            for (int i = 4; i > 0; i--)
            {
                float step = i / 8f;
                offsets.Add(new Vector2(-step, 0f));
                offsets.Add(new Vector2(step, 0f));
                offsets.Add(new Vector2(0f, -step));
                offsets.Add(new Vector2(0f, step));
            }
            offsets.Add(Vector2.zero);
            return offsets.ToArray();
        }

        /// <summary>Bakery's own rule for which materials light the scene.</summary>
        public static bool IsEmissive(Material material)
        {
            return (material.globalIlluminationFlags & MaterialGlobalIlluminationFlags.BakedEmissive) != 0;
        }

        /// <summary>The pass lightmappers read materials with, or -1. Some shaders leave it without a name.</summary>
        public static int MetaPass(Material material)
        {
            int pass = material.FindPass("META");
            for (int i = 0; pass < 0 && material.shader && i < material.passCount; i++)
            {
                if (string.Equals(material.shader.FindPassTagValue(i, LightMode).name, "Meta", StringComparison.OrdinalIgnoreCase))
                {
                    pass = i;
                }
            }
            return pass;
        }

        static readonly ShaderTagId LightMode = new ShaderTagId("LightMode");

        public AtlasPage Capture(List<SceneExport.Item> items, int size, Parts show)
        {
            // Light Meshes are lights, so they count as those and keep their own color
            bool textures = (show & Parts.Textures) != 0;
            var colored = textures ? items : items.FindAll(item => item.lightMesh);
            var glowing = items.FindAll(item => (show & (item.lightMesh ? Parts.Lights : Parts.GlowingMaterials)) != 0);
            bool emissive = glowing.Exists(item => Array.Exists(item.captured, m => m && IsEmissive(m)));
            return new AtlasPage
            {
                size = size,
                albedo = Draw(size, false, textures ? Color.gray : PlainWhite, cmd => DrawItems(cmd, colored, size, false)),
                emission = emissive ? Draw(size, true, Color.black, cmd => DrawItems(cmd, glowing, size, true)) : Black(size),
            };
        }

        /// <summary>Emission for pages where nothing glows. They all share one, because it's big.</summary>
        byte[] Black(int size)
        {
            if (_black == null || _black.Length != size * size * 4)
            {
                _black = new byte[size * size * 4];
            }
            return _black;
        }

        static byte[] Draw(int size, bool emission, Color background, Action<CommandBuffer> draw)
        {
            var target = new RenderTexture(new RenderTextureDescriptor
            {
                width = size,
                height = size,
                volumeDepth = 1,
                msaaSamples = 1,
                mipCount = 1,
                dimension = TextureDimension.Tex2D,
                colorFormat = emission ? RenderTextureFormat.RGB111110Float : RenderTextureFormat.ARGB32,
                sRGB = false,
            });
            target.filterMode = FilterMode.Point;
            try
            {
                using (var cmd = new CommandBuffer())
                {
                    cmd.SetRenderTarget(target);
                    cmd.ClearRenderTarget(true, true, background);
                    draw(cmd);
                    Graphics.ExecuteCommandBuffer(cmd);
                }

                var request = AsyncGPUReadback.Request(target, 0,
                    emission ? GraphicsFormat.B10G11R11_UFloatPack32 : GraphicsFormat.R8G8B8A8_UNorm);
                request.WaitForCompletion();
                if (request.hasError)
                {
                    throw new PreviewException("The materials couldn't be read back from the graphics card.");
                }
                return request.GetData<byte>().ToArray();
            }
            finally
            {
                RenderTexture.active = null;
                Object.DestroyImmediate(target);
            }
        }

        static void DrawItems(CommandBuffer cmd, List<SceneExport.Item> items, int size, bool emission)
        {
            cmd.SetViewProjectionMatrices(
                Matrix4x4.LookAt(new Vector3(0f, 0f, -10f), Vector3.zero, Vector3.up),
                Matrix4x4.Ortho(0f, 1f, 0f, 1f, 0.01f, 100f));
            cmd.SetGlobalVector("unity_MetaVertexControl", new Vector4(1f, 0f, 0f, 0f));
            cmd.SetGlobalVector("unity_MetaFragmentControl", emission ? new Vector4(0f, 1f, 0f, 0f) : new Vector4(1f, 0f, 0f, 0f));
            cmd.SetGlobalFloat("unity_OneOverOutputBoost", 1f);
            cmd.SetGlobalFloat("unity_MaxOutputValue", emission ? 100f : 1f);
            cmd.SetGlobalFloat("unity_UseLinearSpace", 1f);
            cmd.SetGlobalFloat("unity_VisualizationMode", -1f);

            foreach (var item in items)
            {
                var passes = new int[Mathf.Min(item.captured.Length, item.mesh.subMeshCount)];
                bool any = false;
                for (int i = 0; i < passes.Length; i++)
                {
                    var material = item.captured[i];
                    bool skip = !material || (emission && !IsEmissive(material));
                    passes[i] = skip ? -1 : MetaPass(material);
                    any |= passes[i] >= 0;
                }
                if (!any)
                {
                    continue;
                }

                var block = new MaterialPropertyBlock();
                item.renderer.GetPropertyBlock(block);

                var st = item.atlasST;
                if (!SystemInfo.graphicsUVStartsAtTop)
                {
                    st.y = -st.y;
                    st.w = 1f - st.w;
                }

                foreach (var offset in emission ? EmissionOffsets : Offsets)
                {
                    cmd.SetGlobalVector("unity_LightmapST", new Vector4(st.x, st.y, st.z + offset.x / size, st.w + offset.y / size));
                    for (int i = 0; i < passes.Length; i++)
                    {
                        if (passes[i] >= 0)
                        {
                            cmd.DrawMesh(item.mesh, item.matrix, item.captured[i], i, passes[i], block);
                        }
                    }
                }
            }
        }

        public AtlasPage CaptureTerrain(TerrainData data, int size, bool plain)
        {
            if (!_terrainMaterial)
            {
                var shader = Shader.Find("Hidden/BakeryGlimPreview/TerrainMeta");
                if (!shader)
                {
                    throw new PreviewException("A shader is missing from this package. Try installing it again.");
                }
                _terrainMaterial = new Material(shader);
                _quad = new Mesh();
                _quad.vertices = new[] { new Vector3(0f, 0f, 0f), new Vector3(1f, 0f, 0f), new Vector3(0f, 1f, 0f), new Vector3(1f, 1f, 0f) };
                _quad.uv = new[] { new Vector2(0f, 0f), new Vector2(1f, 0f), new Vector2(0f, 1f), new Vector2(1f, 1f) };
                _quad.triangles = new[] { 0, 2, 1, 1, 2, 3 };
            }

            return new AtlasPage
            {
                size = size,
                albedo = plain
                    ? Draw(size, false, PlainWhite, delegate { })
                    : Draw(size, false, Color.gray, cmd => DrawTerrain(cmd, data)),
                emission = Black(size),
            };
        }

        void DrawTerrain(CommandBuffer cmd, TerrainData data)
        {
            var layers = data.terrainLayers;
            bool cleared = false;
            for (int i = 0; i < layers.Length; i++)
            {
                var layer = layers[i];
                if (!layer || !layer.diffuseTexture || i / 4 >= data.alphamapTextureCount)
                {
                    continue;
                }
                if (!cleared)
                {
                    cmd.ClearRenderTarget(true, true, Color.black); // the layers are added together
                    cleared = true;
                }

                float tileX = Mathf.Max(layer.tileSize.x, 0.001f);
                float tileY = Mathf.Max(layer.tileSize.y, 0.001f);
                var block = new MaterialPropertyBlock();
                block.SetTexture("_MainTex", layer.diffuseTexture);
                block.SetVector("_MainTex_ST", new Vector4(data.size.x / tileX, data.size.z / tileY, layer.tileOffset.x / tileX, layer.tileOffset.y / tileY));
                block.SetTexture("_Splat", data.GetAlphamapTexture(i / 4));
                block.SetInt("_SplatChannel", i % 4);
                cmd.DrawMesh(_quad, Matrix4x4.identity, _terrainMaterial, 0, 0, block);
            }
        }

        /// <summary>The pixels of any texture as linear floats, also if it isn't readable.</summary>
        public static Color[] ReadLinear(Texture texture)
        {
            var copy = Read(texture, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear, TextureFormat.RGBAFloat);
            var pixels = copy.GetPixels();
            Object.DestroyImmediate(copy);
            return pixels;
        }

        public static CookieTexture ReadCookie(Texture2D texture)
        {
            var copy = Read(texture, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, TextureFormat.RGBA32);
            var cookie = new CookieTexture { pixels = copy.GetPixels32(), width = texture.width, height = texture.height };
            Object.DestroyImmediate(copy);
            return cookie;
        }

        static Texture2D Read(Texture texture, RenderTextureFormat format, RenderTextureReadWrite readWrite, TextureFormat readFormat)
        {
            var previous = RenderTexture.active;
            var target = RenderTexture.GetTemporary(texture.width, texture.height, 0, format, readWrite);
            try
            {
                Graphics.Blit(texture, target);
                RenderTexture.active = target;
                var copy = new Texture2D(texture.width, texture.height, readFormat, false, readWrite == RenderTextureReadWrite.Linear);
                copy.ReadPixels(new Rect(0, 0, texture.width, texture.height), 0, 0);
                return copy;
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
            }
        }
    }
}

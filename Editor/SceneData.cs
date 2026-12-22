using System.Collections.Generic;
using UnityEngine;

namespace BakeryGlimPreview
{
    /// <summary>A copy of everything the renderer needs. Nothing in here points back into the scene.</summary>
    internal sealed class SceneData
    {
        public readonly List<AtlasPage> pages = new List<AtlasPage>();
        public readonly List<MeshData> meshes = new List<MeshData>();
        public readonly List<AlphaTexture> alphas = new List<AlphaTexture>();
        public readonly List<CookieTexture> cookies = new List<CookieTexture>();
        public List<NativeRenderer.LightData> lights;
        public Color[] sky;
        public int skySize;
        public bool unityFalloff;
        public float emissiveBoost = 1f;
    }

    /// <summary>Material colors for part of the scene, addressed by <see cref="MeshData.atlasUVs"/>.</summary>
    internal sealed class AtlasPage
    {
        public int size;
        public byte[] albedo; // RGBA8, linear
        public byte[] emission; // B10G11R11 float
    }

    internal sealed class MeshData
    {
        public Vector3[] vertices;
        public Vector3[] normals;
        public Vector2[] atlasUVs;
        public Vector2[] mainUVs;
        public Vector4[] tangents;
        public int[] indices;
        public int page;
        public bool backfaceGI;
        public bool emissive;
        public bool transparent;
        public bool noShadows;
        public int alphaIndex = -1;
        public bool alphaWrap;
        public float cutoff = 0.5f;
        public bool alphaBlend;
        public float alphaIntensity = 1f;
    }

    internal sealed class AlphaTexture
    {
        public byte[] pixels;
        public int width;
        public int height;
    }

    internal sealed class CookieTexture
    {
        public Color32[] pixels;
        public int width;
        public int height;
    }
}

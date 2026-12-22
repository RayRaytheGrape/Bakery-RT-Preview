using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

namespace BakeryGlimPreview
{
    /// <summary>Turns the Bakery Sky Light into the six cube faces the renderer uses as its sky.</summary>
    internal static class SkyReader
    {
        const int PlainSize = 32;
        const int CubemapSize = 256;

        public static void Read(List<MonoBehaviour> bakeryLights, SceneData result)
        {
            MonoBehaviour source = null;
            foreach (var light in bakeryLights)
            {
                if (BakeryReader.Kind(light) != BakeryReader.Sky)
                {
                    continue;
                }
                if (source)
                {
                    BakeryReader.Note("Only the first Bakery Sky Light is previewed.");
                    break;
                }
                source = light;
            }

            // Bakery adds no sky lighting without a Sky Light
            var radiance = Color.black;
            if (source)
            {
                radiance = BakeryReader.Color(source, "color").linear * BakeryReader.Float(source, "intensity", 1f);
            }
            radiance.a = 1f;

            bool upperHalf = source && BakeryReader.Bool(source, "hemispherical", false);
            var cubemap = source ? BakeryReader.Texture(source, "cubemap") as Cubemap : null;
            var shader = cubemap ? Shader.Find("Hidden/BakeryGlimPreview/SkyCube") : null;
            if (shader)
            {
                result.skySize = CubemapSize;
                result.sky = ReadCubemap(cubemap, shader, radiance, source.transform, upperHalf);
                return;
            }

            result.skySize = PlainSize;
            result.sky = Plain(PlainSize, radiance, upperHalf);
        }

        static Color[] Plain(int size, Color radiance, bool upperHalfOnly)
        {
            var pixels = new Color[size * size * 6];
            for (int i = 0; i < pixels.Length; i++)
            {
                int face = i / (size * size);
                int row = i / size % size;
                // faces are +X -X +Y -Y +Z -Z, and the first row of the side faces is the top
                bool below = face == 3 || (face != 2 && row >= size / 2);
                pixels[i] = upperHalfOnly && below ? Color.black : radiance;
            }
            return pixels;
        }

        static Color[] ReadCubemap(Cubemap cubemap, Shader shader, Color radiance, Transform rotation, bool upperHalfOnly)
        {
            const int size = CubemapSize;
            var pixels = new Color[size * size * 6];
            var previous = RenderTexture.active;
            var material = new Material(shader);
            var target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var readable = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            try
            {
                material.SetTexture("_Cube", cubemap);
                material.SetVector("_Radiance", new Vector4(radiance.r, radiance.g, radiance.b, 1f));
                material.SetFloat("_UpperHalf", upperHalfOnly ? 1f : 0f);
                // turning the Sky Light turns the cubemap with it
                material.SetVector("_AxisX", rotation.right);
                material.SetVector("_AxisY", rotation.up);
                material.SetVector("_AxisZ", rotation.forward);
                for (int face = 0; face < 6; face++)
                {
                    material.SetFloat("_Face", face);
                    Graphics.Blit(null, target, material);
                    RenderTexture.active = target;
                    readable.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                    readable.GetPixels().CopyTo(pixels, face * size * size);
                }
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(readable);
                Object.DestroyImmediate(material);
            }
            return pixels;
        }
    }
}

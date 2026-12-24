using System;
using System.Globalization;
using System.IO;
using UnityEditor;
using UnityEngine;
using UnityEngine.Experimental.Rendering;
using Object = UnityEngine.Object;

namespace BakeryGlimPreview
{
    /// <summary>
    /// The pattern of a cubemap or IES point light, folded into one square texture that covers every direction.
    /// The light's forward axis is in the middle of the texture.
    /// </summary>
    internal sealed class LightMask
    {
        const int IesSize = 256;
        const int MaxCubemapSize = 1024;

        public CookieTexture texture;
        public float peak = 1f; // what a full white pixel stands for

        public static LightMask FromCookie(Texture2D cookie)
        {
            return new LightMask { texture = MaterialCapture.ReadCookie(cookie) };
        }

        public static LightMask FromCubemap(Cubemap cubemap)
        {
            var shader = Shader.Find("Hidden/BakeryGlimPreview/LightCube");
            if (!shader)
            {
                throw new PreviewException("A shader is missing from this package. Try installing it again.");
            }

            int size = Mathf.Clamp(cubemap.width * 2, 64, MaxCubemapSize);
            var previous = RenderTexture.active;
            var material = new Material(shader);
            var target = RenderTexture.GetTemporary(size, size, 0, RenderTextureFormat.ARGBFloat, RenderTextureReadWrite.Linear);
            var readable = new Texture2D(size, size, TextureFormat.RGBAFloat, false, true);
            Color[] colors;
            try
            {
                material.SetTexture("_Cube", cubemap);
                Graphics.Blit(null, target, material);
                RenderTexture.active = target;
                readable.ReadPixels(new Rect(0, 0, size, size), 0, 0);
                colors = readable.GetPixels();
            }
            finally
            {
                RenderTexture.active = previous;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(readable);
                Object.DestroyImmediate(material);
            }

            // use the values as they're stored in the file, the same as for flat cookies
            if (QualitySettings.activeColorSpace == ColorSpace.Linear && GraphicsFormatUtility.IsSRGBFormat(cubemap.graphicsFormat))
            {
                for (int i = 0; i < colors.Length; i++)
                {
                    colors[i] = colors[i].gamma;
                }
            }

            // the renderer can't store anything above 1, so HDR cubemaps are scaled down and the light up
            float peak = 1f;
            foreach (var color in colors)
            {
                peak = Mathf.Max(peak, color.maxColorComponent);
            }
            var pixels = new Color32[colors.Length];
            for (int i = 0; i < pixels.Length; i++)
            {
                pixels[i] = new Color32(ToByte(colors[i].r / peak), ToByte(colors[i].g / peak), ToByte(colors[i].b / peak), 255);
            }
            return new LightMask { texture = new CookieTexture { pixels = pixels, width = size, height = size }, peak = peak };
        }

        /// <summary>Reads an IES file, with the way it points (0 degrees) as forward. The brightest direction becomes 1.</summary>
        public static LightMask FromIes(Object file)
        {
            var profile = IesProfile.Parse(File.ReadAllText(AssetDatabase.GetAssetPath(file)));
            var pixels = new Color32[IesSize * IesSize];
            for (int i = 0; i < pixels.Length; i++)
            {
                var direction = Direction((i % IesSize + 0.5f) / IesSize, (i / IesSize + 0.5f) / IesSize);
                float vertical = Mathf.Acos(Mathf.Clamp(direction.z, -1f, 1f)) * Mathf.Rad2Deg;
                float horizontal = Mathf.Atan2(direction.x, direction.y) * Mathf.Rad2Deg;
                byte value = ToByte(profile.Sample(vertical, horizontal < 0f ? horizontal + 360f : horizontal));
                pixels[i] = new Color32(value, value, value, 255);
            }
            return new LightMask { texture = new CookieTexture { pixels = pixels, width = IesSize, height = IesSize } };
        }

        /// <summary>The direction a pixel stands for, relative to the light. LightCube.shader does the same.</summary>
        static Vector3 Direction(float u, float v)
        {
            float x = u * 2f - 1f;
            float y = v * 2f - 1f;
            float z = 1f - Mathf.Abs(x) - Mathf.Abs(y);
            float fold = Mathf.Max(-z, 0f);
            x += x >= 0f ? -fold : fold;
            y += y >= 0f ? -fold : fold;
            return new Vector3(-x, y, z).normalized; // the renderer looks at it from the other side
        }

        static byte ToByte(float value)
        {
            return (byte)Mathf.RoundToInt(Mathf.Clamp01(value) * 255f);
        }
    }

    /// <summary>The measurements in an IES (LM-63) file.</summary>
    internal sealed class IesProfile
    {
        const int MaxValues = 4000000;

        float[] _vertical;
        float[] _horizontal;
        float[] _candela; // all vertical angles of the first horizontal angle, then of the next one
        float _peak;

        public static IesProfile Parse(string text)
        {
            int tilt = text.IndexOf("TILT=", StringComparison.Ordinal);
            int start = tilt < 0 ? -1 : text.IndexOf('\n', tilt);
            if (start < 0)
            {
                throw new FormatException("not an IES file");
            }
            bool tiltIncluded = text.Substring(tilt + 5, start - tilt - 5).Trim() == "INCLUDE";
            var numbers = text.Substring(start).Split(new[] { ' ', '\t', '\r', '\n', ',' }, StringSplitOptions.RemoveEmptyEntries);
            int next = 0;
            if (tiltIncluded)
            {
                next = 1; // lamp position, then pairs of angles and factors
                next += 1 + 2 * Count(numbers, next);
            }

            // lamps, lumens, multiplier, vertical, horizontal, type, units, width, length, height, ballast, ballast lamp, watts
            int verticals = Count(numbers, next + 3);
            int horizontals = Count(numbers, next + 4);
            if (Number(numbers, next + 5) != 1f)
            {
                throw new FormatException("only type C files are supported");
            }
            if ((long)verticals * horizontals > MaxValues)
            {
                throw new FormatException("too many angles");
            }
            next += 13;

            var profile = new IesProfile
            {
                _vertical = Read(numbers, ref next, verticals),
                _horizontal = Read(numbers, ref next, horizontals),
                _candela = Read(numbers, ref next, verticals * horizontals),
            };
            foreach (float value in profile._candela)
            {
                profile._peak = Mathf.Max(profile._peak, value);
            }
            if (!(profile._peak > 0f) || float.IsInfinity(profile._peak))
            {
                throw new FormatException("it gives no light");
            }
            return profile;
        }

        /// <summary>How bright a direction is compared to the brightest one. Angles are in degrees.</summary>
        public float Sample(float vertical, float horizontal)
        {
            if (vertical < _vertical[0] - 0.01f || vertical > _vertical[_vertical.Length - 1] + 0.01f)
            {
                return 0f;
            }

            // files leave out the sides that mirror another one
            float first = _horizontal[0];
            float last = _horizontal[_horizontal.Length - 1];
            if (first >= 90f && last <= 270f)
            {
                horizontal = horizontal < 90f ? 180f - horizontal : horizontal > 270f ? 540f - horizontal : horizontal;
            }
            else if (last <= 180f)
            {
                horizontal = horizontal > 180f ? 360f - horizontal : horizontal;
                if (last <= 90f && horizontal > 90f)
                {
                    horizontal = 180f - horizontal;
                }
            }

            int h0, h1, v0, v1;
            float h = Find(_horizontal, horizontal, out h0, out h1);
            float v = Find(_vertical, vertical, out v0, out v1);
            float a = Mathf.Lerp(Candela(h0, v0), Candela(h0, v1), v);
            float b = Mathf.Lerp(Candela(h1, v0), Candela(h1, v1), v);
            return Mathf.Lerp(a, b, h) / _peak;
        }

        float Candela(int horizontal, int vertical)
        {
            return _candela[horizontal * _vertical.Length + vertical];
        }

        static float Find(float[] angles, float angle, out int low, out int high)
        {
            high = 0;
            while (high < angles.Length - 1 && angles[high] < angle)
            {
                high++;
            }
            low = Mathf.Max(high - 1, 0);
            float width = angles[high] - angles[low];
            return width > 0f ? Mathf.Clamp01((angle - angles[low]) / width) : 0f;
        }

        static float[] Read(string[] numbers, ref int next, int count)
        {
            var result = new float[count];
            for (int i = 0; i < count; i++)
            {
                result[i] = Number(numbers, next++);
            }
            return result;
        }

        static int Count(string[] numbers, int index)
        {
            float value = Number(numbers, index);
            if (!(value >= 1f && value <= MaxValues))
            {
                throw new FormatException("wrong number of angles");
            }
            return (int)value;
        }

        static float Number(string[] numbers, int index)
        {
            float value;
            if (index >= numbers.Length || !float.TryParse(numbers[index], NumberStyles.Float, CultureInfo.InvariantCulture, out value))
            {
                throw new FormatException("the file is damaged or cut short");
            }
            return value;
        }
    }
}

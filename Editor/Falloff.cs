using System.Collections.Generic;
using UnityEngine;

namespace BakeryGlimPreview
{
    /// <summary>
    /// Bakery's physical falloff is 1 / (distance^2 + size^2), faded out near the range. The renderer doesn't
    /// have that one, but adding up a few of its Unity style lights with different ranges gets close to it.
    /// </summary>
    internal static class Falloff
    {
        const int Samples = 32;
        const int Passes = 60;

        static readonly Dictionary<Vector3, Vector2[]> Cache = new Dictionary<Vector3, Vector2[]>();

        /// <summary>The range (x) and brightness (y) of each light to add up. Takes 3 or 4 lights, 4 is closer.</summary>
        public static Vector2[] Fit(float size, float range, int lights)
        {
            range = Mathf.Max(range, 0.01f);
            size = Mathf.Clamp(size, range * 0.005f, range * 10f);

            var key = new Vector3(size, range, lights);
            Vector2[] result;
            if (!Cache.TryGetValue(key, out result))
            {
                if (Cache.Count > 500)
                {
                    Cache.Clear(); // dragging a slider adds a lot of these
                }
                result = Solve(size, range, lights);
                Cache.Add(key, result);
            }
            return result;
        }

        static Vector2[] Solve(float size, float range, int lights)
        {
            float first = Mathf.Min(size * 4f, range * 0.4f);
            float middle = Mathf.Sqrt(first * range);
            var ranges = lights == 3
                ? new[] { first, middle, range }
                : new[] { first, middle, range * 0.8f, range };
            lights = ranges.Length;
            var weights = new float[lights];

            // how much each light adds at a few distances, relative to what it should add up to
            var amounts = new float[Samples, lights];
            float nearest = Mathf.Min(size * 0.2f, range * 0.1f);
            for (int i = 0; i < Samples; i++)
            {
                float distance = nearest * Mathf.Pow(range * 0.9f / nearest, i / (Samples - 1f));
                float wanted = Bakery(distance, size, range);
                for (int k = 0; k < lights; k++)
                {
                    amounts[i, k] = Unity(distance, ranges[k]) / wanted;
                }
            }

            // least squares, never going below zero because a light can't take light away
            for (int pass = 0; pass < Passes; pass++)
            {
                for (int k = 0; k < lights; k++)
                {
                    float missing = 0f;
                    float total = 0f;
                    for (int i = 0; i < Samples; i++)
                    {
                        float sum = 0f;
                        for (int j = 0; j < lights; j++)
                        {
                            sum += amounts[i, j] * weights[j];
                        }
                        missing += amounts[i, k] * (1f - sum);
                        total += amounts[i, k] * amounts[i, k];
                    }
                    weights[k] = Mathf.Max(0f, weights[k] + missing / total);
                }
            }

            var result = new Vector2[lights];
            for (int k = 0; k < lights; k++)
            {
                result[k] = new Vector2(ranges[k], weights[k]);
            }
            return result;
        }

        public static float Bakery(float distance, float size, float range)
        {
            float x = distance / range;
            float fade = Mathf.Clamp01(1f - x * x * x * x);
            return fade * fade / (distance * distance + size * size);
        }

        /// <summary>The renderer's version of Unity's built-in falloff.</summary>
        public static float Unity(float distance, float range)
        {
            float x = distance * distance / (range * range);
            float fade = Mathf.Clamp01((1f - x) / 0.36f);
            return fade / (1f + 25f * x);
        }
    }
}

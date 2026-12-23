using UnityEngine;

namespace BakeryGlimPreview
{
    public enum Quality { Low, Medium, High }

    /// <summary>How much graphics memory textures may use in the preview, and how sharp they get at most.</summary>
    internal struct AtlasBudget
    {
        const int PageMegabytes = 128; // color and emission of a 4096 page

        public int pageSize;
        public int maxPages;
        public float texelsPerUnit;

        public static AtlasBudget For(Quality quality, int graphicsMemoryMegabytes)
        {
            var low = new AtlasBudget { pageSize = 2048, maxPages = 8, texelsPerUnit = 64f };

            // never more than an eighth of the graphics card's memory, Unity and Bakery need the rest
            int affordable = graphicsMemoryMegabytes / 8 / PageMegabytes;
            if (quality == Quality.Low || affordable < 3)
            {
                return low;
            }
            return quality == Quality.Medium
                ? new AtlasBudget { pageSize = 4096, maxPages = Mathf.Min(affordable, 4), texelsPerUnit = 128f }
                : new AtlasBudget { pageSize = 4096, maxPages = Mathf.Min(affordable, 8), texelsPerUnit = 256f };
        }
    }
}

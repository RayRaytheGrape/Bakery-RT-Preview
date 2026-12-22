using System.Collections.Generic;
using UnityEngine;

namespace BakeryGlimPreview
{
    /// <summary>Turns Bakery light components into the renderer's lights. Only reads from them.</summary>
    internal sealed class LightReader
    {
        public enum FalloffMode { Unity, Physical, Combined }

        const float SmallSize = 0.05f;
        const int MaxLights = 200;
        const int FastLights = 64; // past this, physical lights are made of fewer lights to keep the preview quick

        readonly FalloffMode _falloff;
        readonly int _lightsPerPhysical;
        readonly List<MonoBehaviour> _sources = new List<MonoBehaviour>();
        readonly List<bool> _split = new List<bool>(); // physical lights that are made of several
        readonly List<Texture2D> _cookies = new List<Texture2D>();
        readonly List<NativeRenderer.LightData> _result = new List<NativeRenderer.LightData>();

        public LightReader(List<MonoBehaviour> bakeryLights)
        {
            _falloff = PickFalloff(bakeryLights);
            int physical = bakeryLights.FindAll(IsPhysical).Count;
            _lightsPerPhysical = Mathf.Clamp((FastLights - bakeryLights.Count + physical) / Mathf.Max(1, physical), 3, 4);
            if (_falloff != FalloffMode.Combined && bakeryLights.Exists(l => BakeryReader.Kind(l) == BakeryReader.Point &&
                (IsPhysical(l) != (_falloff == FalloffMode.Physical) || (IsPhysical(l) && Size(l) > SmallSize))))
            {
                BakeryReader.Note("There are too many point lights to match each one's falloff, so some look brighter or darker than in Bakery.");
            }
            foreach (var light in bakeryLights)
            {
                var kind = BakeryReader.Kind(light);
                bool isMesh = kind == BakeryReader.LightMesh && !BakeryReader.AreaLight(light);
                if (kind == BakeryReader.Sky || isMesh)
                {
                    continue; // see SkyReader and SceneExport
                }

                _sources.Add(light);
                _split.Add(_falloff == FalloffMode.Combined && IsPhysical(light));
                var cookie = Cookie(light);
                if (cookie && !_cookies.Contains(cookie))
                {
                    _cookies.Add(cookie);
                }
            }
        }

        /// <summary>Which of its two falloffs the renderer should use.</summary>
        public bool UnityFalloff
        {
            get { return _falloff != FalloffMode.Physical; }
        }

        public List<Texture2D> Cookies
        {
            get { return _cookies; }
        }

        /// <summary>
        /// The current state of every light. Always the same number of lights, because the renderer can't
        /// take more than it started with. Lights that were turned off since then come out black.
        /// </summary>
        public List<NativeRenderer.LightData> Read()
        {
            _result.Clear();

            // The renderer ignores an empty list and would keep showing the old lights
            _result.Add(Off());

            for (int i = 0; i < _sources.Count; i++)
            {
                var source = _sources[i];
                var light = source && source.isActiveAndEnabled ? Convert(source) : Off();
                if (!_split[i])
                {
                    _result.Add(light);
                    continue;
                }

                var color = light.color;
                foreach (var part in Falloff.Fit(source ? Size(source) : 1f, light.range, _lightsPerPhysical))
                {
                    light.range = part.x;
                    light.color = color * part.y;
                    _result.Add(light);
                }
            }
            return _result;
        }

        static NativeRenderer.LightData Off()
        {
            return new NativeRenderer.LightData
            {
                type = NativeRenderer.Point,
                occlusionChannel = -1,
                direction = Vector3.forward,
                up = Vector3.up,
                range = 0.01f,
                cookie = NativeRenderer.NoCookie,
            };
        }

        NativeRenderer.LightData Convert(MonoBehaviour source)
        {
            var transform = source.transform;
            var color = BakeryReader.Color(source, "color").linear;
            float intensity = BakeryReader.Float(source, "intensity", 1f);

            var light = Off();
            light.position = transform.position;
            light.direction = transform.forward;
            light.up = transform.up;
            light.color = new Vector3(color.r * intensity, color.g * intensity, color.b * intensity);
            light.castShadows = 1;

            if (!Mathf.Approximately(BakeryReader.OptionalFloat(source, "indirectIntensity", 1f), 1f))
            {
                BakeryReader.Note("Indirect intensity isn't previewed, so bounced light looks different on lights that use it.");
            }

            switch (BakeryReader.Kind(source))
            {
                case BakeryReader.Direct:
                    light.type = NativeRenderer.Directional;
                    light.radiusOrAngle = Mathf.Atan(BakeryReader.Float(source, "shadowSpread", 0.01f));
                    light.castShadows = CastShadows(source);
                    break;

                case BakeryReader.Point:
                    ConvertPoint(source, ref light);
                    break;

                case BakeryReader.LightMesh:
                    var area = BakeryReader.AreaLight(source);
                    if (!area)
                    {
                        return Off();
                    }
                    bool disc = area.type == LightType.Disc;
                    light.type = disc ? NativeRenderer.Disc : NativeRenderer.Area;
                    light.size = disc ? new Vector2(area.areaSize.x, area.areaSize.x) : area.areaSize;
                    light.direction = -transform.forward;
                    light.range = BakeryReader.Float(source, "cutoff", 100f);
                    break;
            }
            return light;
        }

        void ConvertPoint(MonoBehaviour source, ref NativeRenderer.LightData light)
        {
            int mode = BakeryReader.Int(source, "projMode", BakeryReader.ProjOmni);
            light.range = BakeryReader.Float(source, "cutoff", 10f);
            light.radiusOrAngle = BakeryReader.Float(source, "shadowSpread", 0.05f);
            light.castShadows = CastShadows(source);

            if (mode == BakeryReader.ProjCubemap || mode == BakeryReader.ProjIes)
            {
                BakeryReader.Note("Cubemap and IES point lights are previewed as plain point lights.");
            }
            if (mode != BakeryReader.ProjCone && mode != BakeryReader.ProjCookie)
            {
                return;
            }

            light.type = NativeRenderer.Spot;
            light.direction = -source.transform.forward;
            light.outerAngle = Mathf.Clamp(BakeryReader.Float(source, "angle", 30f), 1f, 179f);
            // Bakery and the renderer both store the inner angle as a percentage of the outer one
            light.innerPercent = mode == BakeryReader.ProjCone
                ? Mathf.Clamp(BakeryReader.Float(source, "innerAngle", 0f), 0f, 100f)
                : 100f;

            var cookie = Cookie(source);
            int index = cookie ? _cookies.IndexOf(cookie) : -1;
            if (index >= 0)
            {
                light.cookie = (uint)index;
            }
        }

        static Texture2D Cookie(MonoBehaviour source)
        {
            return BakeryReader.Kind(source) == BakeryReader.Point &&
                BakeryReader.Int(source, "projMode", BakeryReader.ProjOmni) == BakeryReader.ProjCookie
                ? BakeryReader.Texture(source, "cookie") as Texture2D
                : null;
        }

        static byte CastShadows(MonoBehaviour source)
        {
            // 0 samples turns shadows off in Bakery
            return BakeryReader.Int(source, "samples", 16) > 0 ? (byte)1 : (byte)0;
        }

        /// <summary>
        /// Bakery has a falloff setting per light, the renderer has one for all of them. Combined can do both kinds,
        /// but needs a few lights for every physical one, so it's only used when the others wouldn't look right.
        /// </summary>
        public static FalloffMode PickFalloff(List<MonoBehaviour> bakeryLights)
        {
            int physical = 0;
            int unity = 0;
            bool large = false;
            foreach (var light in bakeryLights)
            {
                if (BakeryReader.Kind(light) != BakeryReader.Point)
                {
                    continue;
                }
                if (IsPhysical(light))
                {
                    physical++;
                    large |= Size(light) > SmallSize;
                }
                else
                {
                    unity++;
                }
            }

            if (physical == 0)
            {
                return FalloffMode.Unity;
            }
            if (unity == 0 && !large)
            {
                return FalloffMode.Physical;
            }
            if (physical * 3 + unity <= MaxLights)
            {
                return FalloffMode.Combined;
            }
            return physical > unity ? FalloffMode.Physical : FalloffMode.Unity;
        }

        static bool IsPhysical(MonoBehaviour light)
        {
            return BakeryReader.Kind(light) == BakeryReader.Point && BakeryReader.Bool(light, "realisticFalloff", false);
        }

        /// <summary>Falloff min size. It was always 1 before Bakery had a setting for it.</summary>
        static float Size(MonoBehaviour light)
        {
            return BakeryReader.OptionalFloat(light, "falloffMinRadius", 1f);
        }
    }
}

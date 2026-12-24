using System;
using System.Collections.Generic;
using UnityEngine;
using Object = UnityEngine.Object;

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
        readonly List<Object> _maskSources = new List<Object>();
        readonly List<LightMask> _masks = new List<LightMask>(); // null when it couldn't be read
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
                AddMask(light);
            }
        }

        /// <summary>Which of its two falloffs the renderer should use.</summary>
        public bool UnityFalloff
        {
            get { return _falloff != FalloffMode.Physical; }
        }

        /// <summary>The textures lights shine through, in the order the lights refer to them.</summary>
        public List<CookieTexture> Cookies
        {
            get { return _masks.FindAll(m => m != null).ConvertAll(m => m.texture); }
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

            bool show = (PreviewSession.Show & Parts.Lights) != 0;
            for (int i = 0; i < _sources.Count; i++)
            {
                var source = _sources[i];
                var light = show && source && source.isActiveAndEnabled ? Convert(source) : Off();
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
                    if (BakeryReader.OptionalTexture(source, "cloudShadow"))
                    {
                        BakeryReader.Note("Texture projection on Direct Lights isn't previewed.");
                    }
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

            var mask = MaskSource(source);
            int index = mask ? _maskSources.IndexOf(mask) : -1;
            if (index >= 0 && _masks[index] != null)
            {
                light.cookie = (uint)_masks.GetRange(0, index).FindAll(m => m != null).Count;
                light.color *= _masks[index].peak;
            }

            if (mode == BakeryReader.ProjCubemap)
            {
                light.direction = -source.transform.forward;
            }
            if (mode == BakeryReader.ProjIes)
            {
                // IES files point down unless Bakery is told to use the light's forward direction
                bool forward = BakeryReader.OptionalInt(source, "directionMode", 0) == 1;
                light.direction = forward ? -source.transform.forward : source.transform.up;
                light.up = forward ? source.transform.up : source.transform.forward;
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
        }

        void AddMask(MonoBehaviour light)
        {
            var source = MaskSource(light);
            if (!source || _maskSources.Contains(source))
            {
                return;
            }

            LightMask mask = null;
            if (source is Cubemap)
            {
                mask = LightMask.FromCubemap((Cubemap)source);
            }
            else if (source is Texture2D && Mode(light) == BakeryReader.ProjCookie)
            {
                mask = LightMask.FromCookie((Texture2D)source);
            }
            else
            {
                try
                {
                    mask = LightMask.FromIes(source);
                    BakeryReader.Note("IES lights are close but not exact: their brightness and turn can differ from Bakery.");
                }
                catch (Exception e)
                {
                    BakeryReader.Note("The IES file '" + source.name + "' couldn't be read (" + e.Message + "), so its lights are previewed as plain point lights.");
                }
            }
            _maskSources.Add(source);
            _masks.Add(mask);
        }

        static int Mode(MonoBehaviour light)
        {
            return BakeryReader.Kind(light) == BakeryReader.Point
                ? BakeryReader.Int(light, "projMode", BakeryReader.ProjOmni)
                : BakeryReader.ProjOmni;
        }

        /// <summary>The cookie, cubemap or IES file a light shines through, or null.</summary>
        public static Object MaskSource(MonoBehaviour light)
        {
            switch (Mode(light))
            {
                case BakeryReader.ProjCookie: return BakeryReader.Texture(light, "cookie") as Texture2D;
                case BakeryReader.ProjCubemap: return BakeryReader.Texture(light, "cubemap") as Cubemap;
                case BakeryReader.ProjIes: return BakeryReader.IesFile(light);
                default: return null;
            }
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

using Glim;
using UnityEngine;

namespace BakeryGlimPreview
{
    /// <summary>A temporary Unity light that mirrors one Bakery light, because Glim only reads Unity lights.</summary>
    internal sealed class LightProxy
    {
        public const string ObjectName = "__BakeryGlimPreviewProxy";

        readonly MonoBehaviour _source;
        readonly GameObject _go;
        readonly Light _light;

        LightProxy(MonoBehaviour source)
        {
            _source = source;
            _go = new GameObject(ObjectName);
            _light = _go.AddComponent<Light>();

            // Glim reads disabled Light components on active objects. Disabled means the light
            // doesn't also illuminate the regular Scene view.
            _light.enabled = false;
            _light.lightmapBakeType = LightmapBakeType.Baked;

            // makes Glim use innerSpotAngle in the built-in pipeline too
            _go.AddComponent<GlimAdditionalLightSettings>();
        }

        public static LightProxy TryCreate(MonoBehaviour source)
        {
            var kind = BakeryReader.Kind(source);
            if (kind == BakeryReader.Sky)
            {
                return null; // handled by SkyOverride
            }

            if (kind == BakeryReader.LightMesh && !BakeryReader.AreaLight(source))
            {
                return null; // handled by LightMeshProxies
            }

            var proxy = new LightProxy(source);
            proxy.Sync();
            return proxy;
        }

        /// <summary>Copies the current Bakery values. Glim polls the proxy, so this updates the preview.</summary>
        public void Sync()
        {
            if (!_source || !_light)
            {
                return;
            }

            _go.transform.SetPositionAndRotation(_source.transform.position, _source.transform.rotation);

            // Glim and Bakery both use linear(color) * intensity
            _light.useColorTemperature = false;
            _light.color = BakeryReader.Color(_source, "color");
            _light.intensity = BakeryReader.Float(_source, "intensity", 1f);

            switch (BakeryReader.Kind(_source))
            {
                case BakeryReader.Direct:
                    _light.type = LightType.Directional;
                    _light.shadowAngle = Mathf.Atan(BakeryReader.Float(_source, "shadowSpread", 0.01f)) * Mathf.Rad2Deg;
                    SetShadows();
                    break;

                case BakeryReader.Point:
                    SyncPoint();
                    break;

                case BakeryReader.LightMesh:
                    var area = BakeryReader.AreaLight(_source);
                    if (area)
                    {
                        _light.type = area.type;
                        _light.areaSize = area.areaSize;
                    }
                    _light.range = BakeryReader.Float(_source, "cutoff", 100f);
                    _light.shadows = LightShadows.Soft;
                    break;
            }
        }

        void SyncPoint()
        {
            int mode = BakeryReader.Int(_source, "projMode", BakeryReader.ProjOmni);
            bool cone = mode == BakeryReader.ProjCone || mode == BakeryReader.ProjCookie;

            _light.type = cone ? LightType.Spot : LightType.Point;
            _light.range = BakeryReader.Float(_source, "cutoff", 10f);

            float radius = BakeryReader.Float(_source, "shadowSpread", 0.05f);
#if UNITY_6000_6_OR_NEWER
            _light.shapeRadius = radius;
#else
            _light.shadowRadius = radius;
#endif
            SetShadows();

            if (cone)
            {
                float outer = Mathf.Clamp(BakeryReader.Float(_source, "angle", 30f), 1f, 179f);
                // Bakery stores the inner angle as a percentage of the outer one
                float inner = mode == BakeryReader.ProjCone ? BakeryReader.Float(_source, "innerAngle", 0f) : 100f;
                _light.spotAngle = outer;
                _light.innerSpotAngle = outer * Mathf.Clamp01(inner / 100f);
            }

            if (mode == BakeryReader.ProjCookie)
            {
                _light.cookie = BakeryReader.Texture(_source, "cookie");
            }
            else if (mode == BakeryReader.ProjCubemap || mode == BakeryReader.ProjIes)
            {
                BakeryReader.Note("Cubemap and IES point lights are previewed as plain point lights.");
            }
        }

        void SetShadows()
        {
            // 0 samples turns shadows off in Bakery
            _light.shadows = BakeryReader.Int(_source, "samples", 16) > 0 ? LightShadows.Soft : LightShadows.None;
        }

        /// <summary>
        /// Called once Glim holds a reference. Must not be set earlier, Glim finds lights through the
        /// scene's root objects.
        /// </summary>
        public void Hide()
        {
            if (_go)
            {
                _go.hideFlags = HideFlags.HideAndDontSave;
            }
        }

        public void Destroy()
        {
            if (_go)
            {
                Object.DestroyImmediate(_go);
            }
        }
    }
}

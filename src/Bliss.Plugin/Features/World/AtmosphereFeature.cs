using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT.Weather;
using UnityEngine;
using UnityEngine.Rendering;

namespace Bliss.Features.World
{
    [Phase(10)]
    public sealed class AtmosphereFeature : Feature
    {
        public sealed class Tint
        {
            public bool On;
            public Color Color;
            public float Strength = 50f;
        }

        public sealed class Config
        {
            public bool TimeLock;
            public KeyCode TimeKey = KeyCode.None;
            public float Hour = 12f;
            public float TimeSpeed = 0f;

            public bool Weather;
            public KeyCode WeatherKey = KeyCode.None;
            public string Preset = "Clear";
            public bool OvClouds = true, OvRain = true, OvFog = true, OvWind, OvLightning = true;
            public float Clouds = -1f;
            public float Rain;
            public float Lightning;
            public float Fog = 0.001f;
            public float Wind = 0.5f;

            public bool Winter;
            public int Season;

            public Tint Sky = new Tint { Color = Hex.Parse("#7A5CFF") };
            public Tint CloudTint = new Tint { Color = Hex.Parse("#FFB3D9") };
            public Tint Light = new Tint { Color = Hex.Parse("#FFC27A") };
            public Tint Ambient = new Tint { Color = Hex.Parse("#6FA8FF") };
            public float SkyBrightness = 100f, SkyContrast = 100f, Stars = 100f;

            public Tint FogTint = new Tint { Color = Hex.Parse("#A66FFE") };
            public float FogDensity = 100f;

            public bool Storm;
            public KeyCode StrikeKey = KeyCode.None;
            public float StormEvery = 20f;
            public bool Bolts = true;
            public Color BoltColor = Hex.Parse("#DCE2FF");
            public float FlashStrength = 100f;
            public float Thunder = 80f;

            public Dictionary<string, Newtonsoft.Json.Linq.JObject> Looks = new Dictionary<string, Newtonsoft.Json.Linq.JObject>();

            public float SkyGlow = 50f;
            public bool OwnFog;
            public float OwnFogDistance = 150f;
            public float OwnFogStart = 5f;
            public float OwnFogOpacity = 85f;
            public float OwnFogGlow = 50f;

            public bool Mist;
            public Color MistColor = Hex.Parse("#C9D6FF");
            public float MistHeight = 3f, MistDensity = 100f;

            public bool StarsAlways;
            public float StarAmount = 100f;
            public bool Aurora;
            public Color AuroraColor = Hex.Parse("#3DFFB0"), AuroraTop = Hex.Parse("#9A5CFF");
            public float AuroraStrength = 100f;
            public bool Meteors;
            public float MeteorEvery = 10f;

            public Tint MoonTint = new Tint { Color = Hex.Parse("#FFD7B0") };
            public float MoonSize = 100f, MoonBrightness = 100f, MoonHalo = 100f;
            public float SunRays = 100f;

            public bool Migrated;
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "atmosphere";
        public override object Settings => _cfg;
        public override string MenuCard => "World";
        public override int MenuOrder => 20;

        private static bool Allowed => GameState.InRaid && GameState.CombatAllowed;

        public override void ListActive(List<string> into)
        {
            if (_cfg.TimeLock) into.Add("time " + Clock(_cfg.Hour));
            if (_cfg.Weather && AnyOverride) into.Add("weather");
            if (WantedSeason() != null) into.Add("season");
            if (_cfg.Storm) into.Add("lightning storm");
            if (AnySkyTint || SkySlidersMoved) into.Add("sky colors");
            if (_cfg.FogTint.On || _cfg.OwnFog || Mathf.Abs(_cfg.FogDensity - 100f) > 0.5f) into.Add("fog color");
            if (_cfg.Mist) into.Add("ground mist");
            if (NightSkyOn) into.Add("night sky");
        }

        private static bool AnyOverride => _cfg.OvClouds || _cfg.OvRain || _cfg.OvFog || _cfg.OvWind || _cfg.OvLightning;
        private static bool AnySkyTint => _cfg.Sky.On || _cfg.CloudTint.On || _cfg.Light.On || _cfg.Ambient.On || _cfg.MoonTint.On;
        private static bool Moved(float v) => Mathf.Abs(v - 100f) > 0.5f;
        private static bool SkySlidersMoved =>
            Moved(_cfg.SkyBrightness) || Moved(_cfg.SkyContrast) || Moved(_cfg.Stars) ||
            Moved(_cfg.MoonSize) || Moved(_cfg.MoonBrightness) || Moved(_cfg.MoonHalo) || Moved(_cfg.SunRays);

        // Setup

        private static HarmonyLib.AccessTools.FieldRef<WeatherController, IWeatherCurve> _curve;

        public override void Init()
        {
            try { _curve = HarmonyLib.AccessTools.FieldRefAccess<WeatherController, IWeatherCurve>("backendWeatherCurve"); }
            catch (Exception ex) { Log.Warn("Atmosphere: weather curve field not found (" + ex.Message + ")"); }
            try
            {
                var m = HarmonyLib.AccessTools.Method(typeof(WeatherController), "ControlScattering");
                if (m == null) Log.Warn("Atmosphere: WeatherController.ControlScattering not found; fog color set once a frame instead");
                else Plugin.Harmony.Patch(m, postfix: new HarmonyLib.HarmonyMethod(typeof(AtmosphereFeature), nameof(ScatterPostfix)) { priority = HarmonyLib.Priority.Last });
            }
            catch (Exception ex) { Log.Warn("Atmosphere: fog hook failed (" + ex.Message + "); fog color set once a frame instead"); }
        }

        public override void OnSettingsLoaded()
        {
            if (_cfg.Migrated) return;
            _cfg.Migrated = true;
            if (WorldToolsFeature.TakeLegacy(out bool timeLock, out KeyCode timeKey, out float hour, out bool noRain, out bool noFog, out bool clearSky))
            {
                _cfg.TimeLock = timeLock; _cfg.TimeKey = timeKey; _cfg.Hour = hour;
                if (noRain || noFog || clearSky)
                {
                    _cfg.Weather = true;
                    _cfg.Preset = "Custom";
                    _cfg.OvRain = _cfg.OvLightning = noRain; _cfg.Rain = 0f; _cfg.Lightning = 0f;
                    _cfg.OvFog = noFog; _cfg.Fog = 0f;
                    _cfg.OvClouds = clearSky; _cfg.Clouds = -1f;
                    _cfg.OvWind = false;
                }
                Log.Info("Atmosphere: time of day and weather settings moved here from World");
            }
            MenuSystem.MarkDirty();
        }

        // Frame

        private object _world;

        public override void Update()
        {
            Hotkey.Toggle(_cfg.TimeKey, ref _cfg.TimeLock, "Time of day");
            Hotkey.Toggle(_cfg.WeatherKey, ref _cfg.Weather, "Weather");

            if (!ReferenceEquals(GameState.World, _world)) { ResetRaid(); _world = GameState.World; }
            if (Hotkey.Down(_cfg.StrikeKey) && !Allowed) MenuSystem.Toast("Lightning: only in raid");
            UpdateTime();
            UpdateWeather();
            UpdateSeason();
            try
            {
                Lightning.Update(GameCamera.Current, Allowed, _cfg.Storm, Mathf.Max(2f, _cfg.StormEvery), Hotkey.Down(_cfg.StrikeKey),
                                 _cfg.BoltColor, _cfg.FlashStrength, _cfg.Thunder);
            }
            catch (Exception ex) { Log.ErrorOnce("atmosphere.lightning", ex); }
        }

        public override void LateUpdate()
        {
            UpdateSky();
            UpdateFog();
            UpdateScreenPass();
        }

        public override void Draw2D()
        {
            if (!Allowed || Lightning.Flash <= 0f) return;
            try { Lightning.Draw(_cfg.BoltColor, _cfg.Bolts); } catch (Exception ex) { Log.ErrorOnce("atmosphere.bolt", ex); }
        }

        private void ResetRaid()
        {
            _timeOn = false; _timeSky = null; _todTime = null;
            _weatherOn = false;
            _seasonSet = null;
            _tintSky = null; _tintDay = null; _tintNight = null; _orig.Clear(); _tintSig = 0; _atmoSky = null;
            _raysCam = null; _rays = null; _raysSet = float.NaN;
            _fogCam = null; _mboit = null; _tod = null; _fogOn = false; _fogLogged = false;
        }

        internal static TOD_Sky Sky()
        {
            try { return MonoBehaviourSingleton<TOD_Sky>.Instantiated ? MonoBehaviourSingleton<TOD_Sky>.Instance : null; }
            catch { return null; }
        }

        // Time of day

        private bool _timeOn, _lockWas;
        private TOD_Sky _timeSky;
        private TOD_Time _todTime;

        private void UpdateTime()
        {
            bool want = _cfg.TimeLock && Allowed;
            try
            {
                if (want)
                {
                    var sky = Sky();
                    var time = sky?.Components?.Time;
                    if (sky == null || time == null || sky.Cycle == null) return;
                    if (!_timeOn || _todTime != time)
                    {
                        _timeOn = true;
                        _timeSky = sky;
                        _todTime = time;
                        _lockWas = time.LockCurrentTime;
                    }
                    time.LockCurrentTime = true;
                    if (_cfg.TimeSpeed > 0.01f) _cfg.Hour = Mathf.Repeat(_cfg.Hour + _cfg.TimeSpeed * Time.deltaTime / 60f, 24f);
                    sky.Cycle.Hour = Mathf.Repeat(_cfg.Hour, 24f);
                }
                else if (_timeOn)
                {
                    _timeOn = false;
                    if (_todTime != null) _todTime.LockCurrentTime = _lockWas;
                    _timeSky = null; _todTime = null;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("atmosphere.time", ex); }
        }

        private static string Clock(float hour)
        {
            int minutes = Mathf.RoundToInt(Mathf.Repeat(hour, 24f) * 60f) % (24 * 60);
            return (minutes / 60).ToString("00") + ":" + (minutes % 60).ToString("00");
        }

        // Weather

        private bool _weatherOn;

        private static readonly (string Name, float Clouds, float Rain, float Lightning, float Fog, float Wind)[] Presets =
        {
            ("Clear",      -1f,   0f,    0f,   0.001f, 0.5f),
            ("Cloudy",      0.3f, 0f,    0f,   0.002f, 1.5f),
            ("Overcast",    1f,   0f,    0f,   0.004f, 2f),
            ("Light rain",  0.9f, 0.35f, 0f,   0.004f, 2f),
            ("Storm",       1.3f, 1f,    0.6f, 0.01f,  4f),
            ("Foggy",       0.5f, 0f,    0f,   0.05f,  0.5f),
        };

        private const string RaidsOwn = "Raid's own", Custom = "Custom";
        private static string[] _presetItems;

        private static void ApplyPreset(string name)
        {
            _cfg.Preset = name;
            if (name == RaidsOwn) { _cfg.OvClouds = _cfg.OvRain = _cfg.OvFog = _cfg.OvWind = _cfg.OvLightning = false; return; }
            foreach (var p in Presets)
            {
                if (p.Name != name) continue;
                _cfg.OvClouds = _cfg.OvRain = _cfg.OvFog = _cfg.OvWind = _cfg.OvLightning = true;
                _cfg.Clouds = p.Clouds; _cfg.Rain = p.Rain; _cfg.Lightning = p.Lightning; _cfg.Fog = p.Fog; _cfg.Wind = p.Wind;
                return;
            }
        }

        private void UpdateWeather()
        {
            bool want = _cfg.Weather && AnyOverride && Allowed;
            try
            {
                var wc = WeatherController.Instance;
                var dbg = wc != null ? wc.WeatherDebug : null;
                if (dbg == null) { _weatherOn = false; return; }
                if (want)
                {
                    var live = _curve != null ? _curve(wc) : null;
                    if (live != null && !ReferenceEquals(live, dbg)) dbg.CopyParams(live);
                    if (_cfg.OvClouds) dbg.CloudDensity = Mathf.Clamp(_cfg.Clouds, -1f, 1.5f);
                    if (_cfg.OvRain) dbg.Rain = Mathf.Clamp01(_cfg.Rain);
                    if (_cfg.OvLightning) dbg.LightningThunderProbability = Mathf.Clamp01(_cfg.Lightning);
                    if (_cfg.OvFog) dbg.Fog = Mathf.Clamp(_cfg.Fog, 0f, 0.1f);
                    if (_cfg.OvWind) dbg.WindMagnitude = Mathf.Clamp(_cfg.Wind, 0f, 5f);
                    dbg.isEnabled = true;
                    _weatherOn = true;
                }
                else if (_weatherOn)
                {
                    _weatherOn = false;
                    dbg.isEnabled = false;
                }
            }
            catch (Exception ex) { Log.ErrorOnce("atmosphere.weather", ex); }
        }

        // Season

        private static readonly string[] SeasonNames = { "Raid's own", "Summer", "Spring", "Early spring", "Autumn", "Late autumn", "Winter" };
        private static readonly ESeason[] SeasonValues = { ESeason.Summer, ESeason.Summer, ESeason.Spring, ESeason.SpringEarly, ESeason.Autumn, ESeason.AutumnLate, ESeason.Winter };

        private ESeason? _seasonSet;
        private bool _winterBusy;

        private static ESeason? WantedSeason()
        {
            if (_cfg.Season > 0 && _cfg.Season < SeasonValues.Length) return SeasonValues[_cfg.Season];
            return _cfg.Winter ? ESeason.Winter : (ESeason?)null;
        }

        private void UpdateSeason()
        {
            if (_winterBusy || !GameState.InRaid) return;
            ESeason? want = Allowed ? WantedSeason() : null;
            if (want == RaidSeason() && _seasonSet == null) return;
            if (want == null || want == RaidSeason())
            {
                if (_seasonSet == null) return;
                _seasonSet = null;
                SwitchSeason(RaidSeason());
                return;
            }
            if (want == _seasonSet) return;
            _seasonSet = want;
            SwitchSeason(want.Value);
        }

        private async void SwitchSeason(ESeason season)
        {
            _winterBusy = true;
            var world = GameState.World;
            try
            {
                var rc = WeatherController.Instance != null ? WeatherController.Instance.RainController : null;
                if (rc != null) { RainSeasons.Restart(rc); SetupSeason(rc, season); }
                var fixer = MonoBehaviourSingleton<SeasonsMaterialsFixer>.Instantiated ? MonoBehaviourSingleton<SeasonsMaterialsFixer>.Instance : null;
                if (fixer != null)
                {
                    await LoadMaterials(fixer, season);
                    if (!ReferenceEquals(GameState.World, world) || fixer == null) return;
                    fixer.FixMaterials();
                    fixer.Unload();
                }
                if (MonoBehaviourSingleton<EFT.Impostors.ImpostorsRenderer>.Instantiated)
                    MonoBehaviourSingleton<EFT.Impostors.ImpostorsRenderer>.Instance.Refresh();
                Log.Detail($"Atmosphere: season looks set to {season} (raid's own: {RaidSeason()}, materials {(fixer != null ? "swapped" : "not found")})");
            }
            catch (Exception ex) { Log.ErrorOnce("atmosphere.winter", ex); MenuSystem.Toast("Season look failed (see log)", error: true); }
            finally { _winterBusy = false; }
        }

        private static System.Threading.Tasks.Task LoadMaterials(SeasonsMaterialsFixer fixer, ESeason season)
        {
            switch (season)
            {
                case ESeason.Winter: return fixer.LoadWinter();
                case ESeason.Autumn: return fixer.LoadAutumn();
                case ESeason.AutumnLate: return fixer.LoadAutumnLate();
                case ESeason.Spring: return fixer.LoadSpring();
                case ESeason.SpringEarly: return fixer.LoadSpringEarly();
                default: return fixer.LoadSummer();
            }
        }

        private static ESeason RaidSeason()
        {
            try { return Seasons.Controller?.Season ?? ESeason.Summer; }
            catch { return ESeason.Summer; }
        }

        private static void SetupSeason(RainController rc, ESeason season)
        {
            switch (season)
            {
                case ESeason.Autumn: rc.SetupAutumn(); break;
                case ESeason.AutumnLate: rc.SetupAutumnLate(); break;
                case ESeason.Spring: rc.SetupSpring(); break;
                case ESeason.SpringEarly: rc.SetupSpringEarly(RainSeasons.SpringSnow()); break;
                case ESeason.Winter: rc.SetupWinter(); break;
                default: rc.SetupSummer(); break;
            }
        }

        // Sky colors and sliders

        private TOD_Sky _tintSky;
        private TOD_DayParameters _tintDay;
        private TOD_NightParameters _tintNight;
        private int _tintSig;
        private readonly Dictionary<string, Gradient> _orig = new Dictionary<string, Gradient>();

        private TOD_Sky _atmoSky;
        private float _brightWas, _contrastWas, _starsWas, _brightSet = float.NaN, _contrastSet = float.NaN, _starsSet = float.NaN;
        private float _moonSizeWas, _moonBrightWas, _haloWas, _moonSizeSet = float.NaN, _moonBrightSet = float.NaN, _haloSet = float.NaN;
        private Camera _raysCam;
        private TOD_Rays _rays;
        private float _raysWas, _raysSet = float.NaN;

        private void UpdateSky()
        {
            bool allowed = Allowed;
            try
            {
                var sky = Sky();
                if (sky == null || sky.Day == null || sky.Night == null) return;

                bool tint = allowed && AnySkyTint;
                float nightMul = Mathf.Max(0.05f, 0.25f * sky.Night.ColorMultiplier);
                int sig = tint ? Signature() * 31 + Mathf.RoundToInt(nightMul * 1000f) : 0;
                if (sky != _tintSky || sky.Day != _tintDay || sky.Night != _tintNight)
                {
                    _orig.Clear(); _tintSky = sky; _tintDay = sky.Day; _tintNight = sky.Night; _tintSig = 0;
                }
                if (sig != _tintSig)
                {
                    _tintSig = sig;
                    Grad(ref sky.Day.SkyColor, "d.sky", tint ? _cfg.Sky : null);
                    Grad(ref sky.Night.SkyColor, "n.sky", tint ? _cfg.Sky : null, Mathf.Min(0.9f, NightLift / nightMul));
                    if (sky.Moon != null)
                    {
                        Grad(ref sky.Moon.HaloColor, "n.halo", tint ? _cfg.Sky : null);
                        Grad(ref sky.Moon.MeshColor, "m.mesh", tint ? _cfg.MoonTint : null);
                    }
                    Grad(ref sky.Day.CloudColor, "d.cloud", tint ? _cfg.CloudTint : null);
                    Grad(ref sky.Night.CloudColor, "n.cloud", tint ? _cfg.CloudTint : null, NightLift);
                    Grad(ref sky.Day.LightColor, "d.light", tint ? _cfg.Light : null);
                    Grad(ref sky.Night.LightColor, "n.light", tint ? _cfg.Light : null);
                    Grad(ref sky.Day.RayColor, "d.ray", tint ? _cfg.Light : null);
                    Grad(ref sky.Night.RayColor, "n.ray", tint ? _cfg.Light : null);
                    Grad(ref sky.Day.AmbientColor, "d.amb", tint ? _cfg.Ambient : null);
                    Grad(ref sky.Night.AmbientColor, "n.amb", tint ? _cfg.Ambient : null, NightLift * 0.5f);
                }

                bool sliders = allowed && SkySlidersMoved;
                var atmo = sky.Atmosphere;
                if (atmo == null || sky.Stars == null) return;
                if (sky != _atmoSky) { _atmoSky = sky; _brightSet = _contrastSet = _starsSet = _moonSizeSet = _moonBrightSet = _haloSet = float.NaN; }
                Scale(ref atmo.Brightness, ref _brightWas, ref _brightSet, sliders ? _cfg.SkyBrightness : 100f);
                Scale(ref atmo.Contrast, ref _contrastWas, ref _contrastSet, sliders ? _cfg.SkyContrast : 100f);
                Scale(ref sky.Stars.Brightness, ref _starsWas, ref _starsSet, sliders ? _cfg.Stars : 100f);
                var moon = sky.Moon;
                if (moon != null)
                {
                    Scale(ref moon.MeshSize, ref _moonSizeWas, ref _moonSizeSet, sliders ? _cfg.MoonSize : 100f);
                    Scale(ref moon.MeshBrightness, ref _moonBrightWas, ref _moonBrightSet, sliders ? _cfg.MoonBrightness : 100f);
                    Scale(ref moon.HaloSize, ref _haloWas, ref _haloSet, sliders ? _cfg.MoonHalo : 100f);
                }

                var cam = GameCamera.Current;
                if (cam != _raysCam)
                {
                    if (_rays != null && !float.IsNaN(_raysSet)) { try { if (Mathf.Approximately(_rays.Intensity, _raysSet)) _rays.Intensity = _raysWas; } catch { } }
                    _raysCam = cam; _rays = cam != null ? cam.GetComponent<TOD_Rays>() : null; _raysSet = float.NaN;
                }
                if (_rays != null) Scale(ref _rays.Intensity, ref _raysWas, ref _raysSet, sliders ? _cfg.SunRays : 100f);
            }
            catch (Exception ex) { Log.ErrorOnce("atmosphere.sky", ex); }
        }

        private static void Scale(ref float field, ref float was, ref float set, float pct)
        {
            bool ours = !float.IsNaN(set) && Mathf.Approximately(field, set);
            if (!ours) was = field;
            if (Mathf.Abs(pct - 100f) < 0.5f)
            {
                if (ours) field = was;
                set = float.NaN;
                return;
            }
            field = set = was * Mathf.Clamp(pct, 0f, 300f) / 100f;
        }

        private const float NightLift = 0.22f;

        private void Grad(ref Gradient g, string slot, Tint t, float lift = 0f)
        {
            bool on = t != null && t.On;
            if (!_orig.TryGetValue(slot, out var orig))
            {
                if (!on || g == null) return;
                _orig[slot] = orig = g;
            }
            g = on ? Tinted(orig, t.Color, Mathf.Clamp01(t.Strength / 100f), lift) : orig;
        }

        private static Gradient Tinted(Gradient src, Color to, float k, float lift)
        {
            var keys = src.colorKeys;
            Color.RGBToHSV(to, out float hue, out float sat, out float tv);
            float kk = 1f - (1f - k) * (1f - k);
            for (int i = 0; i < keys.Length; i++)
            {
                Color c = keys[i].color;
                Color.RGBToHSV(c, out _, out float s0, out float v0);
                float v = Mathf.Max(v0, lift * tv * kk);
                Color target = Color.HSVToRGB(hue, Mathf.Max(sat * 0.9f, s0), v);
                target.a = c.a;
                keys[i].color = Color.Lerp(c, target, kk);
            }
            var g = new Gradient { mode = src.mode };
            g.SetKeys(keys, src.alphaKeys);
            return g;
        }

        private static int Mix(int h, Tint t)
        {
            unchecked { return h * 31 + (t != null && t.On ? t.Color.GetHashCode() * 7 + Mathf.RoundToInt(t.Strength) : 1); }
        }

        private static int Signature()
        {
            unchecked
            {
                int h = 17;
                h = Mix(h, _cfg.Sky); h = Mix(h, _cfg.CloudTint); h = Mix(h, _cfg.Light); h = Mix(h, _cfg.Ambient); h = Mix(h, _cfg.MoonTint);
                return h == 0 ? 1 : h;
            }
        }

        // Fog

        private Camera _fogCam;
        private MBOIT_Scattering _mboit;
        private TOD_Scattering _tod;
        private bool _fogOn, _fogLogged;
        private Color _colorWas, _colorSet;
        private float _densWas, _densSet, _todWas, _todSet;
        private int _rewrites;

        private static bool FogWanted => Allowed && (_cfg.FogTint.On || Mathf.Abs(_cfg.FogDensity - 100f) > 0.5f);
        private static int _hookFrame = -100;
        private static bool _hookLogged;

        private static void ScatterPostfix(MBOIT_Scattering ___mboit_Scattering_0, TOD_Scattering ___tod_Scattering_0)
        {
            try
            {
                var m = ___mboit_Scattering_0;
                if (m == null || ___tod_Scattering_0 == null || !___tod_Scattering_0.MBOIT || !FogWanted) return;
                _hookFrame = Time.frameCount;
                float k = _cfg.FogTint.On ? Mathf.Clamp01(_cfg.FogTint.Strength / 100f) : 0f;
                if (k > 0f)
                {
                    m.ScatterColorMultiplier = Color.Lerp(m.ScatterColorMultiplier, FogColor(), k);
                    m.ScatterGreyscale = Mathf.Lerp(m.ScatterGreyscale, 0f, k);
                }
                m.ScatterDensityMultiplier *= Mathf.Clamp(_cfg.FogDensity, 0f, 400f) / 100f;
                if (!_hookLogged)
                {
                    _hookLogged = true;
                    Log.Detail("Atmosphere: fog color applied after the weather's own write (greyscale was " + m.ScatterGreyscale + ")");
                }
            }
            catch (Exception ex) { Log.ErrorOnce("atmosphere.fog.hook", ex); }
        }

        private void UpdateFog()
        {
            bool want = FogWanted;
            try
            {
                var cam = GameCamera.Current;
                if (cam != _fogCam)
                {
                    if (_fogOn) FogBack();
                    _fogCam = cam;
                    _mboit = cam != null ? cam.GetComponent<MBOIT_Scattering>() : null;
                    _tod = cam != null ? cam.GetComponent<TOD_Scattering>() : null;
                    _fogOn = false;
                }
                if (!want) { if (_fogOn) FogBack(); return; }
                if (_mboit == null && _tod == null) return;

                float dens = Mathf.Clamp(_cfg.FogDensity, 0f, 400f) / 100f;
                bool hooked = Time.frameCount - _hookFrame <= 2;
                if (_mboit != null && !hooked)
                {
                    if (!_fogOn || _mboit.ScatterColorMultiplier != _colorSet) { if (_fogOn) _rewrites++; _colorWas = _mboit.ScatterColorMultiplier; }
                    if (!_fogOn || !Mathf.Approximately(_mboit.ScatterDensityMultiplier, _densSet)) _densWas = _mboit.ScatterDensityMultiplier;
                    Color c = _cfg.FogTint.On ? Color.Lerp(_colorWas, FogColor(), Mathf.Clamp01(_cfg.FogTint.Strength / 100f)) : _colorWas;
                    _mboit.ScatterColorMultiplier = _colorSet = c;
                    _mboit.ScatterDensityMultiplier = _densSet = _densWas * dens;
                }
                if (_tod != null)
                {
                    if (!_fogOn || !Mathf.Approximately(_tod.GlobalDensity, _todSet)) _todWas = _tod.GlobalDensity;
                    _tod.GlobalDensity = _todSet = _todWas * dens;
                }
                _fogOn = true;

                if (!_fogLogged)
                {
                    _fogLogged = true;
                    Log.Detail("Atmosphere: fog via " + (_mboit != null ? "MBOIT_Scattering (color " + _colorWas + ", density " + _densWas + ")" : "") +
                             (_tod != null ? (_mboit != null ? " and " : "") + "TOD_Scattering (density " + _todWas + ")" : ""));
                }
                if (_rewrites == 120) { _rewrites++; Log.Detail("Atmosphere: the game keeps rewriting the fog color (taken as the new original each time)"); }
            }
            catch (Exception ex) { Log.ErrorOnce("atmosphere.fog", ex); }
        }

        private static Color FogColor()
        {
            Color c = _cfg.FogTint.Color;
            float m = Mathf.Max(0.001f, Mathf.Max(c.r, Mathf.Max(c.g, c.b)));
            return new Color(c.r / m, c.g / m, c.b / m, 1f);
        }

        private void FogBack()
        {
            _fogOn = false;
            try
            {
                if (_mboit != null)
                {
                    if (_mboit.ScatterColorMultiplier == _colorSet) _mboit.ScatterColorMultiplier = _colorWas;
                    if (Mathf.Approximately(_mboit.ScatterDensityMultiplier, _densSet)) _mboit.ScatterDensityMultiplier = _densWas;
                }
                if (_tod != null && Mathf.Approximately(_tod.GlobalDensity, _todSet)) _tod.GlobalDensity = _todWas;
            }
            catch { }
        }

        // Sky glow and fog

        private Shader _skyFogShader;
        private bool _skyFogMissing, _skyFogLogged;
        private Material _skyFogMat;
        private Camera _passCam;
        private DepthTextureMode _depthWas;
        private ScreenPasses.Pass _skyPass;

        private const float NightGlow = 4f;

        private static float ExpLevel(float slider) => slider <= 0.5f ? 0f : 0.0005f * Mathf.Pow(2f, Mathf.Clamp(slider, 0f, 100f) / 10f);

        private static bool NightSkyOn => _cfg.StarsAlways || _cfg.Aurora || _cfg.Meteors;

        private void UpdateScreenPass()
        {
            var cam = GameCamera.Current;
            bool sky = _cfg.Sky.On && _cfg.Sky.Strength > 0.5f;
            float flash = Lightning.Flash;
            bool want = Allowed && cam != null && (sky || _cfg.OwnFog || _cfg.Mist || NightSkyOn || flash > 0.001f);
            try
            {
                if (!want || cam != _passCam) PassDetach();
                if (!want) { ScreenPasses.Set(cam, ScreenPasses.Sky, null); return; }
                if (_skyFogShader == null)
                {
                    if (_skyFogMissing) return;
                    _skyFogShader = BlissAssets.Get<Shader>("skyfog");
                    if (_skyFogShader == null) { _skyFogMissing = true; Log.Error("Atmosphere: SkyFog shader missing from bliss.bundle"); return; }
                }
                if (_skyFogMat == null) _skyFogMat = new Material(_skyFogShader) { name = "Bliss.SkyFog", hideFlags = HideFlags.DontSave };
                if (_skyPass == null) _skyPass = (src, dst, flip) => { _skyFogMat.SetFloat("_FlipSrc", flip ? 1f : 0f); ScreenPasses.Blit(src, dst, _skyFogMat); };
                if (_passCam == null)
                {
                    _passCam = cam;
                    _depthWas = cam.depthTextureMode;
                    cam.depthTextureMode |= DepthTextureMode.Depth;
                    if (!_skyFogLogged) { _skyFogLogged = true; Log.Detail("Atmosphere: sky and fog pass on camera '" + cam.name + "' (far " + cam.farClipPlane + " m)"); }
                }

                float night = Night();
                float k = Mathf.Clamp01(_cfg.Sky.Strength / 100f);
                k = 1f - (1f - k) * (1f - k);
                Color sc = _cfg.Sky.Color.linear;
                _skyFogMat.SetColor("_SkyColor", new Color(sc.r, sc.g, sc.b, sky ? k : 0f));
                _skyFogMat.SetFloat("_SkyGlow", ExpLevel(_cfg.SkyGlow) * (1f + NightGlow * night) / Mathf.Max(0.05f, Mathf.Max(sc.r, Mathf.Max(sc.g, sc.b))));
                _skyFogMat.SetColor("_FogColor", _cfg.FogTint.Color.linear);
                _skyFogMat.SetVector("_FogParams", _cfg.OwnFog
                    ? new Vector4(1f / Mathf.Max(1f, _cfg.OwnFogDistance), Mathf.Clamp01(_cfg.OwnFogOpacity / 100f), Mathf.Max(0f, _cfg.OwnFogStart), ExpLevel(_cfg.OwnFogGlow))
                    : Vector4.zero);

                Color fc = _cfg.BoltColor.linear;
                _skyFogMat.SetVector("_Flash", new Vector4(fc.r, fc.g, fc.b, 1f) * (flash * 0.25f));
                Vector3 fd = Lightning.Dir;
                _skyFogMat.SetVector("_FlashDir", new Vector4(fd.x, fd.y, fd.z, 0f));
                if (_cfg.OwnFog && flash > 0f)
                {
                    var fp = _skyFogMat.GetVector("_FogParams");
                    fp.w += flash * 0.03f;
                    _skyFogMat.SetVector("_FogParams", fp);
                }

                _skyFogMat.SetFloat("_Night", NightSkyOn ? night : 0f);
                float stars = Mathf.Clamp(_cfg.StarAmount, 10f, 300f) / 100f;
                _skyFogMat.SetVector("_Stars", _cfg.StarsAlways ? new Vector4(220f, 0.035f * stars, 1.6f, 0f) : Vector4.zero);
                Color a1 = _cfg.AuroraColor.linear, a2 = _cfg.AuroraTop.linear;
                _skyFogMat.SetVector("_Aurora", new Vector4(a1.r, a1.g, a1.b, _cfg.Aurora ? Mathf.Clamp(_cfg.AuroraStrength, 0f, 300f) / 100f * 0.35f : 0f));
                _skyFogMat.SetVector("_Aurora2", new Vector4(a2.r, a2.g, a2.b, 0f));
                UpdateMeteor(night);

                if (_cfg.Mist)
                {
                    float ground = cam.transform.position.y - 1.6f;
                    try { if (GameState.Local != null) ground = GameState.Local.Transform.position.y; } catch { }
                    Color mc = _cfg.MistColor.linear;
                    _skyFogMat.SetVector("_Mist", new Vector4(ground, 1f / Mathf.Clamp(_cfg.MistHeight, 0.5f, 20f),
                        0.06f * Mathf.Clamp(_cfg.MistDensity, 0f, 400f) / 100f, ExpLevel(35f) * (1f + 2f * night)));
                    _skyFogMat.SetColor("_MistColor", new Color(mc.r, mc.g, mc.b, 0.9f));
                }
                else _skyFogMat.SetVector("_Mist", Vector4.zero);

                var t = cam.transform;
                float tanY = Mathf.Tan(cam.fieldOfView * 0.5f * Mathf.Deg2Rad);
                Vector3 r = t.right, u = t.up, f = t.forward, p = t.position;
                _skyFogMat.SetVector("_CamRight", new Vector4(r.x, r.y, r.z, tanY * cam.aspect));
                _skyFogMat.SetVector("_CamUp", new Vector4(u.x, u.y, u.z, tanY));
                _skyFogMat.SetVector("_CamFwd", new Vector4(f.x, f.y, f.z, 0f));
                _skyFogMat.SetVector("_CamPos", new Vector4(p.x, p.y, p.z, 0f));
                _skyFogMat.SetVector("_UvRect", new Vector4(1f, 1f, 0f, 0f));

                ScreenPasses.Set(cam, ScreenPasses.Sky, _skyPass);
            }
            catch (Exception ex) { Log.ErrorOnce("atmosphere.pass", ex); PassDetach(); ScreenPasses.Set(cam, ScreenPasses.Sky, null); }
        }

        private void PassDetach()
        {
            if (_passCam != null)
                try { if ((_depthWas & DepthTextureMode.Depth) == 0) _passCam.depthTextureMode &= ~DepthTextureMode.Depth; } catch { }
            _passCam = null;
        }

        private static float Night()
        {
            try { var tod = Sky(); return tod != null ? 1f - Mathf.Clamp01(tod.LerpValue) : 0f; }
            catch { return 0f; }
        }

        // Shooting stars

        private float _meteorNext, _meteorStart, _meteorLength;
        private Vector3 _meteorFrom, _meteorTo;

        private void UpdateMeteor(float night)
        {
            float now = Time.time;
            float every = Mathf.Clamp(_cfg.MeteorEvery, 2f, 120f);
            if (!_cfg.Meteors || night < 0.5f) { _meteorNext = now + every * UnityEngine.Random.Range(0.2f, 1f); _skyFogMat.SetVector("_MeteorEnd", Vector4.zero); return; }
            if (now >= _meteorNext)
            {
                _meteorNext = now + every * UnityEngine.Random.Range(0.5f, 1.5f);
                _meteorStart = now;
                _meteorLength = UnityEngine.Random.Range(0.5f, 1.1f);
                float az = UnityEngine.Random.Range(0f, Mathf.PI * 2f), el = UnityEngine.Random.Range(25f, 70f) * Mathf.Deg2Rad;
                _meteorFrom = new Vector3(Mathf.Cos(el) * Mathf.Sin(az), Mathf.Sin(el), Mathf.Cos(el) * Mathf.Cos(az));
                Vector3 down = (Vector3.down - _meteorFrom * Vector3.Dot(Vector3.down, _meteorFrom)).normalized;
                Vector3 way = Quaternion.AngleAxis(UnityEngine.Random.Range(-70f, 70f), _meteorFrom) * down;
                float span = UnityEngine.Random.Range(12f, 28f) * Mathf.Deg2Rad;
                _meteorTo = (_meteorFrom * Mathf.Cos(span) + way * Mathf.Sin(span)).normalized;
            }
            float t = (now - _meteorStart) / _meteorLength;
            if (t < 0f || t > 1f) { _skyFogMat.SetVector("_MeteorEnd", Vector4.zero); return; }
            float fade = Mathf.Sin(t * Mathf.PI);
            _skyFogMat.SetVector("_Meteor", new Vector4(_meteorFrom.x, _meteorFrom.y, _meteorFrom.z, t));
            _skyFogMat.SetVector("_MeteorEnd", new Vector4(_meteorTo.x, _meteorTo.y, _meteorTo.z, 1.4f * fade * night));
        }

        // Saved looks

        private static readonly string[] NotInLook = { "Looks", "Migrated", "TimeKey", "WeatherKey", "StrikeKey" };
        private static readonly string[] NotInFxLook = { "FilterKey" };

        private static readonly (string Name, string Atmosphere, string Fx)[] BuiltIn =
        {
            ("Purple night",
             @"{""TimeLock"":true,""Hour"":23.5,""Weather"":true,""Preset"":""Custom"",""OvClouds"":true,""Clouds"":0.1,""OvRain"":true,""Rain"":0,
                ""Sky"":{""On"":true,""Color"":""#6A3DF5FF"",""Strength"":70},""SkyGlow"":55,""CloudTint"":{""On"":true,""Color"":""#B48CFFFF"",""Strength"":60},
                ""Ambient"":{""On"":true,""Color"":""#7A5CFFFF"",""Strength"":50},""FogTint"":{""On"":true,""Color"":""#9A6BFFFF"",""Strength"":60},
                ""OwnFog"":true,""OwnFogDistance"":220,""OwnFogOpacity"":65,""OwnFogGlow"":45}",
             @"{""Fireflies"":{""On"":true,""Amount"":80,""Size"":100,""Color"":""#B15EFFFF""}}"),
            ("Blood moon",
             @"{""TimeLock"":true,""Hour"":0.5,""Weather"":true,""Preset"":""Custom"",""OvClouds"":true,""Clouds"":-0.5,""OvRain"":true,""Rain"":0,
                ""Sky"":{""On"":true,""Color"":""#C0182AFF"",""Strength"":75},""SkyGlow"":50,""Light"":{""On"":true,""Color"":""#FF3B3BFF"",""Strength"":60},
                ""Ambient"":{""On"":true,""Color"":""#A01830FF"",""Strength"":45},""FogTint"":{""On"":true,""Color"":""#8A1020FF"",""Strength"":60},
                ""OwnFog"":true,""OwnFogDistance"":260,""OwnFogOpacity"":55,""OwnFogGlow"":40}",
             @"{""Ash"":{""On"":true,""Amount"":80,""Size"":100,""Color"":""#5A1010FF""},""Embers"":{""On"":true,""Amount"":80,""Size"":100,""Color"":""#FF5A20FF""}}"),
            ("Golden hour",
             @"{""TimeLock"":true,""Hour"":19.2,""Weather"":true,""Preset"":""Custom"",""OvClouds"":true,""Clouds"":-0.2,""OvRain"":true,""Rain"":0,
                ""Sky"":{""On"":true,""Color"":""#FF9A4AFF"",""Strength"":55},""SkyGlow"":30,""Light"":{""On"":true,""Color"":""#FFB060FF"",""Strength"":60},
                ""CloudTint"":{""On"":true,""Color"":""#FFB38AFF"",""Strength"":60}}",
             @"{""Dust"":{""On"":true,""Amount"":80,""Size"":100,""Color"":""#FFD9A0B0""}}"),
            ("Toxic fog",
             @"{""Ambient"":{""On"":true,""Color"":""#6FD94AFF"",""Strength"":40},""FogTint"":{""On"":true,""Color"":""#7CFF4AFF"",""Strength"":70},
                ""OwnFog"":true,""OwnFogDistance"":80,""OwnFogStart"":3,""OwnFogOpacity"":85,""OwnFogGlow"":55}",
             @"{""Dust"":{""On"":true,""Amount"":120,""Size"":120,""Color"":""#B6FF8AB0""}}"),
            ("Winter storm",
             @"{""Winter"":true,""Weather"":true,""Preset"":""Custom"",""OvClouds"":true,""Clouds"":1,""OvRain"":true,""Rain"":0.8,""OvWind"":true,""Wind"":3,
                ""FogTint"":{""On"":true,""Color"":""#DDE8FFFF"",""Strength"":50},""OwnFog"":true,""OwnFogDistance"":150,""OwnFogOpacity"":70,""OwnFogGlow"":40}",
             @"{""Snow"":{""On"":true,""Amount"":200,""Size"":110,""Color"":""#FFFFFFE6""}}"),
            ("Northern lights",
             @"{""TimeLock"":true,""Hour"":0,""Weather"":true,""Preset"":""Custom"",""OvClouds"":true,""Clouds"":-1,""OvRain"":true,""Rain"":0,
                ""StarsAlways"":true,""StarAmount"":140,""Aurora"":true,""AuroraStrength"":120,""Meteors"":true,""MeteorEvery"":8,
                ""Sky"":{""On"":true,""Color"":""#2A6BFFFF"",""Strength"":45},""SkyGlow"":40,""MoonSize"":140,
                ""Mist"":true,""MistColor"":""#9FC8FFFF"",""MistHeight"":2.5,""MistDensity"":80}",
             @"{""Sparkles"":{""On"":true,""Amount"":60,""Size"":100,""Color"":""#CFE8FFFF""}}"),
            ("Autumn",
             @"{""TimeLock"":true,""Hour"":17.5,""Weather"":true,""Preset"":""Custom"",""OvClouds"":true,""Clouds"":0.2,""OvRain"":true,""Rain"":0,
                ""Light"":{""On"":true,""Color"":""#FFB066FF"",""Strength"":50},""SunRays"":180,
                ""Mist"":true,""MistColor"":""#E8D2B8FF"",""MistHeight"":2,""MistDensity"":60}",
             @"{""Leaves"":{""On"":true,""Amount"":120,""Size"":100,""Color"":""#C9772EFF""},""Dust"":{""On"":true,""Amount"":60,""Size"":100,""Color"":""#FFD9A0B0""}}"),
            ("Blossom",
             @"{""TimeLock"":true,""Hour"":9,""Weather"":true,""Preset"":""Custom"",""OvClouds"":true,""Clouds"":-0.5,""OvRain"":true,""Rain"":0,
                ""Sky"":{""On"":true,""Color"":""#FF9AD0FF"",""Strength"":35},""SkyGlow"":20,""Light"":{""On"":true,""Color"":""#FFE0F0FF"",""Strength"":40},""SunRays"":150}",
             @"{""Petals"":{""On"":true,""Amount"":120,""Size"":100,""Color"":""#FFB7D5FF""},""Filter"":true,""Bloom"":60,""Vignette"":25}"),
            ("Thunderstorm",
             @"{""Weather"":true,""Preset"":""Storm"",""OvClouds"":true,""Clouds"":1.3,""OvRain"":true,""Rain"":1,""OvWind"":true,""Wind"":4,""OvFog"":true,""Fog"":0.01,
                ""Storm"":true,""StormEvery"":12,""OwnFog"":true,""FogTint"":{""On"":false,""Color"":""#8A9AB5FF"",""Strength"":50},
                ""OwnFogDistance"":300,""OwnFogOpacity"":50,""OwnFogGlow"":25}", null),
        };

        private string _lookName = "";
        private string[] _lookItems;
        private int _lookSig = -1;
        private float _deleteArmedUntil;

        private static Newtonsoft.Json.Linq.JObject Without(Newtonsoft.Json.Linq.JObject o, string[] keys)
        {
            foreach (var k in keys) o.Remove(k);
            return o;
        }

        private static Newtonsoft.Json.Linq.JObject Snapshot() => new Newtonsoft.Json.Linq.JObject
        {
            ["atmosphere"] = Without(Profiles.ToJson(_cfg), NotInLook),
            ["worldfx"] = Without(Profiles.ToJson(WorldFxFeature.Settings_), NotInFxLook),
        };

        private static void ApplyLook(Newtonsoft.Json.Linq.JObject atmo, Newtonsoft.Json.Linq.JObject fx)
        {
            Profiles.Populate(Without(Profiles.ToJson(new Config()), NotInLook), _cfg);
            if (atmo != null) Profiles.Populate(Without((Newtonsoft.Json.Linq.JObject)atmo.DeepClone(), NotInLook), _cfg);
            var live = WorldFxFeature.Settings_;
            Profiles.Populate(Without(Profiles.ToJson(new WorldFxFeature.Config()), NotInFxLook), live);
            if (fx != null) Profiles.Populate(Without((Newtonsoft.Json.Linq.JObject)fx.DeepClone(), NotInFxLook), live);
            MenuSystem.MarkDirty();
        }

        private void LookRows(Ui ui)
        {
            int sig = _cfg.Looks.Count;
            foreach (var k in _cfg.Looks.Keys) sig = sig * 31 + k.GetHashCode();
            if (_lookItems == null || sig != _lookSig)
            {
                _lookSig = sig;
                var names = new List<string>();
                foreach (var b in BuiltIn) names.Add(b.Name);
                var saved = new List<string>(_cfg.Looks.Keys);
                saved.Sort(StringComparer.OrdinalIgnoreCase);
                foreach (var n in saved) if (!names.Contains(n)) names.Add(n);
                _lookItems = names.ToArray();
            }

            int pick = Array.IndexOf(_lookItems, _lookName);
            ui.Tip("Sky, fog, weather and more in one go (save your own below)");
            if (ui.Dropdown("Look", ref pick, _lookItems) && pick >= 0)
            {
                string name = _lookItems[pick];
                _lookName = name;
                try
                {
                    if (_cfg.Looks.TryGetValue(name, out var saved))
                        ApplyLook(saved["atmosphere"] as Newtonsoft.Json.Linq.JObject, saved["worldfx"] as Newtonsoft.Json.Linq.JObject);
                    else
                        foreach (var b in BuiltIn)
                            if (b.Name == name)
                                ApplyLook(Newtonsoft.Json.Linq.JObject.Parse(b.Atmosphere), b.Fx != null ? Newtonsoft.Json.Linq.JObject.Parse(b.Fx) : null);
                    MenuSystem.Toast("Look: " + name);
                }
                catch (Exception ex) { Log.ErrorOnce("atmosphere.look", ex); MenuSystem.Toast("That look didn't load (see log)", error: true); }
            }

            ui.TextField("Look name", ref _lookName, live: true);
            bool armed = Time.unscaledTime < _deleteArmedUntil;
            switch (ui.Buttons("Save look", armed ? "Click again to delete" : "Delete look"))
            {
                case 0:
                {
                    string name = (_lookName ?? "").Trim();
                    if (name.Length == 0) { MenuSystem.Toast("Name the look first", error: true); break; }
                    bool builtIn = false;
                    foreach (var b in BuiltIn) if (b.Name == name) builtIn = true;
                    if (builtIn) { MenuSystem.Toast("That's a built-in look: pick another name", error: true); break; }
                    _cfg.Looks[name] = Snapshot();
                    MenuSystem.MarkDirty();
                    MenuSystem.Toast("Saved look '" + name + "'");
                    break;
                }
                case 1:
                {
                    string name = (_lookName ?? "").Trim();
                    if (!_cfg.Looks.ContainsKey(name)) { MenuSystem.Toast("Only your own saved looks can be deleted", error: true); break; }
                    if (!armed) { _deleteArmedUntil = Time.unscaledTime + 3f; break; }
                    _deleteArmedUntil = 0f;
                    _cfg.Looks.Remove(name);
                    MenuSystem.MarkDirty();
                    MenuSystem.Toast("Deleted look '" + name + "'");
                    break;
                }
            }
        }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            if (GameState.HumansPresent && !GameState.CombatAllowed)
            {
                ui.Warning();
                ui.Label("Paused: other players present");
            }

            ui.Separator();
            ui.Label("Atmosphere");
            LookRows(ui);

            ui.Tip("Holds the sky at a time you choose");
            ui.Toggle("Time of day", ref _cfg.TimeLock, ref _cfg.TimeKey);
            using (ui.Disabled(!_cfg.TimeLock))
            {
                ui.Slider("Hour", ref _cfg.Hour, 0f, 24f, 1, "h");
                ui.Tip("Game hours per real minute (0 holds the hour)");
                ui.Slider("Time speed", ref _cfg.TimeSpeed, 0f, 60f, 1, " h/min");
            }

            ui.Separator();
            ui.Tip("Your own weather (unticked parts follow the raid)");
            ui.Toggle("Weather", ref _cfg.Weather, ref _cfg.WeatherKey);
            using (ui.Disabled(!_cfg.Weather))
            {
                if (_presetItems == null)
                {
                    var names = new List<string> { RaidsOwn };
                    foreach (var p in Presets) names.Add(p.Name);
                    names.Add(Custom);
                    _presetItems = names.ToArray();
                }
                int pick = Array.IndexOf(_presetItems, _cfg.Preset);
                if (pick < 0) pick = _presetItems.Length - 1;
                if (ui.Dropdown("Preset", ref pick, _presetItems) && _presetItems[pick] != Custom) ApplyPreset(_presetItems[pick]);

                Part(ui, "Clouds", "Cloud cover", ref _cfg.OvClouds, ref _cfg.Clouds, -1f, 1.5f, 1f, 2, "", "-1 clear sky, 1 and up overcast");
                Part(ui, "Rain", "Rain amount", ref _cfg.OvRain, ref _cfg.Rain, 0f, 1f, 100f, 0, "%", null);
                Part(ui, "Fog", "Fog density", ref _cfg.OvFog, ref _cfg.Fog, 0f, 0.1f, 1000f, 1, "", "Raids use about 1 to 6");
                Part(ui, "Wind", "Wind strength", ref _cfg.OvWind, ref _cfg.Wind, 0f, 5f, 1f, 1, "", null);
            }

            ui.Separator();
            ui.Tip("Lightning strikes every so often");
            ui.Toggle("Lightning storm", ref _cfg.Storm);
            using (ui.Disabled(!_cfg.Storm))
            {
                ui.Tip("Average time between strikes");
                ui.Slider("Strike every", ref _cfg.StormEvery, 3f, 120f, 0, " s");
            }
            ui.Tip("Strikes lightning now");
            ui.Keybind("Strike key", ref _cfg.StrikeKey);
            if (ui.Button("Strike now")) { if (Allowed && GameCamera.Current != null) Lightning.Strike(GameCamera.Current, _cfg.Thunder); else MenuSystem.Toast("Lightning: only in raid"); }
            ui.Toggle("Bolts", ref _cfg.Bolts);
            ui.ColorPicker("Lightning color", ref _cfg.BoltColor);
            ui.Slider("Flash strength", ref _cfg.FlashStrength, 0f, 200f, 0, "%");
            ui.Tip("Silent if the game has no thunder sound loaded");
            ui.Slider("Thunder volume", ref _cfg.Thunder, 0f, 100f, 0, "%");

            ui.Separator();
            ui.Tip("Snow, leaves and foliage of a season (experimental)");
            int season = _cfg.Season > 0 ? _cfg.Season : _cfg.Winter ? SeasonNames.Length - 1 : 0;
            if (ui.Dropdown("Season", ref season, SeasonNames)) { _cfg.Season = season; _cfg.Winter = false; }

            ui.Separator();
            TintRows(ui, "Sky color", _cfg.Sky, "Tints the sky, day and night");
            using (ui.Disabled(!_cfg.Sky.On))
            {
                ui.Tip("Sky color glow toward the horizon (0 = hue only)");
                ui.Slider("Sky glow", ref _cfg.SkyGlow, 0f, 100f, 0, "");
            }
            TintRows(ui, "Cloud color", _cfg.CloudTint, null);
            TintRows(ui, "Sunlight color", _cfg.Light, "Sun and moon light, and their rays");
            ui.Tip("Light shafts through trees and windows");
            ui.Slider("Sun rays", ref _cfg.SunRays, 0f, 300f, 0, "%");
            TintRows(ui, "Ambient color", _cfg.Ambient, "The light that fills shadows");
            ui.Slider("Sky brightness", ref _cfg.SkyBrightness, 25f, 200f, 0, "%");
            ui.Slider("Sky contrast", ref _cfg.SkyContrast, 25f, 200f, 0, "%");
            ui.Tip("Night sky stars");
            ui.Slider("Stars", ref _cfg.Stars, 0f, 300f, 0, "%");

            ui.Separator();
            ui.Tip("Stars over the clouds all night");
            ui.Toggle("Always show stars", ref _cfg.StarsAlways);
            using (ui.Disabled(!_cfg.StarsAlways)) ui.Slider("Star amount", ref _cfg.StarAmount, 10f, 300f, 0, "%");
            ui.Tip("Northern lights at night");
            ui.Toggle("Aurora", ref _cfg.Aurora);
            using (ui.Disabled(!_cfg.Aurora))
            {
                ui.ColorPicker("Aurora color", ref _cfg.AuroraColor);
                ui.ColorPicker("Aurora top color", ref _cfg.AuroraTop);
                ui.Slider("Aurora strength", ref _cfg.AuroraStrength, 10f, 300f, 0, "%");
            }
            ui.Tip("A streak across the night sky now and then");
            ui.Toggle("Shooting stars", ref _cfg.Meteors);
            using (ui.Disabled(!_cfg.Meteors)) ui.Slider("Shooting star every", ref _cfg.MeteorEvery, 2f, 60f, 0, " s");
            TintRows(ui, "Moon color", _cfg.MoonTint, "The moon's own disc");
            ui.Slider("Moon size", ref _cfg.MoonSize, 25f, 300f, 0, "%");
            ui.Slider("Moon brightness", ref _cfg.MoonBrightness, 0f, 300f, 0, "%");
            ui.Tip("The glow around the moon");
            ui.Slider("Moon halo", ref _cfg.MoonHalo, 0f, 300f, 0, "%");

            ui.Separator();
            TintRows(ui, "Fog color", _cfg.FogTint, "Tints the distance haze and fog");
            ui.Tip("Extra haze and fog on top of the weather");
            ui.Slider("Fog thickness", ref _cfg.FogDensity, 0f, 300f, 0, "%");
            if (Bliss.Features.Cameras.LightVision.FogHidden && (_cfg.FogTint.On || Mathf.Abs(_cfg.FogDensity - 100f) > 0.5f))
            {
                ui.Warning();
                ui.Label("Thermal vision's No fog is hiding the fog");
            }
            ui.Tip("Fog in the fog color, day or night");
            ui.Toggle("Colored fog", ref _cfg.OwnFog);
            using (ui.Disabled(!_cfg.OwnFog))
            {
                ui.Tip("How far until the fog is mostly thick");
                ui.Slider("Fog distance", ref _cfg.OwnFogDistance, 10f, 1000f, 0, " m");
                ui.Tip("Clear air around you before the fog starts");
                ui.Slider("Fog start", ref _cfg.OwnFogStart, 0f, 100f, 0, " m");
                ui.Slider("Fog opacity", ref _cfg.OwnFogOpacity, 5f, 100f, 0, "%");
                ui.Tip("Fog brightness at night");
                ui.Slider("Fog glow", ref _cfg.OwnFogGlow, 0f, 100f, 0, "");
            }
            ui.Tip("Low fog that hugs the ground around you");
            ui.Toggle("Ground mist", ref _cfg.Mist);
            using (ui.Disabled(!_cfg.Mist))
            {
                ui.ColorPicker("Mist color", ref _cfg.MistColor);
                ui.Tip("How high the mist reaches");
                ui.Slider("Mist height", ref _cfg.MistHeight, 0.5f, 15f, 1, " m");
                ui.Slider("Mist thickness", ref _cfg.MistDensity, 10f, 400f, 0, "%");
            }
            ui.Tip("Back to the raid's own look");
            if (ui.Button("Reset sky and fog"))
            {
                _cfg.Sky.On = _cfg.CloudTint.On = _cfg.Light.On = _cfg.Ambient.On = _cfg.FogTint.On = _cfg.OwnFog = false;
                _cfg.MoonTint.On = _cfg.Mist = _cfg.StarsAlways = _cfg.Aurora = _cfg.Meteors = false;
                _cfg.SkyBrightness = _cfg.SkyContrast = _cfg.Stars = _cfg.FogDensity = 100f;
                _cfg.MoonSize = _cfg.MoonBrightness = _cfg.MoonHalo = _cfg.SunRays = 100f;
                MenuSystem.MarkDirty();
            }
        }

        private static void Part(Ui ui, string label, string sliderLabel, ref bool on, ref float value, float min, float max, float scale, int decimals, string suffix, string tip)
        {
            if (ui.Toggle(label, ref on)) _cfg.Preset = Custom;
            using (ui.Disabled(!on))
            {
                float v = value * scale;
                if (tip != null) ui.Tip(tip);
                if (ui.Slider(sliderLabel, ref v, min * scale, max * scale, decimals, suffix)) { value = v / scale; _cfg.Preset = Custom; }
            }
        }

        private static void TintRows(Ui ui, string label, Tint t, string tip)
        {
            if (tip != null) ui.Tip(tip);
            ui.Toggle(label, ref t.On);
            using (ui.Disabled(!t.On))
            {
                string what = label.Replace(" color", "");
                ui.ColorPicker(what + " tint", ref t.Color);
                ui.Slider(what + " strength", ref t.Strength, 0f, 100f, 0, "%");
            }
        }
    }
}

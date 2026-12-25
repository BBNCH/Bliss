using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Bliss.Core;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.Interactive;
using HarmonyLib;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using SPTushonka.Reflection.Patching;
using UnityEngine;
using UnityEngine.Rendering;

namespace Bliss.Features.Esp
{
    [Order(40)]
    public sealed class ChamsFeature : Feature
    {
        public enum Style { Hologram, Glossy, Phantom, Solid }

        public sealed class Group
        {
            public bool Enabled;
            public Style Style = Style.Hologram;
            public Color Color;
            public Color Hidden;
            public bool ThroughWalls = true;
            public bool Scanlines;
            public bool Weapons;
            public float Opacity = 0.85f;
        }

        public sealed class Config
        {
            public bool Master;
            public KeyCode ToggleKey = KeyCode.None;
            public float MaxDistance = 300f;
            public Group Self = new Group { Enabled = true, Color = Hex.Parse("#E6CCF5"), ThroughWalls = false };
            public Group Enemies = new Group { Enabled = true, Color = Hex.Parse("#7FD3E0"), Hidden = Hex.Parse("#E7A6C8") };
            public Group Corpses = new Group { Enabled = false, Color = Hex.Parse("#C8C8C8"), Hidden = Hex.Parse("#8C8C8C") };
        }

        private readonly Config _cfg = new Config();
        private static ChamsFeature _instance;

        public static Color SelfColor => _instance != null ? _instance._cfg.Self.Color : DefaultSelf;
        private static readonly Color DefaultSelf = Hex.Parse("#E6CCF5");

        public ChamsFeature() { _instance = this; }
        public override string Id => "chams";
        public override object Settings => _cfg;
        public override string MenuCard => "Visuals";
        public override int MenuOrder => 1;

        public override void ListActive(System.Collections.Generic.List<string> into)
        {
            if (_cfg.Master && (_cfg.Self.Enabled || (_cfg.Enemies.Enabled && GameState.CombatAllowed))) into.Add("chams");
            if (_cfg.Master && _cfg.Corpses.Enabled) into.Add("corpse chams");
        }

        private Shader _shader;
        private Material _composite;
        private bool _failed;

        private Shader _invisibleShader;
        private Material _invisible;
        private readonly Dictionary<Renderer, Material[]> _originals = new Dictionary<Renderer, Material[]>();

        private ScreenPasses.Layer _onMain, _onScope;
        private static readonly int ID_RT = Shader.PropertyToID("_BlissChamsRT");

        private readonly Dictionary<Material, Material>[] _copies =
            { new Dictionary<Material, Material>(), new Dictionary<Material, Material>(), new Dictionary<Material, Material>() };

        private Group GroupOf(int g) => g == 0 ? _cfg.Self : g == 1 ? _cfg.Enemies : _cfg.Corpses;

        private sealed class Tracked
        {
            public int Group;
            public float NextScan;
            public readonly List<Renderer> All = new List<Renderer>();
            public readonly List<Material[]> Mats = new List<Material[]>();
            public readonly List<Material[]> Real = new List<Material[]>();
            public readonly List<bool[]> Clear = new List<bool[]>();
            public readonly List<CollimatorSight> Reticles = new List<CollimatorSight>();
            public bool Seen;
            public readonly HashSet<Renderer> Hidden = new HashSet<Renderer>();
        }

        private readonly Dictionary<Component, Tracked> _players = new Dictionary<Component, Tracked>();
        private readonly List<Renderer> _scan = new List<Renderer>(64);
        private readonly List<Material> _shared = new List<Material>(8);
        private readonly HashSet<Renderer> _noOcclusion = new HashSet<Renderer>();
        private readonly List<Component> _drop = new List<Component>();
        private readonly List<Corpse> _corpses = new List<Corpse>(32);
        private float _nextCorpses;
        private GameWorld _world;

        private readonly HashSet<Corpse> _unculled = new HashSet<Corpse>();
        private static readonly HashSet<LootItem> _reculled = new HashSet<LootItem>();
        private static bool _registering;

        public override void Init() => Hooks.Enable(new CorpseCullingPatch());

        private sealed class CorpseCullingPatch : ModulePatch
        {
            protected override MethodBase GetTargetMethod() =>
                AccessTools.Method(typeof(LootItem), nameof(LootItem.RegisterInCullingObject), Type.EmptyTypes);

            [PatchPostfix]
            private static void Postfix(LootItem __instance)
            {
                try { if (!_registering && __instance is Corpse) _reculled.Add(__instance); }
                catch (Exception ex) { Log.ErrorOnce("chams.register", ex); }
            }
        }

        private void Uncull(Corpse c)
        {
            bool again = _reculled.Remove(c);
            if (c.CullingObject == null || (_unculled.Contains(c) && !again)) return;
            try { c.UnregisterFromCullingObject(); _unculled.Add(c); }
            catch (Exception ex) { Log.ErrorOnce("chams.uncull", ex); }
        }

        private void Recull(Corpse c)
        {
            if (!_unculled.Remove(c) || c == null) return;
            _registering = true;
            try { c.RegisterInCullingObject(); }
            catch (Exception ex) { Log.ErrorOnce("chams.recull", ex); }
            finally { _registering = false; }
        }

        // Frame

        public override void LateUpdate()
        {
            if (Hotkey.Down(_cfg.ToggleKey)) { _cfg.Master = !_cfg.Master; MenuSystem.MarkDirty(); }

            if (GameState.World != _world) { ForgetAll(); _world = GameState.World; }
            if (!GameState.InRaid || !_cfg.Master || _failed || GameState.Panic) { if (_players.Count > 0) ForgetAll(); return; }
            if (!EnsureResources()) return;

            try { Build(); }
            catch (Exception ex) { Log.ErrorOnce("chams.build", ex); }
        }

        private bool EnsureResources()
        {
            if (_shader != null) return true;
            _shader = BlissAssets.Get<Shader>("chams");
            if (_shader == null || !_shader.isSupported)
            {
                Log.Warn("Chams shader missing or unsupported; chams off.");
                _failed = true; _shader = null;
                return false;
            }
            _composite = new Material(_shader) { name = "Bliss.ChamsComposite", hideFlags = HideFlags.DontUnloadUnusedAsset };
            _invisibleShader = BlissAssets.Get<Shader>("invisible");
            if (_invisibleShader != null && _invisibleShader.isSupported)
                _invisible = new Material(_invisibleShader) { name = "Bliss.Invisible", hideFlags = HideFlags.DontUnloadUnusedAsset };
            else Log.Warn("Invisible shader missing; self chams will cover your body instead of being see-through.");
            _onMain = (cmd, cam, dst, w, h) => Record(cmd, cam, dst, w, h, true);
            _onScope = (cmd, cam, dst, w, h) => Record(cmd, cam, dst, w, h, false);
            return true;
        }

        private void Build()
        {
            var cam = GameCamera.Current;
            if (cam == null) return;

            _scanBudget = ScansPerFrame;
            foreach (var t in _players.Values) t.Seen = false;
            if (_selfOn != _cfg.Self.Enabled) { _selfOn = _cfg.Self.Enabled; Rescan(); }
            if (GameState.Local != null) Touch(GameState.Local, 0);
            if (_cfg.Enemies.Enabled && GameState.CombatAllowed)
                foreach (var s in GameState.Players)
                    if (s.Player != null && s.Distance <= _cfg.MaxDistance) Touch(s.Player, 1);
            if (_cfg.Corpses.Enabled)
            {
                if (Time.unscaledTime >= _nextCorpses) { _nextCorpses = Time.unscaledTime + 1f; FindCorpses(); }
                Vector3 eye = cam.transform.position;
                float max2 = _cfg.MaxDistance * _cfg.MaxDistance;
                foreach (var c in _corpses)
                    if (c != null && c.PlayerBody != null && ((Vector3)c.transform.position - eye).sqrMagnitude <= max2) { Uncull(c); Touch(c, 2); }
            }

            _drop.Clear();
            foreach (var kv in _players) if (kv.Key == null || !kv.Value.Seen) _drop.Add(kv.Key);
            foreach (var p in _drop) Forget(p);
            if (_players.Count == 0) return;

            UpdateMaterials();
            ScreenPasses.Main.Set(ScreenPasses.Chams, _onMain);
            ScreenPasses.Scope.Set(ScreenPasses.Chams, _onScope);
        }

        private bool _selfOn;

        private struct Draw { public Renderer R; public Material[] Mats; public bool[] Clear; }
        private readonly List<Draw> _draws = new List<Draw>(512);

        private void Record(CommandBuffer cmd, Camera cam, RenderTargetIdentifier dst, int w, int h, bool self)
        {
            _draws.Clear();
            bool any = self && _cfg.Self.Enabled, others = false;
            GeometryUtility.CalculateFrustumPlanes(cam, _planes);
            foreach (var kv in _players)
            {
                var t = kv.Value;
                if (t.Group == 0 ? !self : !InView(kv.Key)) continue;
                for (int i = 0; i < t.All.Count; i++)
                {
                    var r = t.All[i];
                    if (!Drawable(r)) continue;
                    _draws.Add(new Draw { R = r, Mats = t.Mats[i], Clear = t.Clear[i] });
                    others |= t.Group != 0;
                }
            }
            if (_draws.Count == 0 || !(any || others)) return;

            CameraGlobals.Write(cmd, cam, w, h);
            cmd.GetTemporaryRT(ID_RT, w, h, 24, FilterMode.Bilinear, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Default, 4);
            cmd.SetRenderTarget(ID_RT);
            cmd.ClearRenderTarget(true, true, Color.clear);

            for (int i = 0; i < _draws.Count; i++)
            {
                var d = _draws[i];
                for (int sm = 0; sm < d.Mats.Length; sm++) if (!d.Clear[sm]) cmd.DrawRenderer(d.R, _composite, sm, 0);
            }

            for (int i = 0; i < _draws.Count; i++)
            {
                var d = _draws[i];
                for (int sm = 0; sm < d.Mats.Length; sm++)
                    if (d.Mats[sm] != null) cmd.DrawRenderer(d.R, d.Mats[sm], sm, 1);
            }

            cmd.Blit(ID_RT, dst, _composite, 2);
            cmd.ReleaseTemporaryRT(ID_RT);
            if (self && others) DrawReticles(cmd, cam, dst);
        }

        // Reticle on top

        private void DrawReticles(CommandBuffer cmd, Camera cam, RenderTargetIdentifier dst)
        {
            var me = GameState.Local;
            if (me == null || !_players.TryGetValue(me, out var t) || t.Reticles.Count == 0) return;
            bool set = false;
            foreach (var s in t.Reticles)
            {
                if (s == null || !s.isActiveAndEnabled) continue;
                var r = s.Renderer;
                var m = s.Material;
                if (r == null || m == null) continue;
                if (!set)
                {
                    set = true;
                    cmd.SetRenderTarget(dst);
                    cmd.SetViewProjectionMatrices(cam.worldToCameraMatrix, cam.nonJitteredProjectionMatrix);
                }
                cmd.DrawRenderer(r, m, 0, 0);
            }
        }

        private static readonly Il2CppStructArray<Plane> _planes = new Il2CppStructArray<Plane>(6);

        private static bool InView(Component p)
        {
            if (p == null) return false;
            var at = p is Corpse c && c.TrackableTransform != null ? c.TrackableTransform : p.transform;
            return GeometryUtility.TestPlanesAABB(_planes, new Bounds(at.position + Vector3.up, Vector3.one * 5f));
        }

        private static bool Drawable(Renderer r) =>
            r != null && r.isVisible && r.enabled && !r.forceRenderingOff &&
            r.shadowCastingMode != ShadowCastingMode.ShadowsOnly && r.gameObject.activeInHierarchy;

        private void FindCorpses()
        {
            _corpses.Clear();
            var list = GameState.World?.LootItems;
            if (list == null) return;
            for (int i = 0; i < list.Count; i++)
                if (list.GetByIndex(i) is Corpse c && c != null) _corpses.Add(c);
        }

        private const int ScansPerFrame = 6;
        private int _scanBudget;

        private void Touch(Component p, int group)
        {
            if (!_players.TryGetValue(p, out var t)) _players[p] = t = new Tracked { Group = group };
            t.Seen = true;
            float now = Time.unscaledTime;
            if (now < t.NextScan && t.Group == group) return;
            if (_scanBudget <= 0) return;
            _scanBudget--;
            if (t.Group != group) t.Real.Clear();
            t.Group = group;
            float wait = 0.5f;
            if (group == 2) wait = 3f;
            else try { if (GameState.Local != null && (p.transform.position - GameState.Local.Transform.position).sqrMagnitude > 50f * 50f) wait = 1.5f; } catch { }
            t.NextScan = now + wait + UnityEngine.Random.value * 0.25f;
            Scan(p, t);
        }

        private void Scan(Component key, Tracked t)
        {
            _prev.Clear();
            if (t.Real.Count == t.All.Count && t.Mats.Count == t.All.Count)
                for (int i = 0; i < t.All.Count; i++) if (t.All[i] != null) _prev[t.All[i]] = i;
            _prevMats.Clear(); _prevMats.AddRange(t.Mats);
            _prevReal.Clear(); _prevReal.AddRange(t.Real);
            _prevClear.Clear(); _prevClear.AddRange(t.Clear);
            t.All.Clear(); t.Mats.Clear(); t.Real.Clear(); t.Clear.Clear(); t.Reticles.Clear();
            var player = key as Player;
            var corpse = key as Corpse;
            var body = player != null ? player.PlayerBody : corpse != null ? corpse.PlayerBody : null;
            if (body == null) return;
            var g = GroupOf(t.Group);

            _scan.Clear();
            _bodyScan.Clear();
            body.GetRenderersNonAlloc(_bodyScan);
            int bodyCount = _bodyScan.Count;
            for (int i = 0; i < bodyCount; i++) _scan.Add(_bodyScan[i]);

            _seen.Clear();
            for (int i = 0; i < bodyCount; i++) if (_scan[i] != null) _seen.Add(_scan[i]);
            var hands = player != null ? player.HandsController?.ControllerGameObject : null;
            if (hands != null)
            {
                Bridge.Find(hands, false, _handsScan);
                foreach (var r in _handsScan) if (r != null && _seen.Add(r)) _scan.Add(r);
            }

            _wasHidden.Clear();
            _wasHidden.UnionWith(t.Hidden);
            t.Hidden.Clear();

            for (int k = 0; k < _scan.Count; k++)
            {
                var r = _scan[k];
                if (r == null || r is LineRenderer || r is TrailRenderer || r is ParticleSystemRenderer) continue;
                bool weapon = k >= bodyCount || IsWeapon(r);
                bool colored = (g.Weapons || !weapon) && (t.Group != 0 || _cfg.Self.Enabled);

                Material[] real, mats;
                bool[] clear;
                if (_prev.TryGetValue(r, out int was) && SameMaterials(r, _prevReal[was]) && Colored(_prevMats[was]) == colored)
                {
                    real = _prevReal[was]; mats = _prevMats[was]; clear = _prevClear[was];
                }
                else
                {
                    real = RealMaterials(r);
                    if (real == null || real.Length == 0) continue;
                    mats = new Material[real.Length];
                    clear = new bool[real.Length];
                    for (int i = 0; i < mats.Length; i++)
                    {
                        var glass = weapon ? GlassOf(real[i]) : Glass.None;
                        clear[i] = glass == Glass.Clear;
                        mats[i] = colored && glass == Glass.None && real[i] != null ? CopyFor(real[i], t.Group) : null;
                    }
                }
                t.All.Add(r); t.Mats.Add(mats); t.Real.Add(real); t.Clear.Add(clear);
                if (t.Group == 0 && weapon && clear[0] && r.TryGetComponent<CollimatorSight>(out var sight)) t.Reticles.Add(sight);

                if (t.Group == 0 && colored && _invisible != null) { Hide(r, real, mats); t.Hidden.Add(r); }

                if (t.Group != 0 && r.allowOcclusionWhenDynamic) { r.allowOcclusionWhenDynamic = false; _noOcclusion.Add(r); }
            }

            foreach (var r in _wasHidden) if (!t.Hidden.Contains(r)) Unhide(r);
        }

        // Sight glass

        private enum Glass { None, Clear, Lens }

        private static Glass GlassOf(Material m)
        {
            if (m == null || m.shader == null) return Glass.None;
            string shader = m.shader.name;
            if (shader == "CW FX/Collimator") return Glass.Clear;
            if (shader.StartsWith("CW FX/", StringComparison.Ordinal)) return Glass.Lens;
            return m.renderQueue > 2500 ? Glass.Clear : Glass.None;
        }

        private readonly HashSet<Renderer> _wasHidden = new HashSet<Renderer>();
        private readonly Dictionary<Renderer, int> _prev = new Dictionary<Renderer, int>(128);
        private readonly List<Material[]> _prevMats = new List<Material[]>(128), _prevReal = new List<Material[]>(128);
        private readonly List<bool[]> _prevClear = new List<bool[]>(128);

        private bool SameMaterials(Renderer r, Material[] real)
        {
            Bridge.Materials(r, _shared);
            if (real == null || _shared.Count != real.Length) return false;
            for (int i = 0; i < real.Length; i++)
            {
                var m = _shared[i];
                if (m == real[i]) continue;
                if (m != null && m == _invisible) continue;
                return false;
            }
            return true;
        }

        private static bool Colored(Material[] mats)
        {
            for (int i = 0; i < mats.Length; i++) if (mats[i] != null) return true;
            return false;
        }

        private Material[] RealMaterials(Renderer r)
        {
            Bridge.Materials(r, _shared);
            if (_shared.Count == 0) return null;
            _originals.TryGetValue(r, out var stored);
            var real = new Material[_shared.Count];
            for (int i = 0; i < real.Length; i++)
            {
                var m = _shared[i];
                bool ours = m != null && _invisibleShader != null && m.shader == _invisibleShader;
                real[i] = ours ? (stored != null && i < stored.Length ? stored[i] : null) : m;
            }
            return real;
        }

        private void Hide(Renderer r, Material[] real, Material[] mats)
        {
            _originals[r] = real;
            Bridge.Materials(r, _shared);
            bool allOurs = _shared.Count == real.Length;
            for (int i = 0; allOurs && i < _shared.Count; i++) allOurs = _shared[i] == Shown(real[i], mats[i]);
            if (allOurs) return;
            var inv = new Material[real.Length];
            for (int i = 0; i < inv.Length; i++) inv[i] = Shown(real[i], mats[i]);
            r.sharedMaterials = inv;
        }

        private Material Shown(Material real, Material mat) => mat != null || real == null ? _invisible : real;

        private void Unhide(Renderer r)
        {
            if (r != null && _originals.TryGetValue(r, out var orig)) r.sharedMaterials = orig;
            _originals.Remove(r);
        }

        private readonly HashSet<Renderer> _seen = new HashSet<Renderer>();
        private readonly List<Renderer> _handsScan = new List<Renderer>(32);
        private readonly Il2CppSystem.Collections.Generic.List<Renderer> _bodyScan = new Il2CppSystem.Collections.Generic.List<Renderer>();

        private static readonly Dictionary<Renderer, bool> _isWeapon = new Dictionary<Renderer, bool>(1024);

        private static bool IsWeapon(Renderer r)
        {
            if (_isWeapon.TryGetValue(r, out bool w)) return w;
            w = false;
            for (Transform x = r.transform; x != null; x = x.parent)
            {
                string n = x.name;
                if (n.IndexOf("weapon", StringComparison.OrdinalIgnoreCase) >= 0) { w = true; break; }
                if (n.StartsWith("Player", StringComparison.Ordinal) || n.StartsWith("Bot", StringComparison.Ordinal)) break;
            }
            if (_isWeapon.Count > 8192) _isWeapon.Clear();
            _isWeapon[r] = w;
            return w;
        }

        public static void Release(Component p)
        {
            try { _instance?.Forget(p); }
            catch (Exception ex) { Log.ErrorOnce("chams.release", ex); }
        }

        private void Forget(Component p)
        {
            if (!ReferenceEquals(p, null) && _players.TryGetValue(p, out var t))
            {
                foreach (var r in t.All)
                    if (_noOcclusion.Remove(r) && r != null) r.allowOcclusionWhenDynamic = true;
                foreach (var r in t.Hidden) Unhide(r);
            }
            if (p is Corpse c) Recull(c);
            _players.Remove(p);
        }

        private void ForgetAll()
        {
            foreach (var c in _unculled.ToArray()) Recull(c);
            _unculled.Clear();
            _reculled.Clear();
            foreach (var kv in _originals) if (kv.Key != null) kv.Key.sharedMaterials = kv.Value;
            _originals.Clear();
            foreach (var r in _noOcclusion) if (r != null) r.allowOcclusionWhenDynamic = true;
            _noOcclusion.Clear();
            _players.Clear();
            _isWeapon.Clear();
            _prev.Clear(); _prevMats.Clear(); _prevReal.Clear(); _prevClear.Clear(); _draws.Clear();
            foreach (var d in _copies)
            {
                foreach (var m in d.Values) if (m != null) UnityEngine.Object.Destroy(m);
                d.Clear();
            }
        }

        // Materials

        private static readonly int ID_MainTex = Shader.PropertyToID("_MainTex");
        private static readonly int ID_BumpMap = Shader.PropertyToID("_BumpMap");
        private static readonly int ID_VisColor = Shader.PropertyToID("_VisColor");
        private static readonly int ID_VisRim = Shader.PropertyToID("_VisRim");
        private static readonly int ID_HidColor = Shader.PropertyToID("_HidColor");
        private static readonly int ID_HidRim = Shader.PropertyToID("_HidRim");
        private static readonly int ID_RimPower = Shader.PropertyToID("_RimPower");
        private static readonly int ID_RimStrength = Shader.PropertyToID("_RimStrength");
        private static readonly int ID_Detail = Shader.PropertyToID("_Detail");
        private static readonly int ID_Shade = Shader.PropertyToID("_Shade");
        private static readonly int ID_Brightness = Shader.PropertyToID("_Brightness");
        private static readonly int ID_Scan = Shader.PropertyToID("_Scan");
        private static readonly int ID_BumpStrength = Shader.PropertyToID("_BumpStrength");
        private static readonly int ID_RimBump = Shader.PropertyToID("_RimBump");
        private static readonly int ID_Gloss = Shader.PropertyToID("_Gloss");
        private static readonly int ID_GlossPower = Shader.PropertyToID("_GlossPower");
        private static readonly int ID_RimSat = Shader.PropertyToID("_RimSat");

        private Material CopyFor(Material original, int group)
        {
            var d = _copies[group];
            if (d.TryGetValue(original, out var m) && m != null) return m;
            m = new Material(_shader) { name = "Bliss Chams (" + original.name + ")", hideFlags = HideFlags.DontSave };
            if (original.HasProperty(ID_MainTex))
            {
                m.SetTexture(ID_MainTex, original.GetTexture(ID_MainTex));
                m.SetTextureScale(ID_MainTex, original.GetTextureScale(ID_MainTex));
                m.SetTextureOffset(ID_MainTex, original.GetTextureOffset(ID_MainTex));
            }
            if (original.HasProperty(ID_BumpMap)) m.SetTexture(ID_BumpMap, original.GetTexture(ID_BumpMap));
            d[original] = m;
            ApplyStyle(m, GroupOf(group), group == 0);
            return m;
        }

        private readonly Group[] _styled = { new Group(), new Group(), new Group() };
        private readonly int[] _styledCount = new int[3];

        private void UpdateMaterials()
        {
            for (int g = 0; g < _copies.Length; g++)
            {
                var grp = GroupOf(g);
                var was = _styled[g];
                if (_styledCount[g] == _copies[g].Count && Same(was, grp)) continue;
                foreach (var m in _copies[g].Values) if (m != null) ApplyStyle(m, grp, g == 0);
                was.Style = grp.Style; was.Color = grp.Color; was.Hidden = grp.Hidden;
                was.ThroughWalls = grp.ThroughWalls; was.Scanlines = grp.Scanlines; was.Opacity = grp.Opacity;
                _styledCount[g] = _copies[g].Count;
            }
        }

        private static bool Same(Group a, Group b) =>
            a.Style == b.Style && a.Color == b.Color && a.Hidden == b.Hidden && a.ThroughWalls == b.ThroughWalls &&
            a.Scanlines == b.Scanlines && a.Opacity == b.Opacity;

        private static void ApplyStyle(Material m, Group g, bool self)
        {
            Color c = g.Color, h = g.Hidden;
            Color fill, hfill;
            float power, strength, detail, shade, bright = 1f, bump = 0.35f, rimBump = 0.2f, gloss = 0f, glossPower = 24f;
            float rimScale = 1f;
            float rimSat = 1f;
            switch (g.Style)
            {
                default:
                    float a = Covered(g.Opacity, 0.8f);
                    fill = Deep(c, 0.05f, a); hfill = Deep(h, 0.14f, Mathf.Min(1f, a + 0.05f));
                    power = 1.8f; strength = 1f; rimScale = 0.65f; rimSat = 2.2f;
                    detail = 0.08f; shade = 0.2f; bump = 0.35f; rimBump = 0.3f;
                    break;
                case Style.Solid:
                    float sa = Covered(g.Opacity, 0.3f);
                    fill = Deep(c, 0.07f, sa); hfill = Deep(h, 0.14f, Mathf.Min(1f, sa + 0.05f));
                    power = 1.8f; strength = 1f; rimScale = 0.65f; rimSat = 2.2f;
                    detail = 0.08f; shade = 0.2f; bump = 0.35f; rimBump = 0.3f;
                    break;
                case Style.Glossy:
                    fill = Deep(c, 0.07f, g.Opacity); hfill = Deep(h, 0.14f, Mathf.Min(1f, g.Opacity + 0.05f));
                    power = 3.6f; strength = 2f; detail = 0.12f; shade = 0.45f;
                    bump = 0.35f; rimBump = 0.2f; gloss = 0.6f; glossPower = 28f;
                    break;
                case Style.Phantom:
                    fill = Deep(c, 0.09f, g.Opacity * 0.4f); hfill = Deep(h, 0.14f, g.Opacity * 0.45f);
                    power = 1.8f; strength = 1f; rimScale = 0.7f; rimSat = 2.2f;
                    detail = 0.05f; shade = 0.15f; bump = 0.35f; rimBump = 0.3f;
                    break;
            }

            m.SetColor(ID_VisColor, fill);
            m.SetColor(ID_VisRim, Scaled(c, rimScale));
            bool hidden = !self && g.ThroughWalls;
            m.SetColor(ID_HidColor, hidden ? hfill : Color.clear);
            m.SetColor(ID_HidRim, hidden ? Scaled(h, Mathf.Max(rimScale, 0.8f)) : Color.clear);
            m.SetFloat(ID_RimPower, power);
            m.SetFloat(ID_RimStrength, strength);
            m.SetFloat(ID_Detail, detail);
            m.SetFloat(ID_Shade, shade);
            m.SetFloat(ID_Brightness, bright);
            m.SetFloat(ID_Scan, g.Scanlines ? 0.35f : 0f);
            m.SetFloat(ID_BumpStrength, bump);
            m.SetFloat(ID_RimBump, rimBump);
            m.SetFloat(ID_Gloss, gloss);
            m.SetFloat(ID_GlossPower, glossPower);
            m.SetFloat(ID_RimSat, rimSat);
        }

        private static float Covered(float opacity, float share) => 1f - (1f - opacity) * share;

        private static Color Scaled(Color c, float k) => new Color(c.r * k, c.g * k, c.b * k, c.a);

        private static Color Deep(Color c, float v, float a)
        {
            Color.RGBToHSV(c, out float hue, out float sat, out _);
            var d = Color.HSVToRGB(hue, Mathf.Clamp01(sat * 1.8f), v);
            d.a = a;
            return d;
        }

        // Menu

        private static readonly string[] StyleNames = { "Hologram", "Glossy", "Phantom", "Solid" };
        private const string StyleTip =
            "Hologram: glowing edges\nGlossy: shine and outline\nPhantom: see-through\nSolid: hologram you can't see through";

        public override void DrawMenu(Ui ui)
        {
            ui.Separator();
            ui.Toggle("Chams", ref _cfg.Master, ref _cfg.ToggleKey);
            using (ui.Disabled(!_cfg.Master))
            {
                ui.Toggle("Self chams", ref _cfg.Self.Enabled);
                using (ui.Disabled(!_cfg.Self.Enabled))
                {
                    int s = (int)_cfg.Self.Style;
                    ui.Tip(StyleTip);
                    if (ui.Dropdown("Self style", ref s, StyleNames)) _cfg.Self.Style = (Style)s;
                    ui.ColorPicker("Self color", ref _cfg.Self.Color);
                    ui.Slider("Self opacity", ref _cfg.Self.Opacity, 0.2f, 1f, 2, "");
                    ui.Toggle("Self scanlines", ref _cfg.Self.Scanlines);
                    if (ui.Toggle("Self weapon", ref _cfg.Self.Weapons)) Rescan();
                }

                ui.Toggle("Player chams", ref _cfg.Enemies.Enabled);
                using (ui.Disabled(!_cfg.Enemies.Enabled))
                {
                    int s = (int)_cfg.Enemies.Style;
                    ui.Tip(StyleTip);
                    if (ui.Dropdown("Player style", ref s, StyleNames)) _cfg.Enemies.Style = (Style)s;
                    ui.ColorPicker("Visible color", ref _cfg.Enemies.Color);
                    ui.Toggle("Through walls", ref _cfg.Enemies.ThroughWalls);
                    using (ui.Disabled(!_cfg.Enemies.ThroughWalls)) ui.ColorPicker("Hidden color", ref _cfg.Enemies.Hidden);
                    ui.Slider("Player opacity", ref _cfg.Enemies.Opacity, 0.2f, 1f, 2, "");
                    ui.Toggle("Player scanlines", ref _cfg.Enemies.Scanlines);
                    if (ui.Toggle("Player weapons", ref _cfg.Enemies.Weapons)) Rescan();
                    ui.Slider("Chams distance", ref _cfg.MaxDistance, 25f, 1000f, 0, "m");
                }

                ui.Tip("Dead bodies to loot");
                ui.Toggle("Corpse chams", ref _cfg.Corpses.Enabled);
                using (ui.Disabled(!_cfg.Corpses.Enabled))
                {
                    int s = (int)_cfg.Corpses.Style;
                    ui.Tip(StyleTip);
                    if (ui.Dropdown("Corpse style", ref s, StyleNames)) _cfg.Corpses.Style = (Style)s;
                    ui.ColorPicker("Corpse color", ref _cfg.Corpses.Color);
                    ui.Toggle("Corpses through walls", ref _cfg.Corpses.ThroughWalls);
                    using (ui.Disabled(!_cfg.Corpses.ThroughWalls)) ui.ColorPicker("Corpse hidden color", ref _cfg.Corpses.Hidden);
                    ui.Slider("Corpse opacity", ref _cfg.Corpses.Opacity, 0.2f, 1f, 2, "");
                }
            }
        }

        private void Rescan() { foreach (var t in _players.Values) { t.NextScan = 0f; t.Real.Clear(); } }
    }
}

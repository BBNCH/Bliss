using System;
using System.Collections.Generic;
using Bliss.Core;
using Bliss.Features.Hud;
using Bliss.Game;
using Bliss.Menu;
using Bliss.Render;
using EFT;
using EFT.Ballistics;
using HarmonyLib;
using TMPro;
using UnityEngine;

namespace Bliss.Features.Combat
{
    [Phase(8)]
    public sealed class CombatFeedbackFeature : Feature
    {
        public sealed class Config
        {
            public bool HitMarkers = true;
            public float MarkerSize = 8f;
            public float MarkerGap = 5f;
            public float MarkerThickness = 2f;
            public float MarkerTime = 0.35f;
            public bool HitSound;
            public float HitVolume = 50f;
            public bool DamageNumbers = true;
            public float NumberSize = 14f;
            public float NumberTime = 1f;
            public bool KillFeed = true;
            public bool OnlyMine;
            public float FeedLines = 6f;
            public float FeedTime = 8f;
            public float FeedSize = 12f;
            public Color HitColor = Hex.Parse("#FFFFFF");
            public Color HeadColor = Hex.Parse("#FFD35A");
            public Color KillColor = Hex.Parse("#FF4D4D");
            public Color ArmorColor = Hex.Parse("#8FB6FF");
        }

        private static readonly Config _cfg = new Config();
        public override string Id => "combat";
        public override object Settings => _cfg;
        public override string MenuCard => "Combat";

        private enum HitKind { Armor, Body, Head, Kill }

        private static readonly EBodyPart[] Parts =
            { EBodyPart.Head, EBodyPart.Chest, EBodyPart.Stomach, EBodyPart.LeftArm, EBodyPart.RightArm, EBodyPart.LeftLeg, EBodyPart.RightLeg };

        public override void Init()
        {
            try
            {
                var m = AccessTools.Method(typeof(Player), "ApplyShot");
                if (m == null) Log.Error("Combat: Player.ApplyShot not found");
                else Plugin.Harmony.Patch(m, prefix: new HarmonyMethod(typeof(CombatFeedbackFeature), nameof(ShotPrefix)),
                    postfix: new HarmonyMethod(typeof(CombatFeedbackFeature), nameof(ShotPostfix)));
            }
            catch (Exception ex) { Log.ErrorOnce("combat.patch", ex); }
            try { Player.OnPlayerDeadStatic += OnDeath; }
            catch (Exception ex) { Log.ErrorOnce("combat.death", ex); }
            MakeSounds();
        }

        public override void ListActive(List<string> into)
        {
            if (_cfg.HitMarkers) into.Add("hit markers");
            if (_cfg.DamageNumbers) into.Add("damage numbers");
            if (_cfg.KillFeed) into.Add("kill feed");
        }

        // Hits

        private struct HitState { public bool Valid; public float Before; }

        private static float TotalHealth(EFT.HealthSystem.IHealthController hc)
        {
            float sum = 0f;
            foreach (var p in Parts) sum += hc.GetBodyPartHealth(p, false).Current;
            return sum;
        }

        private static void ShotPrefix(Player __instance, DamageInfo damageInfo, out HitState __state)
        {
            __state = default;
            if (!_cfg.HitMarkers && !_cfg.DamageNumbers && !_cfg.HitSound) return;
            try
            {
                var me = GameState.Local;
                if (me == null || ReferenceEquals(__instance, me) || !ReferenceEquals(damageInfo.Player?.iPlayer, me)) return;
                var hc = __instance.HealthController;
                if (hc == null || !hc.IsAlive) return;
                __state = new HitState { Valid = true, Before = TotalHealth(hc) };
            }
            catch (Exception ex) { Log.ErrorOnce("combat.hit.pre", ex); }
        }

        private static void ShotPostfix(Player __instance, DamageInfo damageInfo, EBodyPart bodyPartType, HitState __state)
        {
            if (!__state.Valid) return;
            try
            {
                var hc = __instance.HealthController;
                float dealt = Mathf.Max(0f, __state.Before - TotalHealth(hc));
                HitKind kind = !hc.IsAlive ? HitKind.Kill : dealt < 0.05f ? HitKind.Armor : bodyPartType == EBodyPart.Head ? HitKind.Head : HitKind.Body;
                OnHit(__instance, damageInfo.HitPoint, dealt, kind);
            }
            catch (Exception ex) { Log.ErrorOnce("combat.hit.post", ex); }
        }

        private static float _markerAt = -10f;
        private static HitKind _markerKind;

        private sealed class Number
        {
            public Player Victim;
            public Vector3 Pos;
            public float Value, At, Jitter;
            public HitKind Kind;
        }

        private static readonly List<Number> _numbers = new List<Number>();

        private static void OnHit(Player victim, Vector3 point, float dealt, HitKind kind)
        {
            float now = Time.unscaledTime;
            if (now - _markerAt > _cfg.MarkerTime || kind >= _markerKind) _markerKind = kind;
            _markerAt = now;
            if (_cfg.HitSound) PlaySound(kind);

            if (!_cfg.DamageNumbers) return;
            for (int i = _numbers.Count - 1; i >= 0; i--)
            {
                var n = _numbers[i];
                if (n.Victim != victim || now - n.At > 0.35f) continue;
                n.Value += dealt;
                n.At = now;
                n.Pos = point;
                if (kind > n.Kind) n.Kind = kind;
                return;
            }
            if (_numbers.Count >= 32) _numbers.RemoveAt(0);
            _numbers.Add(new Number { Victim = victim, Pos = point, Value = dealt, At = now, Kind = kind, Jitter = UnityEngine.Random.Range(-10f, 10f) });
        }

        private static Color ColorOf(HitKind k) =>
            k == HitKind.Kill ? _cfg.KillColor : k == HitKind.Head ? _cfg.HeadColor : k == HitKind.Armor ? _cfg.ArmorColor : _cfg.HitColor;

        // Sound

        private static AudioSource _audio;
        private static AudioClip _clipHit, _clipHead, _clipKill;

        private static void MakeSounds()
        {
            try
            {
                _clipHit = Tone("bliss_hit", 1700f, 0f, 0.05f);
                _clipHead = Tone("bliss_head", 2600f, 0f, 0.06f);
                _clipKill = Tone("bliss_kill", 1500f, 2400f, 0.16f);
            }
            catch (Exception ex) { Log.ErrorOnce("combat.sound", ex); }
        }

        private static AudioClip Tone(string name, float f1, float f2, float seconds)
        {
            int rate = AudioSettings.outputSampleRate > 0 ? AudioSettings.outputSampleRate : 44100;
            int n = Mathf.Max(1, (int)(rate * seconds));
            var data = new float[n];
            double phase = 0;
            for (int i = 0; i < n; i++)
            {
                float t = (float)i / rate;
                bool second = f2 > 0f && i >= n / 2;
                float local = second ? t - seconds * 0.5f : t;
                float env = Mathf.Exp(-local * 45f) * (1f - Mathf.Exp(-local * 3000f));
                phase += 2.0 * Math.PI * (second ? f2 : f1) / rate;
                data[i] = (float)Math.Sin(phase) * env * 0.7f;
            }
            var clip = AudioClip.Create(name, n, 1, rate, false);
            clip.SetData(data, 0);
            return clip;
        }

        private static void PlaySound(HitKind kind)
        {
            try
            {
                if (_audio == null)
                {
                    var host = Plugin.Instance != null ? Plugin.Instance.gameObject : null;
                    if (host == null) return;
                    _audio = host.AddComponent<AudioSource>();
                    _audio.playOnAwake = false;
                    _audio.spatialBlend = 0f;
                    _audio.ignoreListenerPause = true;
                }
                var clip = kind == HitKind.Kill ? _clipKill : kind == HitKind.Head ? _clipHead : _clipHit;
                if (clip != null) _audio.PlayOneShot(clip, Mathf.Clamp01(_cfg.HitVolume / 100f));
            }
            catch (Exception ex) { Log.ErrorOnce("combat.play", ex); }
        }

        // Kill feed

        private sealed class Kill
        {
            public string Killer, Weapon, Victim, Distance;
            public Color KillerColor, VictimColor;
            public bool Head, Mine;
            public float At;
            public Weight MeasuredWeight;
            public float MeasuredSize = -1f;
            public float WKiller, WWeapon, WVictim, WDistance;
        }

        private static readonly List<Kill> _feed = new List<Kill>();

        private static readonly Color You = Hex.Parse("#A66FFE");
        private static readonly Color Dim = Hex.Parse("#A8A8B3");

        private static void OnDeath(Player victim, IPlayer killer, DamageInfo info, EBodyPart part)
        {
            try
            {
                if (!_cfg.KillFeed || !GameState.InRaid || victim == null) return;
                var me = GameState.Local;
                var killerPlayer = killer as Player;
                bool mine = me != null && (ReferenceEquals(killerPlayer, me) || ReferenceEquals(victim, me));
                if (_cfg.OnlyMine && !mine) return;

                var k = new Kill { At = Time.unscaledTime, Mine = mine, Head = part == EBodyPart.Head };
                Describe(victim, me, out k.Victim, out k.VictimColor);
                if (killerPlayer != null && !ReferenceEquals(killerPlayer, victim))
                {
                    Describe(killerPlayer, me, out k.Killer, out k.KillerColor);
                    k.Weapon = info.Weapon != null ? GameState.ShortName(info.Weapon) : "";
                    try { k.Distance = Mathf.RoundToInt(Vector3.Distance(killerPlayer.Position, victim.Position)) + "m"; } catch { k.Distance = ""; }
                }
                else
                {
                    k.Killer = "";
                    k.Weapon = Cause(info.DamageType != 0 ? info.DamageType : victim.LastDamageType);
                    k.Distance = "";
                }
                _feed.Add(k);
                while (_feed.Count > Mathf.Max(1, Mathf.RoundToInt(_cfg.FeedLines))) _feed.RemoveAt(0);
            }
            catch (Exception ex) { Log.ErrorOnce("combat.feed", ex); }
        }

        private static void Describe(Player p, Player me, out string name, out Color color)
        {
            if (ReferenceEquals(p, me)) { name = "You"; color = You; return; }
            PlayerState state = null;
            foreach (var s in GameState.Players) if (ReferenceEquals(s.Player, p)) { state = s; break; }
            name = state != null && !string.IsNullOrEmpty(state.Name) ? state.Name : p.Profile?.Nickname ?? "?";
            switch (state?.Kind ?? (p.IsAI ? PlayerKind.Scav : PlayerKind.Human))
            {
                case PlayerKind.Boss: color = Hex.Parse("#FF7A59"); break;
                case PlayerKind.Follower: color = Hex.Parse("#FFA98C"); break;
                case PlayerKind.Raider: color = Hex.Parse("#F28CB1"); break;
                case PlayerKind.Cultist: color = Hex.Parse("#9BE38B"); break;
                case PlayerKind.Scav: case PlayerKind.PlayerScav: color = Hex.Parse("#E8D27A"); break;
                case PlayerKind.Human: color = Hex.Parse("#7DD3FC"); break;
                default: color = Hex.Parse("#F2F2F2"); break;
            }
        }

        private static string Cause(EDamageType t)
        {
            switch (t)
            {
                case EDamageType.Bullet: return "shot";
                case EDamageType.Explosion: case EDamageType.GrenadeFragment: return "explosion";
                case EDamageType.Fall: return "fell";
                case EDamageType.HeavyBleeding: case EDamageType.LightBleeding: return "bled out";
                case EDamageType.Melee: return "melee";
                case EDamageType.Barbed: return "barbed wire";
                case EDamageType.Landmine: return "landmine";
                case EDamageType.Dehydration: return "dehydration";
                case EDamageType.Exhaustion: return "exhaustion";
                case EDamageType.Poison: case EDamageType.LethalToxin: return "poison";
                case EDamageType.Sniper: return "sniper";
                default: return "died";
            }
        }

        // Drawing

        public override void Update()
        {
            if (!GameState.InRaid && (_feed.Count > 0 || _numbers.Count > 0)) { _feed.Clear(); _numbers.Clear(); }
        }

        public override void Draw2D()
        {
            if (!GameState.InRaid) return;
            try
            {
                using (HudLayer.Get().Use())
                {
                    float now = Time.unscaledTime;
                    if (_cfg.HitMarkers) DrawMarker(now);
                    if (_cfg.DamageNumbers) DrawNumbers(now);
                    if (_cfg.KillFeed) DrawFeed(now);
                }
            }
            catch (Exception ex) { Log.ErrorOnce("combat.draw", ex); }
        }

        private static void DrawMarker(float now)
        {
            float age = now - _markerAt, life = Mathf.Max(0.05f, _cfg.MarkerTime);
            if (age < 0f || age > life || Cameras.FreeCamFeature.Active) return;
            float a = 1f - Mathf.Clamp01((age - life * 0.4f) / (life * 0.6f));
            float grow = _markerKind == HitKind.Kill ? 1.35f : 1f;
            Color c = ColorOf(_markerKind); c.a *= a;
            Color shade = new Color(0f, 0f, 0f, 0.6f * a);
            Vector2 center = Overlay2D.Center;
            float gap = _cfg.MarkerGap * grow, len = _cfg.MarkerSize * grow, t = Mathf.Max(1f, _cfg.MarkerThickness);
            for (int i = 0; i < 4; i++)
            {
                Vector2 d = new Vector2(i < 2 ? 1f : -1f, i % 2 == 0 ? 1f : -1f) * 0.70710677f;
                Vector2 p0 = center + d * gap, p1 = center + d * (gap + len);
                Overlay2D.Line(p0 - d, p1 + d, shade, t + 2f, false);
                Overlay2D.Line(p0, p1, c, t, false);
            }
        }

        private static void DrawNumbers(float now)
        {
            float life = Mathf.Max(0.2f, _cfg.NumberTime);
            var weight = Fonts.For(TextScope.Hud, Weight.Bold);
            float size = weight == Weight.Pixel ? Fonts.PixelSize : _cfg.NumberSize;
            for (int i = _numbers.Count - 1; i >= 0; i--)
            {
                var n = _numbers[i];
                float age = now - n.At;
                if (age > life) { _numbers.RemoveAt(i); continue; }
                if (!GameCamera.WorldToScreen(n.Pos, out var sp)) continue;
                float k = age / life;
                sp.y += 18f + k * 42f;
                sp.x += n.Jitter;
                Color c = ColorOf(n.Kind);
                c.a *= 1f - Mathf.Clamp01((k - 0.55f) / 0.45f);
                float s = n.Kind == HitKind.Kill || n.Kind == HitKind.Head ? size * (weight == Weight.Pixel ? 2f : 1.2f) : size;
                Text2D.Draw(Mathf.RoundToInt(n.Value).ToString(), sp, s, c, TextAlignmentOptions.Center, weight);
            }
        }

        private static void DrawFeed(float now)
        {
            float life = Mathf.Max(1f, _cfg.FeedTime);
            for (int i = _feed.Count - 1; i >= 0; i--) if (now - _feed[i].At > life) _feed.RemoveAt(i);
            if (_feed.Count == 0) return;

            var weight = Fonts.For(TextScope.Hud, Weight.SemiBold);
            float size = weight == Weight.Pixel ? Fonts.PixelSize : _cfg.FeedSize;
            float line = Text2D.LineHeight(size), pad = 6f, gap = 6f, icon = Mathf.Round(size * 1.15f);
            float right = Overlay2D.Width - 10f, top = Overlay2D.Height - 10f;
            float y = top;

            for (int i = _feed.Count - 1; i >= 0; i--)
            {
                var k = _feed[i];
                if (k.MeasuredSize != size || k.MeasuredWeight != weight) Measure(k, size, weight);
                float a = 1f - Mathf.Clamp01((now - k.At - (life - 0.6f)) / 0.6f);

                float w = k.WVictim;
                if (k.WDistance > 0f) w += gap + k.WDistance;
                if (k.Head) w += gap + icon;
                if (k.WWeapon > 0f) w += gap + k.WWeapon;
                if (k.WKiller > 0f) w += gap + k.WKiller;

                var bg = new Rect(right - w - pad * 2f, y - line - 4f, w + pad * 2f, line + 4f);
                Overlay2D.FilledRoundedRect(bg, 4f, new Color(0f, 0f, 0f, 0.55f * a));
                if (k.Mine) Overlay2D.RoundedRect(bg, 4f, new Color(You.r, You.g, You.b, 0.9f * a), 1f);

                float x = bg.x + pad, ty = y - 2f;
                if (k.WKiller > 0f) { Text2D.Draw(k.Killer, new Vector2(x, ty), size, Fade(k.KillerColor, a), TextAlignmentOptions.TopLeft, weight); x += k.WKiller + gap; }
                if (k.WWeapon > 0f) { Text2D.Draw(k.Weapon, new Vector2(x, ty), size, Fade(Dim, a), TextAlignmentOptions.TopLeft, weight); x += k.WWeapon + gap; }
                if (k.Head) { Text2D.Icon(Icons.Skull, new Vector2(x + icon * 0.5f, y - 2f - line * 0.5f), icon, Fade(_cfg.HeadColor, a)); x += icon + gap; }
                Text2D.Draw(k.Victim, new Vector2(x, ty), size, Fade(k.VictimColor, a), TextAlignmentOptions.TopLeft, weight);
                x += k.WVictim + gap;
                if (k.WDistance > 0f) Text2D.Draw(k.Distance, new Vector2(x, ty), size, Fade(Dim, a), TextAlignmentOptions.TopLeft, weight);

                y -= line + 4f + 3f;
            }
        }

        private static void Measure(Kill k, float size, Weight weight)
        {
            k.MeasuredSize = size;
            k.MeasuredWeight = weight;
            k.WKiller = Width(k.Killer, size, weight);
            k.WWeapon = Width(k.Weapon, size, weight);
            k.WVictim = Width(k.Victim, size, weight);
            k.WDistance = Width(k.Distance, size, weight);
        }

        private static float Width(string s, float size, Weight weight) =>
            string.IsNullOrEmpty(s) ? 0f : Mathf.Ceil(Text2D.Measure(s, size, weight).x);

        private static Color Fade(Color c, float a) { c.a *= a; return c; }

        // Menu

        public override void DrawMenu(Ui ui)
        {
            ui.Tip("An X around the crosshair when your shot lands: white body,\nyellow head, blue armor (nothing got through), red kill");
            ui.Toggle("Hit markers", ref _cfg.HitMarkers);
            using (ui.Disabled(!_cfg.HitMarkers))
            {
                ui.Slider("Marker size", ref _cfg.MarkerSize, 3f, 20f, 0, "px");
                ui.Slider("Marker gap", ref _cfg.MarkerGap, 0f, 20f, 0, "px");
                ui.Slider("Marker thickness", ref _cfg.MarkerThickness, 1f, 5f, 0, "px");
                ui.Slider("Marker time", ref _cfg.MarkerTime, 0.1f, 1f, 2, "s");
            }
            ui.Tip("A click when you hit: higher for the head, two tones for a kill");
            ui.Toggle("Hit sound", ref _cfg.HitSound);
            using (ui.Disabled(!_cfg.HitSound)) ui.Slider("Hit volume", ref _cfg.HitVolume, 0f, 100f, 0, "%");

            ui.Separator();
            ui.Tip("The damage each hit really did (after armor), rising from\nwhere it landed; quick hits on one player add up");
            ui.Toggle("Damage numbers", ref _cfg.DamageNumbers);
            using (ui.Disabled(!_cfg.DamageNumbers))
            {
                ui.Slider("Number size", ref _cfg.NumberSize, 9f, 24f, 0, "px");
                ui.Slider("Number time", ref _cfg.NumberTime, 0.3f, 3f, 1, "s");
            }

            ui.Separator();
            ui.Tip("Top right: who killed whom, with what, from how far;\na skull for headshots. Your kills and death are outlined");
            ui.Toggle("Kill feed", ref _cfg.KillFeed);
            using (ui.Disabled(!_cfg.KillFeed))
            {
                ui.Toggle("Only my kills", ref _cfg.OnlyMine);
                ui.Slider("Feed lines", ref _cfg.FeedLines, 1f, 12f, 0, "");
                ui.Slider("Feed time", ref _cfg.FeedTime, 2f, 30f, 0, "s");
                ui.Slider("Feed text size", ref _cfg.FeedSize, 9f, 18f, 0, "px");
            }

            ui.Separator();
            ui.ColorPicker("Body hit", ref _cfg.HitColor);
            ui.ColorPicker("Head hit", ref _cfg.HeadColor);
            ui.ColorPicker("Kill", ref _cfg.KillColor);
            ui.ColorPicker("Armor hit", ref _cfg.ArmorColor);
        }
    }
}

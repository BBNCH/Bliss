using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace Bliss.Core
{
    public static class Profiles
    {
        private static string _dir;
        private static string _activeFile;
        private static string _switchFile;

        public sealed class SwitchSettings
        {
            public List<string> Keep = new List<string> { "Menu" };
            public Dictionary<string, UnityEngine.KeyCode> Keys = new Dictionary<string, UnityEngine.KeyCode>();
        }

        public static SwitchSettings Switching { get; private set; } = new SwitchSettings();

        public static string Active { get; private set; } = "default";

        private static readonly JsonSerializer _json = JsonSerializer.Create(new JsonSerializerSettings
        {
            Formatting = Formatting.Indented,
            ObjectCreationHandling = ObjectCreationHandling.Replace,
            ReferenceLoopHandling = ReferenceLoopHandling.Ignore,
            Converters = { ColorHexConverter.Instance, new Newtonsoft.Json.Converters.StringEnumConverter() },
            Error = (sender, e) =>
            {
                Log.Warn($"Profile: skipped '{e.ErrorContext.Path}': {e.ErrorContext.Error?.Message}");
                e.ErrorContext.Handled = true;
            },
        });

        internal static void Init(string configDir)
        {
            _dir = Path.Combine(configDir, "Bliss", "profiles");
            Directory.CreateDirectory(_dir);
            _activeFile = Path.Combine(configDir, "Bliss", "active-profile.txt");
            if (File.Exists(_activeFile))
            {
                var name = File.ReadAllText(_activeFile).Trim();
                if (name.Length > 0) Active = name;
            }
            try
            {
                var path = PathFor(Sanitize(Active));
                if (File.Exists(path)) Log.Verbose = JObject.Parse(File.ReadAllText(path))["diagnostics"]?["Enabled"]?.Value<bool>() == true;
            }
            catch { }
            _switchFile = Path.Combine(configDir, "Bliss", "profile-switching.json");
            try
            {
                if (File.Exists(_switchFile))
                    using (var r = new JsonTextReader(new StringReader(File.ReadAllText(_switchFile))))
                        Switching = _json.Deserialize<SwitchSettings>(r) ?? new SwitchSettings();
            }
            catch (Exception ex) { Log.Warn("Profile switching settings unreadable, defaults used (" + ex.Message + ")"); }
            if (Switching.Keep == null) Switching.Keep = new List<string>();
            if (Switching.Keys == null) Switching.Keys = new Dictionary<string, UnityEngine.KeyCode>();
        }

        public static void SaveSwitching()
        {
            try
            {
                using (var w = new StringWriter())
                {
                    _json.Serialize(w, Switching);
                    WriteSafely(_switchFile, w.ToString(), backup: false);
                }
            }
            catch (Exception ex) { Log.ErrorOnce("profile.switching", ex); }
        }

        private static bool Kept(Feature f)
        {
            var keep = Switching.Keep;
            if (keep == null || keep.Count == 0) return false;
            string card = f.MenuCard ?? Menu.MenuSystem.ConfigurationCard;
            if (card == Menu.MenuSystem.ConfigurationCard) card = "Menu";
            return keep.Contains(card);
        }

        public static bool SwitchTo(string name)
        {
            name = Sanitize(name);
            if (!File.Exists(PathFor(name))) return false;
            if (name == Active) return true;
            Save();
            try
            {
                var root = Read(name);
                if (root == null) return false;
                SetActive(name);
                Apply(root, Kept);
                Save();
                Log.Info($"Switched to profile '{name}'" + (Switching.Keep.Count > 0 ? " (kept: " + string.Join(", ", Switching.Keep) + ")" : ""));
                return true;
            }
            catch (Exception ex) { Log.ErrorOnce("profile.switch:" + name, ex); return false; }
        }

        public static string[] List() =>
            Directory.GetFiles(_dir, "*.json").Select(Path.GetFileNameWithoutExtension).OrderBy(n => n).ToArray();

        public static void Save(string name = null)
        {
            name = Sanitize(name ?? Active);
            WriteSafely(PathFor(name), Export(), backup: true);
            SetActive(name);
            Log.Detail($"Saved profile '{name}'");
        }

        private static void WriteSafely(string path, string text, bool backup)
        {
            string tmp = path + ".tmp";
            File.WriteAllText(tmp, text);
            if (!File.Exists(path)) { File.Move(tmp, path); return; }
            try { File.Replace(tmp, path, backup ? path + ".bak" : null); }
            catch (Exception)
            {
                if (backup) File.Copy(path, path + ".bak", true);
                File.Delete(path);
                File.Move(tmp, path);
            }
        }

        private static JObject Read(string name)
        {
            string path = PathFor(name), bak = path + ".bak";
            if (File.Exists(path))
            {
                try { return JObject.Parse(File.ReadAllText(path)); }
                catch (Exception ex)
                {
                    Log.Warn($"Profile '{name}' is unreadable ({ex.Message}), kept as {name}.json.broken");
                    try { File.Copy(path, path + ".broken", true); File.Delete(path); }
                    catch (Exception moveEx) { Log.Warn("Profile: couldn't set the broken file aside: " + moveEx.Message); }
                }
            }
            if (!File.Exists(bak)) return null;
            try
            {
                var root = JObject.Parse(File.ReadAllText(bak));
                File.Copy(bak, path, true);
                Log.Warn($"Profile '{name}' restored from its last save");
                return root;
            }
            catch (Exception ex) { Log.Warn($"Profile '{name}' backup is unreadable too ({ex.Message})"); return null; }
        }

        public static string Export()
        {
            var root = new JObject();
            foreach (var f in FeatureRegistry.All)
                if (f.Settings != null)
                    root[f.Id] = JObject.FromObject(f.Settings, _json);
            return root.ToString(Formatting.Indented);
        }

        public static bool Import(string json, out string error)
        {
            error = null;
            JObject root;
            try { root = JObject.Parse(json ?? ""); }
            catch (Exception) { error = "Clipboard doesn't contain profile JSON"; return false; }

            if (!FeatureRegistry.All.Any(f => f.Settings != null && root[f.Id] is JObject))
            {
                error = "Clipboard JSON has no Bliss settings";
                return false;
            }
            try
            {
                Apply(root, defaultsFirst: false);
                Log.Info("Imported profile from clipboard");
                return true;
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("profile.import", ex);
                error = "Import failed (see log)";
                return false;
            }
        }

        private static void Apply(JObject root, Func<Feature, bool> skip = null, bool defaultsFirst = true)
        {
            Moved(root);
            AimParts(root);
            foreach (var f in FeatureRegistry.All)
            {
                if (f.Settings == null) continue;
                if (skip != null && skip(f)) continue;
                var obj = root[f.Id] as JObject;
                if (defaultsFirst)
                {
                    var defaults = DefaultsOf(f.Settings.GetType());
                    if (defaults != null)
                        using (var reader = defaults.CreateReader()) _json.Populate(reader, f.Settings);
                }
                if (obj == null) continue;
                using (var reader = obj.CreateReader())
                    _json.Populate(reader, f.Settings);
            }
            FeatureRegistry.NotifySettingsLoaded();
        }

        private static readonly (string From, string To, string Key, string NewKey)[] Moves =
        {
            ("general", "fov", "OverrideFov", null), ("general", "fov", "FovKey", null), ("general", "fov", "Fov", null),
            ("aim", "weapon", "NoRecoil", null), ("aim", "weapon", "NoRecoilKey", null), ("aim", "weapon", "RecoilReduction", null),
            ("general", "weapon", "NoSway", null), ("general", "weapon", "NoSwayKey", null),
            ("general", "vision", "NoHeadBob", null),
            ("worldtools", "vision", "Fullbright", null), ("worldtools", "vision", "FullbrightKey", null),
            ("worldtools", "vision", "Brightness", "FullbrightLevel"), ("worldtools", "vision", "Ambient", "FullbrightAmbient"),
            ("worldtools", "general", "NoAfk", null),
        };

        private static void Moved(JObject root)
        {
            foreach (var (from, to, key, newKey) in Moves)
            {
                if (!(root[from] is JObject src) || src[key] == null) continue;
                if (!(root[to] is JObject dst)) root[to] = dst = new JObject();
                string name = newKey ?? key;
                if (dst[name] == null) dst[name] = src[key].DeepClone();
            }
        }

        private static void AimParts(JObject root)
        {
            if (!(root["aim"] is JObject aim)) return;
            if (aim["AimbotBones"] == null && aim["Bone"] != null) aim["AimbotBones"] = Features.Aim.AimFeature.PartsFrom(aim["Bone"].ToString());
            if (aim["BodyAimBones"] == null && aim["BodyBone"] != null) aim["BodyAimBones"] = Features.Aim.AimFeature.PartsFrom(aim["BodyBone"].ToString());
        }

        private static readonly Dictionary<Type, JObject> _defaults = new Dictionary<Type, JObject>();

        private static JObject DefaultsOf(Type t)
        {
            if (_defaults.TryGetValue(t, out var j)) return j;
            try { j = JObject.FromObject(Activator.CreateInstance(t, true), _json); }
            catch (Exception ex) { Log.Warn($"Profile: no defaults for {t.Name} ({ex.Message})"); j = null; }
            _defaults[t] = j;
            return j;
        }

        public static string CreateNew()
        {
            var names = List();
            int n = 2;
            while (names.Contains("profile " + n)) n++;
            Save("profile " + n);
            return Active;
        }

        public static bool Rename(string newName)
        {
            newName = Sanitize(newName);
            if (newName == Active || File.Exists(PathFor(newName))) return false;
            var old = PathFor(Active);
            if (File.Exists(old)) File.Move(old, PathFor(newName));
            if (File.Exists(old + ".bak")) { File.Copy(old + ".bak", PathFor(newName) + ".bak", true); File.Delete(old + ".bak"); }
            if (Switching.Keys.TryGetValue(Active, out var key)) { Switching.Keys.Remove(Active); Switching.Keys[newName] = key; SaveSwitching(); }
            SetActive(newName);
            Save();
            Log.Info($"Renamed profile to '{newName}'");
            return true;
        }

        public static JObject ToJson(object settings) => JObject.FromObject(settings, _json);

        public static void Populate(JObject from, object settings)
        {
            using (var reader = from.CreateReader()) _json.Populate(reader, settings);
        }

        public static void Load(string name = null)
        {
            name = Sanitize(name ?? Active);
            var path = PathFor(name);
            var root = File.Exists(path) || File.Exists(path + ".bak") ? Read(name) : null;
            if (root == null)
            {
                Log.Info($"Profile '{name}' not found, creating it with defaults");
                Save(name);
                return;
            }

            try
            {
                SetActive(name);
                Apply(root);
                Log.Info($"Loaded profile '{name}'");
            }
            catch (Exception ex)
            {
                Log.ErrorOnce("profile.load:" + name, ex);
            }
        }

        public static bool Delete(string name)
        {
            name = Sanitize(name);
            var path = PathFor(name);
            if (!File.Exists(path)) return false;
            var others = List().Where(n => n != name).ToArray();
            if (others.Length == 0) return false;
            File.Delete(path);
            if (File.Exists(path + ".bak")) File.Delete(path + ".bak");
            if (Switching.Keys.Remove(name)) SaveSwitching();
            Log.Info($"Deleted profile '{name}'");
            if (name == Active) Load(others[0]);
            return true;
        }

        private static void SetActive(string name)
        {
            Active = name;
            File.WriteAllText(_activeFile, name);
        }

        private static string PathFor(string name) => Path.Combine(_dir, name + ".json");

        private static string Sanitize(string name)
        {
            foreach (var c in Path.GetInvalidFileNameChars()) name = name.Replace(c, '_');
            return string.IsNullOrWhiteSpace(name) ? "default" : name.Trim();
        }
    }
}

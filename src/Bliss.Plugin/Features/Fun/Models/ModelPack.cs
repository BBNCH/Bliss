using System;
using System.Collections.Generic;
using System.IO;
using Newtonsoft.Json.Linq;
using UnityEngine;

namespace Bliss.Features.Fun.Models
{
    internal sealed class ModelPack
    {
        public sealed class Effect
        {
            public string Id, Label, Slot, Root;
            public float Scale = 1f;
            public Vector3 Offset;
            public bool Hidden;
        }

        public string Dir, Name;
        public float Size = 1f;
        public float Glow = 1f;
        public readonly List<Effect> Effects = new List<Effect>();

        public string EffectsDir => Path.Combine(Dir, "effects");

        public static ModelPack Load(string modelPath)
        {
            string dir = Path.GetDirectoryName(modelPath);
            string file = string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "bliss.json");
            if (file == null || !File.Exists(file)) return null;
            var j = JObject.Parse(File.ReadAllText(file));
            var pack = new ModelPack
            {
                Dir = dir,
                Name = (string)j["name"] ?? Path.GetFileName(dir),
                Size = Mathf.Clamp((float?)j["size"] ?? 1f, 0.1f, 4f),
                Glow = Mathf.Clamp((float?)j["glow"] ?? 1f, 0f, 4f),
            };
            if (j["effects"] is JArray list)
                foreach (var t in list)
                {
                    if (!(t is JObject e)) continue;
                    string id = (string)e["id"];
                    if (string.IsNullOrEmpty(id)) continue;
                    var o = e["offset"] as JArray;
                    pack.Effects.Add(new Effect
                    {
                        Id = id,
                        Label = (string)e["label"] ?? id,
                        Slot = ((string)e["slot"] ?? "hand").ToLowerInvariant(),
                        Root = (string)e["root"] ?? id,
                        Scale = Mathf.Clamp((float?)e["scale"] ?? 1f, 0.01f, 100f),
                        Offset = o != null && o.Count >= 3 ? new Vector3((float)o[0], (float)o[1], (float)o[2]) : Vector3.zero,
                        Hidden = (bool?)e["hidden"] == true,
                    });
                }
            return pack;
        }

        public List<Effect> Shown(string slot)
        {
            var list = new List<Effect>();
            foreach (var e in Effects) if (!e.Hidden && e.Slot == slot) list.Add(e);
            return list;
        }

        public Effect Find(string id, string slot)
        {
            if (string.IsNullOrEmpty(id)) return null;
            foreach (var e in Effects)
                if (!e.Hidden && e.Slot == slot && string.Equals(e.Id, id, StringComparison.OrdinalIgnoreCase)) return e;
            return null;
        }
    }
}

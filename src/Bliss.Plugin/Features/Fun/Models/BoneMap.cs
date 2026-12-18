using System;
using System.Collections.Generic;
using System.Text;

namespace Bliss.Features.Fun.Models
{
    internal static class BoneMap
    {
        public const int Hips = 0, Neck = 1, Head = 2, Spine = 3;
        public const int Shoulder = 0, UpperArm = 1, LowerArm = 2, Hand = 3, UpperLeg = 4, LowerLeg = 5, Foot = 6, Toes = 7;
        private const int LimbBase = 4, Parts = 8;
        public const int FingerBase = LimbBase + 2 * Parts;
        public const int Count = FingerBase + 10;

        public static int Limb(int side, int part) => LimbBase + side * Parts + part;
        public static int Finger(int side, int finger) => FingerBase + side * 5 + finger;
        public static bool IsFinger(int slot) => slot >= FingerBase && slot < Count;
        public static int SideOf(int slot) => slot >= FingerBase ? (slot - FingerBase) / 5 : slot >= LimbBase ? (slot - LimbBase) / Parts : -1;

        private static readonly string[] PartNames = { "shoulder", "upper arm", "forearm", "hand", "thigh", "calf", "foot", "toes" };
        private static readonly string[] FingerNames = { "thumb", "index", "middle", "ring", "pinky" };

        public static string Name(int slot)
        {
            if (slot == Hips) return "hips";
            if (slot == Neck) return "neck";
            if (slot == Head) return "head";
            if (slot == Spine) return "spine";
            if (slot < FingerBase) { int s = (slot - LimbBase) / Parts; return (s == 0 ? "left " : "right ") + PartNames[(slot - LimbBase) % Parts]; }
            int f = slot - FingerBase;
            return (f < 5 ? "left " : "right ") + FingerNames[f % 5];
        }

        private static readonly HashSet<string> DropTokens = new HashSet<string>
        {
            "base", "bip", "bip01", "bip001", "valvebiped", "def", "deform", "armature", "cc", "j", "c", "b",
            "bone", "jnt", "joint", "jt", "sk", "skel", "rig", "org", "mixamorig", "mixamorig1", "mixamorig2",
        };
        private static readonly HashSet<string> RejectTokens = new HashSet<string> { "end", "ik", "tip", "top", "target", "roll", "nub", "pole" };
        private static readonly string[] RejectParts = { "twist", "meta", "jiggle", "helper", "weapon", "wpn", "offset", "dummy", "attach", "socket", "corrective", "adjust" };
        private static readonly string[] GluedParts =
        {
            "upperarm", "forearm", "lowerarm", "hand", "palm", "thigh", "calf", "foot", "toe", "clavicle", "collarbone", "collar",
            "shoulder", "digit", "finger", "thumb", "index", "middle", "pinky", "little", "upleg", "shin", "knee", "ankle", "wrist", "elbow",
        };

        public static int Classify(string raw) => Classify(raw, -1);

        public static int Classify(string raw, int sideHint)
        {
            if (string.IsNullOrEmpty(raw)) return -1;
            var sb = new StringBuilder(raw.Length);
            foreach (char ch in raw.ToLowerInvariant()) sb.Append(ch < 128 && char.IsLetterOrDigit(ch) ? ch : '_');
            var tokens = new List<string>(sb.ToString().Split(new[] { '_' }, StringSplitOptions.RemoveEmptyEntries));
            if (tokens.Count == 0) return -1;
            if (tokens.Count > 1 && IsCopySuffix(tokens[tokens.Count - 1])) tokens.RemoveAt(tokens.Count - 1);
            foreach (var t in tokens) if (RejectTokens.Contains(t)) return -1;
            string all = string.Concat(tokens);
            foreach (var r in RejectParts) if (all.Contains(r)) return -1;

            tokens.RemoveAll(t => DropTokens.Contains(t));
            for (int i = 0; i < tokens.Count; i++)
                if (tokens[i].StartsWith("human", StringComparison.Ordinal) && tokens[i].Length > 5) tokens[i] = tokens[i].Substring(5);
            if (tokens.Count == 0) return -1;

            int side = -1;
            for (int i = 0; i < tokens.Count && side < 0; i++)
            {
                string t = tokens[i];
                if (t == "l" || t == "left") { side = 0; tokens.RemoveAt(i); }
                else if (t == "r" || t == "right") { side = 1; tokens.RemoveAt(i); }
            }
            if (tokens.Count == 0) return -1;
            if (side < 0)
            {
                string first = tokens[0];
                if (first.StartsWith("left", StringComparison.Ordinal) && first.Length > 4) { side = 0; tokens[0] = first.Substring(4); }
                else if (first.StartsWith("right", StringComparison.Ordinal) && first.Length > 5) { side = 1; tokens[0] = first.Substring(5); }
                else if ((first[0] == 'l' || first[0] == 'r') && first.Length > 1)
                {
                    string rest = first.Substring(1);
                    foreach (var p in GluedParts)
                        if (rest.StartsWith(p, StringComparison.Ordinal)) { side = first[0] == 'l' ? 0 : 1; tokens[0] = rest; break; }
                }
            }

            string core = string.Concat(tokens);
            var letters = new StringBuilder();
            var digits = new StringBuilder();
            foreach (char ch in core) (char.IsDigit(ch) ? digits : letters).Append(ch);
            string word = letters.ToString(), num = digits.ToString();

            int finger = -1;
            if (word.Contains("thumb")) finger = 0;
            else if (word.Contains("index") || word.Contains("pointer")) finger = 1;
            else if (word.Contains("middle")) finger = 2;
            else if (word.Contains("ring")) finger = 3;
            else if (word.Contains("pinky") || word.Contains("little")) finger = 4;
            else if (word == "digit" && num.Length > 0) finger = num[0] - '1';
            else if (word == "finger" && num.Length > 0) finger = num[0] - '0';
            if (finger >= 0)
            {
                if (side < 0) side = sideHint;
                return side >= 0 && finger < 5 ? Finger(side, finger) : -1;
            }

            if (side >= 0)
            {
                switch (word)
                {
                    case "clavicle": case "collarbone": case "collar": case "shoulder": case "clav":
                        return Limb(side, Shoulder);
                    case "upperarm": case "armupper": case "uparm": case "arm":
                        return Limb(side, UpperArm);
                    case "forearm": case "lowerarm": case "armlower": case "elbow":
                        return word == "forearm" && num.Length > 0 && num != "1" ? -1 : Limb(side, LowerArm);
                    case "hand": case "palm": case "wrist":
                        return Limb(side, Hand);
                    case "thigh": case "upperleg": case "upleg": case "legupper": case "hip": case "femur":
                        return word == "thigh" && num.Length > 0 && num != "1" ? -1 : Limb(side, UpperLeg);
                    case "calf": case "shin": case "lowerleg": case "leglower": case "knee": case "leg":
                        return Limb(side, LowerLeg);
                    case "foot": case "ankle":
                        return Limb(side, Foot);
                    case "toe": case "toes": case "toebase": case "ball":
                        return Limb(side, Toes);
                }
                return -1;
            }
            switch (word)
            {
                case "pelvis": case "hips": case "hip": return Hips;
                case "spine": case "chest": case "upperchest": case "ribcage": case "torso": case "abdomen": return Spine;
                case "neck": return Neck;
                case "head": return Head;
            }
            return -1;
        }

        public static bool IsCopySuffix(string token) => token == "h" || token == "ry";
    }

    internal sealed class BoneChoice
    {
        public readonly int[] Slot = new int[BoneMap.Count];
        public readonly List<int> SpineChain = new List<int>();
        public readonly int[][] Fingers = new int[10][];
        public readonly List<KeyValuePair<int, int>> Followers = new List<KeyValuePair<int, int>>();

        public int Mapped
        {
            get
            {
                int n = SpineChain.Count;
                for (int i = 0; i < BoneMap.FingerBase; i++) if (i != BoneMap.Spine && Slot[i] >= 0) n++;
                foreach (var f in Fingers) if (f != null) n += f.Length;
                return n;
            }
        }

        public static BoneChoice Choose(IList<string> names, IList<int> parents, IList<float> weights)
        {
            int count = names.Count;
            var c = new BoneChoice();
            for (int i = 0; i < c.Slot.Length; i++) c.Slot[i] = -1;
            var slotOf = new int[count];
            var depth = new int[count];
            var byslot = new List<int>[BoneMap.Count];
            for (int i = 0; i < count; i++)
                for (int p = parents[i]; p >= 0; p = parents[p]) depth[i]++;
            var order = new int[count];
            for (int i = 0; i < count; i++) order[i] = i;
            Array.Sort(order, (x, y) => depth[x].CompareTo(depth[y]));

            var side = new int[count];
            foreach (int i in order)
            {
                int inherited = parents[i] >= 0 ? side[parents[i]] : -1;
                slotOf[i] = BoneMap.Classify(names[i], inherited);
                side[i] = slotOf[i] >= 0 && BoneMap.SideOf(slotOf[i]) >= 0 ? BoneMap.SideOf(slotOf[i]) : inherited;
                if (slotOf[i] < 0) continue;
                (byslot[slotOf[i]] ?? (byslot[slotOf[i]] = new List<int>())).Add(i);
            }
            bool Above(int a, int b) { for (int p = parents[b]; p >= 0; p = parents[p]) if (p == a) return true; return false; }
            for (int s = 0; s < 2; s++)
            {
                int up = BoneMap.Limb(s, BoneMap.UpperLeg), low = BoneMap.Limb(s, BoneMap.LowerLeg);
                var shins = byslot[low];
                if (byslot[up] != null || shins == null || shins.Count < 2) continue;
                var thighs = shins.FindAll(i => shins.Exists(k => Above(i, k)) && !shins.Exists(k => Above(k, i)));
                if (thighs.Count == 0) continue;
                shins.RemoveAll(thighs.Contains);
                byslot[up] = thighs;
                foreach (int i in thighs) slotOf[i] = up;
            }

            float W(int i) => weights != null && i < weights.Count ? weights[i] : 0f;
            int Better(int a, int b) => b < 0 ? a : W(a) > W(b) + 1e-4f ? a : W(b) > W(a) + 1e-4f ? b : depth[a] <= depth[b] ? a : b;

            for (int s = 0; s < BoneMap.FingerBase; s++)
            {
                if (s == BoneMap.Spine || byslot[s] == null) continue;
                int best = -1;
                foreach (int i in byslot[s]) best = Better(i, best);
                c.Slot[s] = best;
            }

            int top = c.Slot[BoneMap.Neck] >= 0 ? c.Slot[BoneMap.Neck] : c.Slot[BoneMap.Head];
            int hips = c.Slot[BoneMap.Hips];
            if (top >= 0 && hips >= 0)
            {
                var path = new List<int>();
                int p = parents[top];
                while (p >= 0 && p != hips) { path.Add(p); p = parents[p]; }
                if (p == hips) { path.Reverse(); c.SpineChain.AddRange(path); }
            }
            if (c.SpineChain.Count > 0) c.Slot[BoneMap.Spine] = c.SpineChain[0];

            for (int f = 0; f < 10; f++)
            {
                var list = byslot[BoneMap.FingerBase + f];
                if (list == null) continue;
                var set = new HashSet<int>(list);
                List<int> bestChain = null; float bestW = -1f;
                var chains = new List<List<int>>();
                foreach (int root in list)
                {
                    if (set.Contains(parents[root])) continue;
                    var chain = new List<int> { root };
                    for (int cur = root; ;)
                    {
                        int next = -1;
                        foreach (int k in list) if (parents[k] == cur) next = next < 0 ? k : Better(k, next);
                        if (next < 0) break;
                        chain.Add(next); cur = next;
                    }
                    chains.Add(chain);
                    float w = 0f; foreach (int k in chain) w += W(k);
                    if (w > bestW + 1e-4f || (Math.Abs(w - bestW) <= 1e-4f && bestChain != null && chain.Count > bestChain.Count)) { bestW = w; bestChain = chain; }
                }
                if (bestChain == null) continue;
                if (bestChain.Count > 3) bestChain.RemoveRange(3, bestChain.Count - 3);
                c.Fingers[f] = bestChain.ToArray();
                foreach (var other in chains)
                    if (other != bestChain)
                        for (int k = 0; k < other.Count && k < bestChain.Count; k++) c.Followers.Add(new KeyValuePair<int, int>(other[k], bestChain[k]));
            }

            var mapped = new HashSet<int>();
            for (int s = 0; s < BoneMap.FingerBase; s++) if (s != BoneMap.Spine && c.Slot[s] >= 0) mapped.Add(c.Slot[s]);
            foreach (int i in c.SpineChain) mapped.Add(i);
            foreach (var f in c.Fingers) if (f != null) foreach (int i in f) mapped.Add(i);
            for (int s = 0; s < BoneMap.FingerBase; s++)
            {
                if (byslot[s] == null) continue;
                foreach (int i in byslot[s])
                {
                    if (mapped.Contains(i)) continue;
                    int leader = s == BoneMap.Spine ? SameName(names, i, c.SpineChain) : c.Slot[s];
                    if (leader >= 0) c.Followers.Add(new KeyValuePair<int, int>(i, leader));
                }
            }
            c.Followers.RemoveAll(kv =>
            {
                foreach (int m in mapped) for (int p = parents[m]; p >= 0; p = parents[p]) if (p == kv.Key) return true;
                return false;
            });
            c.Followers.Sort((a, b) => depth[a.Key].CompareTo(depth[b.Key]));
            return c;
        }

        private static int SameName(IList<string> names, int i, List<int> chain)
        {
            string key = Key(names[i]);
            foreach (int k in chain) if (Key(names[k]) == key) return k;
            return -1;
        }

        private static string Key(string n)
        {
            n = n.ToLowerInvariant();
            int cut = n.LastIndexOf('_');
            return cut > 0 && BoneMap.IsCopySuffix(n.Substring(cut + 1)) ? n.Substring(0, cut) : n;
        }

        public string Describe(IList<string> names)
        {
            var sb = new StringBuilder();
            for (int s = 0; s < BoneMap.FingerBase; s++)
            {
                if (s == BoneMap.Spine) { sb.Append("spine=["); for (int k = 0; k < SpineChain.Count; k++) sb.Append(k > 0 ? "," : "").Append(names[SpineChain[k]]); sb.Append("] "); continue; }
                sb.Append(BoneMap.Name(s)).Append('=').Append(Slot[s] >= 0 ? names[Slot[s]] : "-").Append(' ');
            }
            for (int f = 0; f < 10; f++)
            {
                sb.Append(BoneMap.Name(BoneMap.FingerBase + f)).Append("=[");
                if (Fingers[f] != null) for (int k = 0; k < Fingers[f].Length; k++) sb.Append(k > 0 ? "," : "").Append(names[Fingers[f][k]]);
                sb.Append("] ");
            }
            sb.Append("followers=").Append(Followers.Count);
            return sb.ToString();
        }
    }
}

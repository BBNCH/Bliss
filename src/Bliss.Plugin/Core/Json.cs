using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;

namespace Bliss.Core
{
    public static class Json
    {
        private sealed class Member
        {
            public string Name;
            public Type Type;
            public FieldInfo Field;
            public PropertyInfo Property;
            public object Get(object o) => Field != null ? Field.GetValue(o) : Property.GetValue(o);
            public void Set(object o, object v) { if (Field != null) Field.SetValue(o, v); else Property.SetValue(o, v); }
        }

        private static readonly Dictionary<Type, List<Member>> _members = new Dictionary<Type, List<Member>>();

        private static List<Member> MembersOf(Type t)
        {
            lock (_members)
            {
                if (_members.TryGetValue(t, out var list)) return list;
                list = new List<Member>();
                const BindingFlags flags = BindingFlags.Public | BindingFlags.Instance;
                foreach (var f in t.GetFields(flags))
                    if (!f.IsInitOnly && !f.IsDefined(typeof(NonSerializedAttribute))) list.Add(new Member { Name = f.Name, Type = f.FieldType, Field = f });
                foreach (var p in t.GetProperties(flags))
                    if (p.GetMethod?.IsPublic == true && p.SetMethod?.IsPublic == true && p.GetIndexParameters().Length == 0)
                        list.Add(new Member { Name = p.Name, Type = p.PropertyType, Property = p });
                return _members[t] = list;
            }
        }

        private static Member Find(Type t, string name)
        {
            Member close = null;
            foreach (var m in MembersOf(t))
            {
                if (m.Name == name) return m;
                if (close == null && string.Equals(m.Name, name, StringComparison.OrdinalIgnoreCase)) close = m;
            }
            return close;
        }

        // Writing

        public static JObject From(object settings) => (JObject)Token(settings);

        private static JToken Token(object v)
        {
            switch (v)
            {
                case null: return new JValue(null);
                case JToken t: return t.DeepClone();
                case string or bool or float or double: return new JValue(v);
                case Color c: return new JValue(Hex.From(c));
                case Enum e: return Name(e);
                case int or long or short or byte or sbyte or ushort or uint: return new JValue(Convert.ToInt64(v, CultureInfo.InvariantCulture));
                case IDictionary d:
                    var map = new JObject();
                    foreach (DictionaryEntry kv in d) map[Convert.ToString(kv.Key, CultureInfo.InvariantCulture)] = Token(kv.Value);
                    return map;
                case IEnumerable items:
                    var list = new JArray();
                    foreach (var i in items) list.Add(Token(i));
                    return list;
            }
            var o = new JObject();
            foreach (var m in MembersOf(v.GetType())) o[m.Name] = Token(m.Get(v));
            return o;
        }

        private static JValue Name(Enum e)
        {
            string name = e.ToString();
            bool number = name.Length > 0 && (char.IsDigit(name[0]) || name[0] == '-');
            return number ? new JValue(Convert.ToInt64(e, CultureInfo.InvariantCulture)) : new JValue(name);
        }

        // Reading

        public static T To<T>(JToken t) => (T)Read(t, typeof(T), "");

        public static void Populate(JObject from, object settings) => Populate(from, settings, "");

        private static void Populate(JObject from, object into, string path)
        {
            foreach (var kv in from)
            {
                var m = Find(into.GetType(), kv.Key);
                if (m == null) continue;
                string at = path + kv.Key;
                try { m.Set(into, Read(kv.Value, m.Type, at + ".")); }
                catch (Exception ex) { Skip(at, ex); }
            }
        }

        private static void Skip(string at, Exception ex) => Log.Warn($"Profile: skipped '{at}': {ex.GetBaseException().Message}");

        private static object Read(JToken t, Type type, string path)
        {
            if (typeof(JToken).IsAssignableFrom(type))
                return type.IsInstanceOfType(t) ? t.DeepClone() : t.Type == JTokenType.Null ? null : throw Bad(t, type);

            var inner = Nullable.GetUnderlyingType(type);
            if (t.Type == JTokenType.Null) return type.IsValueType && inner == null ? throw Bad(t, type) : null;
            if (inner != null) type = inner;

            if (type == typeof(Color))
                return Hex.TryParse((t as JValue)?.Raw as string, out var c) ? c : throw Bad(t, type);
            if (type.IsEnum)
            {
                var raw = (t as JValue)?.Raw;
                return raw is string s ? Enum.Parse(type, s.Trim(), true) : raw is long n ? Enum.ToObject(type, n) : throw Bad(t, type);
            }
            if (type.IsPrimitive || type == typeof(string))
                return t is JValue v ? Convert.ChangeType(v.Raw, type, CultureInfo.InvariantCulture) : throw Bad(t, type);

            if (type.IsArray)
            {
                var items = Items(t, type, type.GetElementType(), path);
                var a = Array.CreateInstance(type.GetElementType(), items.Count);
                for (int i = 0; i < items.Count; i++) a.SetValue(items[i], i);
                return a;
            }

            var made = Activator.CreateInstance(type, true);
            if (made is IDictionary map)
            {
                if (!(t is JObject entries)) throw Bad(t, type);
                var of = type.GetGenericArguments();
                foreach (var kv in entries)
                    try { map[Convert.ChangeType(kv.Key, of[0], CultureInfo.InvariantCulture)] = Read(kv.Value, of[1], path + kv.Key + "."); }
                    catch (Exception ex) { Skip(path + kv.Key, ex); }
                return map;
            }
            if (made is IList list)
            {
                foreach (var i in Items(t, type, type.GetGenericArguments()[0], path)) list.Add(i);
                return list;
            }
            Populate(t as JObject ?? throw Bad(t, type), made, path);
            return made;
        }

        private static List<object> Items(JToken t, Type type, Type of, string path)
        {
            if (!(t is JArray a)) throw Bad(t, type);
            var list = new List<object>(a.Count);
            foreach (var i in a)
                try { list.Add(Read(i, of, path)); }
                catch (Exception ex) { Skip(path + "[" + list.Count + "]", ex); }
            return list;
        }

        private static FormatException Bad(JToken t, Type type) => new FormatException($"{t.Type} doesn't fit {type.Name}");
    }

    public static class Hex
    {
        public static Color Parse(string hex) =>
            TryParse(hex, out var c) ? c : throw new FormatException("Bad color: " + hex);

        public static bool TryParse(string hex, out Color color)
        {
            color = Color.white;
            if (string.IsNullOrEmpty(hex)) return false;
            hex = hex.TrimStart('#');
            if (hex.Length == 3) hex = $"{hex[0]}{hex[0]}{hex[1]}{hex[1]}{hex[2]}{hex[2]}";
            if (hex.Length == 6) hex += "FF";
            if (hex.Length != 8 || !uint.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var v)) return false;
            color = new Color32((byte)(v >> 24), (byte)(v >> 16), (byte)(v >> 8), (byte)v);
            return true;
        }

        public static string From(Color c)
        {
            Color32 c32 = c;
            return $"#{c32.r:X2}{c32.g:X2}{c32.b:X2}{c32.a:X2}";
        }
    }
}

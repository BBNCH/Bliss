using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.Json;

namespace Bliss.Core
{
    // Instead of Newtonsoft

    public enum JTokenType { Object, Array, Integer, Float, String, Boolean, Null }

    public abstract class JToken
    {
        public abstract JTokenType Type { get; }
        public abstract JToken DeepClone();
        internal abstract void Write(StringBuilder sb, int depth);

        public virtual JToken this[string key]
        {
            get => null;
            set => throw new InvalidOperationException($"{Type} has no properties");
        }

        public virtual JToken this[int index]
        {
            get => null;
            set => throw new InvalidOperationException($"{Type} has no items");
        }

        public T Value<T>() => Json.To<T>(this);
        public T ToObject<T>() => Json.To<T>(this);

        public override string ToString()
        {
            var sb = new StringBuilder();
            Write(sb, 0);
            return sb.ToString();
        }

        // Reading

        public static JToken Parse(string text)
        {
            using var doc = JsonDocument.Parse(text, new JsonDocumentOptions
            {
                AllowTrailingCommas = true,
                CommentHandling = JsonCommentHandling.Skip,
                MaxDepth = 256,
            });
            return From(doc.RootElement);
        }

        private static JToken From(JsonElement e)
        {
            switch (e.ValueKind)
            {
                case JsonValueKind.Object:
                    var o = new JObject();
                    foreach (var p in e.EnumerateObject()) o[p.Name] = From(p.Value);
                    return o;
                case JsonValueKind.Array:
                    var a = new JArray();
                    foreach (var i in e.EnumerateArray()) a.Add(From(i));
                    return a;
                case JsonValueKind.Number: return e.TryGetInt64(out long l) ? new JValue(l) : new JValue(e.GetDouble());
                case JsonValueKind.String: return new JValue(e.GetString());
                case JsonValueKind.True: return new JValue(true);
                case JsonValueKind.False: return new JValue(false);
                default: return new JValue(null);
            }
        }

        // Conversions

        private static T Get<T>(JToken t) => t == null ? throw new ArgumentNullException(nameof(t)) : Json.To<T>(t);
        private static bool Nothing(JToken t) => t == null || t.Type == JTokenType.Null;

        public static explicit operator int(JToken t) => Get<int>(t);
        public static explicit operator long(JToken t) => Get<long>(t);
        public static explicit operator float(JToken t) => Get<float>(t);
        public static explicit operator double(JToken t) => Get<double>(t);
        public static explicit operator bool(JToken t) => Get<bool>(t);
        public static explicit operator string(JToken t) => Nothing(t) ? null : Get<string>(t);
        public static explicit operator int?(JToken t) => Nothing(t) ? null : Get<int>(t);
        public static explicit operator float?(JToken t) => Nothing(t) ? null : Get<float>(t);
        public static explicit operator bool?(JToken t) => Nothing(t) ? null : Get<bool>(t);

        public static implicit operator JToken(int v) => new JValue((long)v);
        public static implicit operator JToken(long v) => new JValue(v);
        public static implicit operator JToken(float v) => new JValue(v);
        public static implicit operator JToken(double v) => new JValue(v);
        public static implicit operator JToken(bool v) => new JValue(v);
        public static implicit operator JToken(string v) => new JValue(v);

        // Writing

        internal static void Line(StringBuilder sb, int depth) => sb.Append(Environment.NewLine).Append(' ', depth * 2);

        internal static void Quote(StringBuilder sb, string s)
        {
            sb.Append('"');
            foreach (char c in s)
                switch (c)
                {
                    case '"': sb.Append("\\\""); break;
                    case '\\': sb.Append("\\\\"); break;
                    case '\n': sb.Append("\\n"); break;
                    case '\r': sb.Append("\\r"); break;
                    case '\t': sb.Append("\\t"); break;
                    case '\b': sb.Append("\\b"); break;
                    case '\f': sb.Append("\\f"); break;
                    default:
                        if (c < ' ' || c == '\u0085' || c == '\u2028' || c == '\u2029') sb.Append("\\u").Append(((int)c).ToString("x4"));
                        else sb.Append(c);
                        break;
                }
            sb.Append('"');
        }
    }

    public sealed class JValue : JToken
    {
        public object Raw { get; }
        public JValue(object raw) => Raw = raw;

        public override JTokenType Type => Raw switch
        {
            null => JTokenType.Null,
            string => JTokenType.String,
            bool => JTokenType.Boolean,
            float or double => JTokenType.Float,
            _ => JTokenType.Integer,
        };

        public override JToken DeepClone() => new JValue(Raw);

        public override string ToString() => Convert.ToString(Raw, CultureInfo.InvariantCulture) ?? "";

        internal override void Write(StringBuilder sb, int depth)
        {
            switch (Raw)
            {
                case null: sb.Append("null"); break;
                case string s: Quote(sb, s); break;
                case bool b: sb.Append(b ? "true" : "false"); break;
                case float f: Number(sb, f.ToString("R", CultureInfo.InvariantCulture), float.IsFinite(f)); break;
                case double d: Number(sb, d.ToString("R", CultureInfo.InvariantCulture), double.IsFinite(d)); break;
                default: sb.Append(Convert.ToString(Raw, CultureInfo.InvariantCulture)); break;
            }
        }

        private static void Number(StringBuilder sb, string text, bool finite)
        {
            if (!finite) { Quote(sb, text); return; }
            sb.Append(text);
            if (text.IndexOfAny(Marks) < 0) sb.Append(".0");
        }

        private static readonly char[] Marks = { '.', 'e', 'E' };
    }

    public sealed class JArray : JToken, IEnumerable<JToken>
    {
        private readonly List<JToken> _items = new List<JToken>();

        public override JTokenType Type => JTokenType.Array;
        public int Count => _items.Count;
        public void Add(JToken t) => _items.Add(t ?? new JValue(null));

        public override JToken this[int index]
        {
            get => _items[index];
            set => _items[index] = value ?? new JValue(null);
        }

        public List<JToken>.Enumerator GetEnumerator() => _items.GetEnumerator();
        IEnumerator<JToken> IEnumerable<JToken>.GetEnumerator() => _items.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _items.GetEnumerator();

        public override JToken DeepClone()
        {
            var a = new JArray();
            foreach (var t in _items) a._items.Add(t.DeepClone());
            return a;
        }

        internal override void Write(StringBuilder sb, int depth)
        {
            if (_items.Count == 0) { sb.Append("[]"); return; }
            sb.Append('[');
            for (int i = 0; i < _items.Count; i++)
            {
                if (i > 0) sb.Append(',');
                Line(sb, depth + 1);
                _items[i].Write(sb, depth + 1);
            }
            Line(sb, depth);
            sb.Append(']');
        }
    }

    public sealed class JObject : JToken, IEnumerable<KeyValuePair<string, JToken>>
    {
        private readonly OrderedDictionary<string, JToken> _props = new OrderedDictionary<string, JToken>(StringComparer.Ordinal);

        public override JTokenType Type => JTokenType.Object;
        public int Count => _props.Count;
        public bool ContainsKey(string key) => _props.ContainsKey(key);
        public bool Remove(string key) => _props.Remove(key);

        public override JToken this[string key]
        {
            get => _props.TryGetValue(key, out var t) ? t : null;
            set => _props[key] = value ?? new JValue(null);
        }

        public OrderedDictionary<string, JToken>.Enumerator GetEnumerator() => _props.GetEnumerator();
        IEnumerator<KeyValuePair<string, JToken>> IEnumerable<KeyValuePair<string, JToken>>.GetEnumerator() => _props.GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => _props.GetEnumerator();

        public new static JObject Parse(string text) =>
            JToken.Parse(text) as JObject ?? throw new JsonException("not a JSON object");

        public override JToken DeepClone()
        {
            var o = new JObject();
            foreach (var kv in _props) o._props[kv.Key] = kv.Value.DeepClone();
            return o;
        }

        internal override void Write(StringBuilder sb, int depth)
        {
            if (_props.Count == 0) { sb.Append("{}"); return; }
            sb.Append('{');
            bool first = true;
            foreach (var kv in _props)
            {
                if (!first) sb.Append(',');
                first = false;
                Line(sb, depth + 1);
                Quote(sb, kv.Key);
                sb.Append(": ");
                kv.Value.Write(sb, depth + 1);
            }
            Line(sb, depth);
            sb.Append('}');
        }
    }
}

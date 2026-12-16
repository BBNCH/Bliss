using System;
using System.Globalization;
using Newtonsoft.Json;
using UnityEngine;

namespace Bliss.Core
{
    public sealed class ColorHexConverter : JsonConverter<Color>
    {
        public static readonly ColorHexConverter Instance = new ColorHexConverter();
        private ColorHexConverter() { }

        public override void WriteJson(JsonWriter writer, Color value, JsonSerializer serializer) =>
            writer.WriteValue(Hex.From(value));

        public override Color ReadJson(JsonReader reader, Type objectType, Color existing, bool hasExisting, JsonSerializer serializer) =>
            reader.Value is string s && Hex.TryParse(s, out var c) ? c : existing;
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

using System;
using Bliss.Core;
using UnityEngine;

namespace Bliss.Menu
{
    public sealed class MenuTheme
    {
        public string Preset = "Bliss";

        public Color Accent = Hex.Parse("#A66FFE");
        public Color AccentText = Hex.Parse("#1B1B1B");
        public Color Window = Hex.Parse("#111111");
        public Color Panel = Hex.Parse("#1A1A1A");
        public Color PanelEdge = Hex.Parse("#222222");
        public Color HeaderTop = Hex.Parse("#1C1C1C");
        public Color HeaderBottom = Hex.Parse("#282525");
        public Color Divider = Hex.Parse("#FFFFFF08");
        public Color Box = Hex.Parse("#151515");
        public Color Control = Hex.Parse("#2E2E2E");
        public Color Hover = Hex.Parse("#262626");
        public Color Popup = Hex.Parse("#1D1D1D");
        public Color Text = Hex.Parse("#E6E6E6");
        public Color TextDim = Hex.Parse("#6E6E6E");
        public Color Warn = Hex.Parse("#D9822B");

        public float Opacity = 1f;
        public float Roundness = 1f;
        public float TextSize = 1f;
        public float Spacing = 1f;
        public float Dim = 0f;
        public bool Tooltips = true;
        public float TooltipDelay = 0.45f;

        // Presets

        public const string CustomName = "Custom";

        private static readonly (string Name, string Accent, string Window, string Panel, string HeaderBottom, string Text)[] Presets =
        {
            ("Bliss",    "#A66FFE", "#111111", "#1A1A1A", "#282525", "#E6E6E6"),
            ("Midnight", "#5B8CFF", "#0C0F16", "#131824", "#1D2536", "#E3E8F2"),
            ("Crimson",  "#E5484D", "#120E0E", "#1B1515", "#2C1E1E", "#EDE3E3"),
            ("Emerald",  "#2FCB8A", "#0D1210", "#141B18", "#1E2A24", "#E2EDE7"),
            ("Amber",    "#F5A524", "#13110D", "#1C1914", "#2B261C", "#EFE9DE"),
            ("Ocean",    "#22B8CF", "#0B1214", "#121B1E", "#1A2A2E", "#E0EEF0"),
            ("Rose",     "#F472B6", "#140E12", "#1D151A", "#2D1F27", "#F0E4EA"),
            ("Mono",     "#D4D4D4", "#0E0E0E", "#171717", "#242424", "#E6E6E6"),
        };

        public static readonly string[] PresetNames = Array.ConvertAll(Presets, p => p.Name);

        public void ApplyPreset(string name)
        {
            int i = Array.IndexOf(PresetNames, name);
            if (i < 0) return;
            var p = Presets[i];
            Preset = p.Name;
            Accent = Hex.Parse(p.Accent);
            Window = Hex.Parse(p.Window);
            Panel = Hex.Parse(p.Panel);
            HeaderBottom = Hex.Parse(p.HeaderBottom);
            Text = Hex.Parse(p.Text);
            PanelEdge = Lighter(Panel, 0.03f);
            HeaderTop = Lighter(Panel, 0.008f);
            Box = Lerp(Window, Panel, 0.4f);
            Control = Lighter(Panel, 0.07f);
            Hover = Lighter(Panel, 0.045f);
            Popup = Lighter(Panel, 0.012f);
            TextDim = Lerp(Text, Panel, 0.58f);
            AccentText = Hex.Parse("#1B1B1B");
            Divider = Hex.Parse("#FFFFFF08");
            Warn = Hex.Parse("#D9822B");
        }

        public void ResetAll()
        {
            ApplyPreset("Bliss");
            Opacity = Roundness = TextSize = Spacing = 1f;
            Dim = 0f;
            Tooltips = true;
            TooltipDelay = 0.45f;
        }

        private static Color Lighter(Color c, float k) => new Color(Mathf.Clamp01(c.r + k), Mathf.Clamp01(c.g + k), Mathf.Clamp01(c.b + k), c.a);
        private static Color Lerp(Color a, Color b, float t) => Color.Lerp(a, b, t);

        public Color Faded(Color c) { c.a *= Mathf.Clamp(Opacity, 0.4f, 1f); return c; }
    }

    public static class Metrics
    {
        private static MenuTheme T => MenuSystem.Theme;
        private static float Round => Mathf.Clamp(T.Roundness, 0f, 2f);
        private static float TextK => Mathf.Clamp(T.TextSize, 0.85f, 1.3f);
        private static float SpaceK => Mathf.Clamp(T.Spacing, 0.8f, 1.3f);

        public const float WindowPad = 10f;
        public const float PanelGap = 10f;
        public const float HandleH = 8f;
        public static float WindowRadius => 9f * Round;

        public const float Pad = 16f;
        public static float TitleH => Mathf.Round(36f * SpaceK);
        public const float BodyTop = 6f;
        public const float BodyBottom = 8f;
        public static float Radius => 7f * Round;

        public static float RowH => Mathf.Round(Mathf.Max(34f * SpaceK, 26f * TextK));
        public static float SliderH => Mathf.Round(Mathf.Max(38f * SpaceK, 30f * TextK));
        public static float ButtonRowH => Mathf.Round(Mathf.Max(34f * SpaceK, 26f * TextK));
        public static float ButtonH => Mathf.Round(18f * TextK);
        public static float ButtonSize => 11f * TextK;
        public static float Box => Mathf.Round(13f * TextK);
        public static float FontSize => 12f * TextK;
        public static float TitleSize => 13f * TextK;
        public static float SmallSize => 11f * TextK;

        public static float PopupItemH => Mathf.Round(Mathf.Max(24f * SpaceK, 20f * TextK));
        public const float PopupMaxH = 320f;
        public const float ScrollStep = 60f;
    }
}

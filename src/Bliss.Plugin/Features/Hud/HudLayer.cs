using Bliss.Render;

namespace Bliss.Features.Hud
{
    internal static class HudLayer
    {
        private static DrawLayer _layer;
        public static DrawLayer Get() => _layer ?? (_layer = DrawLayer.Create("Hud", 10));
    }
}

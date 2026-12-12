using Bliss.Core;
using UnityEngine;

namespace Bliss.Render
{
    public static class Images
    {
        private static Texture2D _droplet;
        private static bool _tried;

        public static Texture2D Droplet
        {
            get
            {
                if (_droplet == null && !_tried && BlissAssets.Loaded)
                {
                    _tried = true;
                    _droplet = BlissAssets.Get<Texture2D>("droplet");
                    if (_droplet != null) _droplet.hideFlags = HideFlags.DontUnloadUnusedAsset;
                }
                return _droplet;
            }
        }

        public static readonly Color Purple = Hex.Parse("#A66FFE");
    }
}

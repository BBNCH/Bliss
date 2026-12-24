using System;
using UnityEngine;

namespace Bliss.Core
{
    public sealed class Notice : MonoBehaviour
    {
        public Notice(IntPtr pointer) : base(pointer) { }

        internal string Text;

        private void OnGUI()
        {
            if (Text == null) return;
            try
            {
                const float w = 490f, h = 170f;
                float x = (Screen.width - w) / 2f, y = 40f;
                GUI.depth = -1000;
                GUI.Box(new Rect(x, y, w, h), "");
                GUI.Box(new Rect(x, y, w, h), "");
                var style = new GUIStyle(GUI.skin.label) { alignment = TextAnchor.UpperCenter, fontSize = 15, wordWrap = true };
                style.normal.textColor = new Color(1f, 0.78f, 0.45f);
                GUI.Label(new Rect(x + 16f, y + 14f, w - 32f, h - 60f), Text, style);
                if (GUI.Button(new Rect(x + w / 2f - 50f, y + h - 38f, 100f, 26f), "OK")) Close();
            }
            catch (Exception ex) { Close(); Log.ErrorOnce("notice", ex); }
        }

        private void Close()
        {
            Text = null;
            Destroy(this);
        }
    }
}

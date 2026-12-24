using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace Bliss.Core
{
    public static class Hotkey
    {
        public static bool Down(KeyCode key) =>
            Usable(key) && Input.GetKeyDown(key) && !Menu.MenuSystem.IsCapturingKey && !Typed(key);

        public static bool Held(KeyCode key) =>
            Usable(key) && Input.GetKey(key) && !Menu.MenuSystem.IsCapturingKey && !Typed(key);

        public static bool Toggle(KeyCode key, ref bool on, string name)
        {
            if (!Down(key)) return false;
            Flip(ref on, name);
            return true;
        }

        public static void Flip(ref bool on, string name)
        {
            on = !on;
            Menu.MenuSystem.MarkDirty();
            Menu.MenuSystem.Toast(name + (on ? " on" : " off"));
        }

        public static bool Synthetic(KeyCode key) => key >= KeyCode.F13 && key <= KeyCode.F15;

        private static bool Typed(KeyCode key)
        {
            if (key >= KeyCode.Insert && key != KeyCode.Home && key != KeyCode.End && (key < KeyCode.Numlock || key > KeyCode.AltGr)) return false;
            var events = EventSystem.current;
            var box = events != null ? events.currentSelectedGameObject : null;
            if (box == null) return false;
            return box.TryGetComponent(out TMP_InputField text) ? text.isFocused : box.TryGetComponent(out InputField old) && old.isFocused;
        }

        private static bool Usable(KeyCode key) => key != KeyCode.None && !Synthetic(key);
    }
}

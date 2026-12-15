using UnityEngine;

namespace Bliss.Core
{
    public static class Hotkey
    {
        public static bool Down(KeyCode key) =>
            Usable(key) && Input.GetKeyDown(key) && !Menu.MenuSystem.IsCapturingKey;

        public static bool Held(KeyCode key) =>
            Usable(key) && Input.GetKey(key) && !Menu.MenuSystem.IsCapturingKey;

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

        private static bool Usable(KeyCode key) => key != KeyCode.None && !Synthetic(key);
    }
}

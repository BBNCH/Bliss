using UnityEngine;

namespace Bliss.Core
{
    public static class Hotkey
    {
        public static bool Down(KeyCode key) =>
            Usable(key) && Input.GetKeyDown(key) && !Menu.MenuSystem.IsCapturingKey;

        public static bool Held(KeyCode key) =>
            Usable(key) && Input.GetKey(key) && !Menu.MenuSystem.IsCapturingKey;

        public static bool Synthetic(KeyCode key) => key >= KeyCode.F13 && key <= KeyCode.F15;

        private static bool Usable(KeyCode key) => key != KeyCode.None && !Synthetic(key);
    }
}

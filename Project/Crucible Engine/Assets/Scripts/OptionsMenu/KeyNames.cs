/*************************************************************************
* \file:         KeyNames.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          29 December 2026
* \version       1.0
* \brief         Key names as the player reads them: "MouseLeft" is
*                "Left Click", "LeftShift" is "Left Shift", "Num1" is "1".
*
* \details
*    The engine's names (InputBinding.GetKeyText) are the ones it saves, so
*    they stay as they are; this only changes what is shown:
*
*        label.Text = KeyNames.Full(binding.GetKeyText());   // "Ctrl+Left Click"
*
*    The key rows of the options menu, the prompts on the part card and the
*    pull tab of the Upgrade menu use it. The small boxes on the HUD have
*    less room and use MechHud.ShortKey ("LMB").
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
using System.Text;

namespace Crucible.Scripts
{
    public static class KeyNames
    {
        /// <summary>
        /// The name to show for a key text. Modifiers stay in front ("Ctrl+K"), and several keys
        /// joined with "/" ("W/S/A/D") are named one by one. Null or empty gives "-".
        /// </summary>
        public static string Full(string text)
        {
            if (string.IsNullOrEmpty(text)) return "-";
            if (text.IndexOf('/') >= 0)
            {
                string[] keys = text.Split('/');
                for (int i = 0; i < keys.Length; i++) keys[i] = Full(keys[i]);
                return string.Join("/", keys);
            }
            int modifiers = text.LastIndexOf('+') + 1;
            return text.Substring(0, modifiers) + One(text.Substring(modifiers));
        }

        /// <summary>
        /// "QuickBoost" is "Quick Boost", "UpgradeCard1" is "Upgrade Card 1": a space before each
        /// capital or number that follows a small letter.
        /// </summary>
        public static string Spaced(string name)
        {
            var spaced = new StringBuilder(name.Length + 4);
            for (int i = 0; i < name.Length; i++)
            {
                if (i > 0 && char.IsLower(name[i - 1]) && (char.IsUpper(name[i]) || char.IsDigit(name[i]))) spaced.Append(' ');
                spaced.Append(name[i]);
            }
            return spaced.ToString();
        }

        static string One(string key)
        {
            switch (key)
            {
                case "MouseLeft":       return "Left Click";
                case "MouseRight":      return "Right Click";
                case "MouseMiddle":     return "Middle Click";
                case "MouseScrollUp":   return "Wheel Up";
                case "MouseScrollDown": return "Wheel Down";
                case "LeftControl":     return "Left Ctrl";
                case "RightControl":    return "Right Ctrl";
                case "GraveAccent":     return "`";
                case "Apostrophe":      return "'";
                case "Comma":           return ",";
                case "Minus":           return "-";
                case "Period":          return ".";
                case "Slash":           return "/";
                case "Backslash":       return "\\";
                case "Semicolon":       return ";";
                case "Equal":           return "=";
                case "LeftBracket":     return "[";
                case "RightBracket":    return "]";
                case "GamepadLeftStick":  return "L3";   // the stick pressed in
                case "GamepadRightStick": return "R3";
                case "GamepadDpad":       return "D-pad";
            }
            if (key.StartsWith("GamepadDpad")) return "D-pad " + key.Substring(11);
            if (key.StartsWith("Gamepad")) return key.Substring(7);                  // "A", "LT", "Start"
            if (key.StartsWith("MouseButton")) return "Mouse " + key.Substring(11);
            if (key.StartsWith("KP")) return "Numpad " + key.Substring(2);
            if (key.Length == 4 && key.StartsWith("Num")) return key.Substring(3);   // "Num1", but not "NumLock"
            return Spaced(key);
        }
    }
}

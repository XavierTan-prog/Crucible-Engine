/*************************************************************************
* \file:         MenuPad.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          29 December 2026
* \version       1.0
* \brief         What the menus ask about the gamepad: is it the device in
*                use, and was its Back button (B) pressed?
*
* \details
*    Moving through a menu and clicking need nothing here: the engine moves
*    the mouse for the pad (UI.GamepadNavigation). Back is each menu's own
*    step, so each asks:
*
*        if (MenuPad.BackPressed) CloseOptions();
*
*    B is also a button the player can give to an action, and the answer
*    "keep" to the key list's "Swap?" question. The key list says when it is
*    waiting for a button (HoldBack), and B is not Back then.
*
* \history
*    -v1.0 First version.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public static class MenuPad
    {
        private static int heldFrame = -10;
        private static int checkedFrame = -1;
        private static bool inUse;

        /// <summary>Did the player last use the gamepad, not the keyboard or mouse?</summary>
        public static bool InUse
        {
            get
            {
                int frame = Time.FrameCount;
                if (frame != checkedFrame)
                {
                    checkedFrame = frame;
                    inUse = InputActions.CurrentControlScheme == "Gamepad";
                }
                return inUse;
            }
        }

        /// <summary>Was B pressed this frame, to go one step back?</summary>
        public static bool BackPressed
        {
            // One frame of slack: the caller may update before the key list does, or after it.
            get { return Input.IsPressed(KeyCode.GamepadB) && System.Math.Abs(Time.FrameCount - heldFrame) > 1; }
        }

        /// <summary>B means something else now: call it every frame that is so.</summary>
        public static void HoldBack() { heldFrame = Time.FrameCount; }
    }
}

/*************************************************************************
* \file:         MenuSkip.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          22 December 2026
* \version       1.0
* \brief         The main menu's "skip this animation" press: which keys
*                count, and whether this frame's press is already used up.
*
* \details
*    MainMenuIntro (the boot intro) and MainMenuFlow (everything after it)
*    ask this class, so every animation in the menu skips with the same keys:
*    click, Space, Enter, or A / Start on a controller. The keys are fixed,
*    not Input Actions: they are menu keys, so rebinding the game's controls
*    must not be able to take the skip away.
*
*    A skip fast-forwards: what is playing rushes to its end in MainMenuFlow's
*    skipSeconds (MenuTween.Rush), so you still see where the camera went.
*    Only the intro fades out and in instead (MainMenuIntro.skipFade): there
*    is too much of it to rush through.
*
*    One press does one thing. A press lasts a whole frame and every script
*    can see it, so the click that lands the quest stones would also pick
*    the stone under the mouse a moment later in the same frame. Whoever
*    acts on a press calls Use(); the others check Used first.
*
*    A skip calls UseFor() instead: every press until the rush is over, and
*    for AfterSeconds more, counts as used too. A double click's second half
*    lands up to ~0.4 s after the first, so just after the rush: without
*    this it opened whatever table or stone had turned up under the mouse.
*
*    The title's buttons are the UI's, which doesn't ask this class, so
*    MainMenuIntro and MainMenuFlow make them clickable only once Used is
*    false. The other views' buttons fade in as a move, which ignores clicks
*    for longer than that anyway.
*
*    Unity: a small static helper around Input.anyKeyDown; the new Input
*    System's UI Submit / Cancel actions do a similar job.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public static class MenuSkip
    {
        /// <summary>
        /// Seconds after a skip has ended in which presses still do nothing. Longer catches slower
        /// double clicks; much longer, and a click meant for what the skip led to feels ignored.
        /// </summary>
        public const float AfterSeconds = 0.2f;

        // The frame (Time.FrameCount) whose press has been acted on. -1 = none yet.
        private static int usedFrame = -1;
        // UseFor: presses from usedFrom until usedUntil (Time.ElapsedTime) are used up. Both ends are
        // kept, as statics outlive the scene: if the clock starts again at 0, that is before usedFrom.
        private static double usedFrom, usedUntil;

        /// <summary>A skip press while an animation owns the whole screen (the intro, a camera move): any click, and Esc too.</summary>
        public static bool Pressed
        {
            get
            {
                return KeyPressed || Input.IsPressed(KeyCode.MouseLeft) || Input.IsPressed(KeyCode.Escape)
                    || Input.IsPressed(KeyCode.GamepadA) || Input.IsPressed(KeyCode.GamepadB);
            }
        }

        /// <summary>
        /// A skip press while a view's buttons are up: a click on a button belongs to that button,
        /// and Esc means Back, so neither counts here.
        /// </summary>
        public static bool PressedInView
        {
            get { return KeyPressed || (Input.IsPressed(KeyCode.MouseLeft) && !Input.IsPointerOverUI); }
        }

        /// <summary>
        /// True when a press now must do nothing: something has acted on this frame's press already,
        /// or a skip is still running or has only just ended.
        /// </summary>
        public static bool Used
        {
            get
            {
                double now = Time.ElapsedTimeAsDouble;
                return usedFrame == Time.FrameCount || (now >= usedFrom && now < usedUntil);
            }
        }

        /// <summary>This frame's press has done its one thing: nothing else may act on it.</summary>
        public static void Use() { usedFrame = Time.FrameCount; }

        /// <summary>This frame's press was a skip that takes `seconds`: no press counts until AfterSeconds after it.</summary>
        public static void UseFor(float seconds)
        {
            Use();
            usedFrom = Time.ElapsedTimeAsDouble;
            usedUntil = usedFrom + seconds + AfterSeconds;
        }

        private static bool KeyPressed
        {
            get
            {
                // Not the pad's A: in the menus it is the mouse button (UI.GamepadNavigation), so on a
                // button of the UI it must not skip either.
                return Input.IsPressed(KeyCode.Space) || Input.IsPressed(KeyCode.Enter) || Input.IsPressed(KeyCode.GamepadStart);
            }
        }

    }   // MENUSKIP CLASS

}   // NAMESPACE CRUCIBLE.SCRIPTS

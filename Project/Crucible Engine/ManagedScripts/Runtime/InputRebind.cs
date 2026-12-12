/*************************************************************************
* \file:         InputRebind.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.1
* \brief         "Press a key": listens for the new key of one binding, for
*                an options menu's rebind button. Part of
*                Crucible.ScriptCore.dll.
*
* \details
*    Unity's PerformInteractiveRebinding, polled instead of called back:
*
*        // the row's button was clicked:
*        InputRebind.Start(binding, "Up", allowMouse: true);
*        label.Text = "Press a key... (Esc to cancel)";
*
*        // every OnUpdate:
*        if (InputRebind.CurrentState == InputRebind.State.Done && waiting) {
*            waiting = false;
*            if (InputRebind.Conflict != "") ...ask "Swap with " + InputRebind.Conflict + "?"
*            binding.ApplyOverride(InputRebind.Result, "Up");
*        }
*
*    A key (with Ctrl / Shift / Alt held: "Ctrl+K"), a modifier pressed and
*    let go on its own ("LeftShift"), or a gamepad button. Only the
*    binding's control scheme's devices count. Escape cancels. While it
*    listens, every action reads as not pressed, so the key only rebinds.
*    Done stays Done until the next Start: apply the result once.
*
*    C++ side: Engine/src/Input/InputRebind.h and
*    Engine/src/Scripting/Bindings/InputActionBindings.cpp.
*
*    v1.1 (11 December 2026): ConflictBindingId, ConflictPart and
*    SwapWithConflict, for the options menu's "Swap?".
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>Listens for the new key of one binding ("press a key").</summary>
    public static class InputRebind
    {
        public enum State
        {
            Idle,           // never started
            Listening,      // waiting for a key
            Done,           // Result has the key
            Cancelled       // Escape or Cancel(): keep the old key
        }

        /// <summary>
        /// Starts listening for `binding` (its `part` for a composite: "Up"). allowMouse: mouse buttons
        /// count too (a fire button's row). False if the binding has no key there (a stick).
        /// </summary>
        public static bool Start(InputBinding binding, string part = "", bool allowMouse = false)
        {
            return binding != null && StartInternal(binding.Id, part ?? "", allowMouse ? 1 : 0) != 0;
        }

        /// <summary>Stops listening (CurrentState becomes Cancelled).</summary>
        public static void Cancel() { CancelInternal(); }

        public static State CurrentState => (State)GetStateInternal();

        public static bool IsListening => CurrentState == State.Listening;

        /// <summary>The key pressed, as text ("Ctrl+K"), once Done. Give it to InputBinding.ApplyOverride.</summary>
        public static string Result => GetResultInternal() ?? "";

        /// <summary>
        /// Once Done: who else in the same map already uses Result, or "": "Map/Action"
        /// ("Player/ShoulderLeft"), or "Map/Action/Part" for a composite's part ("Player/Move/Down").
        /// Another part of the binding's own composite counts too (Up and Down on one key cancel out).
        /// </summary>
        public static string Conflict => GetConflictInternal() ?? "";

        /// <summary>Once Done with a Conflict: the id of the binding that already uses Result (0 if none).</summary>
        public static ulong ConflictBindingId => GetConflictBindingIdInternal();

        /// <summary>Once Done with a Conflict: that binding's part ("Down"), or "" for a plain key.</summary>
        public static string ConflictPart => GetConflictPartInternal() ?? "";

        /// <summary>
        /// Once Done with a Conflict: gives the conflicting binding `oldKey` - the key the rebound
        /// binding had before - so the two swap. Call it with the ApplyOverride of Result. False if
        /// there is no conflict or the key text is not a key.
        /// </summary>
        public static bool SwapWithConflict(string oldKey)
        {
            ulong id = ConflictBindingId;
            return id != 0 && SetOverrideInternal(id, ConflictPart, oldKey ?? "") != 0;
        }

        // --- internal calls (InputActionBindings.cpp) ------------------------------------ //

        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int StartInternal(ulong id, string part, int allowMouse);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int CancelInternal();
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetStateInternal();
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern string GetResultInternal();
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern string GetConflictInternal();
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern ulong GetConflictBindingIdInternal();
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern string GetConflictPartInternal();
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int SetOverrideInternal(ulong id, string part, string keyText);
    }
}

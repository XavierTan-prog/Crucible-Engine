/*************************************************************************
* \file:         InputAction.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.1
* \brief         One named action of the game's Input Actions asset
*                ("Player/Jump"). Part of Crucible.ScriptCore.dll.
*
* \details
*    Unity's InputAction. A script gets it from an InputActionReference
*    field, picked in the Inspector, which keeps working when the team
*    renames the action (InputActionReference.cs):
*
*        public InputActionReference jump, move;      // set in the Inspector
*        public override void OnUpdate(float deltaTime)
*        {
*            if (jump.Action.WasPressedThisFrame()) Jump();
*            Vector2 walk = move.Action.ReadVector2();   // x right, y forward, length <= 1
*        }
*
*    InputActions.FindAction("Player/Jump") still works for a quick test,
*    but a rename breaks it.
*
*    v1.1 (12 December 2026): Path, Name and MapName are the names now (a
*    reference follows a rename); ActionMap.
*
*    Which keys an action uses lives in Assets/Config/Game.inputactions
*    (edited in the editor's Input Actions window), plus the player's own
*    rebinds. A script never names a key, so rebinding never touches it.
*
*    A wrong name logs one error and gives an action that is never pressed
*    (IsValid false), rather than null: a typo shows in the log instead of
*    throwing every frame. While the action's map is off (a pause menu turned
*    "Player" off) it reads as not pressed, value 0.
*
*    C++ side: Engine/src/Scripting/Bindings/InputActionBindings.cpp.
*
**************************************************************************/
using System.Runtime.CompilerServices;

namespace Crucible
{
    /// <summary>What an action gives: a press, one number, or two.</summary>
    public enum InputActionType
    {
        Button,     // pressed or not (Jump, Fire)
        Axis,       // one number, -1 .. 1 (a 1D axis)
        Vector2     // two numbers (Move, Look)
    }

    /// <summary>A named action ("Player/Jump"). Get one from InputActions.FindAction.</summary>
    public sealed class InputAction
    {
        internal const uint InvalidSlot = 0xFFFFFFFF;
        private readonly uint slot;

        // What it was asked for by ("Player/Jump", or "id 0x..." for a missing reference): the
        // Path while there is no such action, so a log line still says which one.
        private readonly string foundAs;

        internal InputAction(string foundAs, uint slot)
        {
            this.foundAs = foundAs ?? "";
            this.slot = slot;
        }

        /// <summary>
        /// "Map/Action" as the asset names it NOW. An action from an InputActionReference follows a
        /// rename, so this is the new name after one; FindAction's is the name it was found by.
        /// </summary>
        public string Path
        {
            get
            {
                string live = IsValid ? GetPathInternal(slot) : null;
                return string.IsNullOrEmpty(live) ? foundAs : live;
            }
        }

        /// <summary>The action's name ("Jump").</summary>
        public string Name { get { string path = Path; int slash = path.IndexOf('/'); return slash < 0 ? path : path.Substring(slash + 1); } }

        /// <summary>The map it is in ("Player").</summary>
        public string MapName { get { string path = Path; int slash = path.IndexOf('/'); return slash < 0 ? "" : path.Substring(0, slash); } }

        /// <summary>Its map, to switch the whole map on or off (a menu turns "Player" off). Unity: actionMap.</summary>
        public InputActionMap ActionMap => InputActions.FindActionMap(MapName);

        /// <summary>False when there is no such action (a wrong name, a deleted action): it then never reads as pressed.</summary>
        public bool IsValid => slot != InvalidSlot;

        // --- reading (Unity's names) ------------------------------------------------------- //

        /// <summary>Held this frame. An Axis or Vector2: pushed at least halfway.</summary>
        public bool IsPressed() { int v; return IsPressedInternal(slot, out v) != 0 && v != 0; }

        /// <summary>Went down this frame: true for exactly one frame per press.</summary>
        public bool WasPressedThisFrame() { int v; return WasPressedThisFrameInternal(slot, out v) != 0 && v != 0; }

        /// <summary>Came up this frame: true for exactly one frame per release.</summary>
        public bool WasReleasedThisFrame() { int v; return WasReleasedThisFrameInternal(slot, out v) != 0 && v != 0; }

        /// <summary>
        /// Its interaction completed this frame: held long enough (Hold), let go quickly (Tap),
        /// the last tap (MultiTap). With no interaction it is the same as WasPressedThisFrame.
        /// </summary>
        public bool WasPerformedThisFrame() { int v; return WasPerformedThisFrameInternal(slot, out v) != 0 && v != 0; }

        /// <summary>An interaction has started and not finished: a Hold being held, a MultiTap between taps.</summary>
        public bool IsInProgress() { int v; return IsInProgressInternal(slot, out v) != 0 && v != 0; }

        /// <summary>How far a Hold is, 0 .. 1, for a "hold to ..." ring.</summary>
        public float GetTimeoutCompletionPercentage() { float v; return GetTimeoutCompletionPercentageInternal(slot, out v) != 0 ? v : 0f; }

        /// <summary>
        /// One number: an Axis's value, a Button's 0 .. 1, a Vector2's length. Unity: ReadValue&lt;float&gt;().
        /// </summary>
        public float ReadValue() { float v; return ReadValueInternal(slot, out v) != 0 ? v : 0f; }

        /// <summary>
        /// Two numbers: a Vector2's (x, y); an Axis or Button gives (value, 0). Keys and sticks stay
        /// within length 1; mouse movement is pixels this frame (do not scale it by deltaTime).
        /// Unity: ReadValue&lt;Vector2&gt;().
        /// </summary>
        public Vector2 ReadVector2() { Vector2 v; return ReadVector2Internal(slot, out v) != 0 ? v : Vector2.Zero; }

        /// <summary>The keys as text for a prompt or a menu ("Space / GamepadA"); only one scheme's if given ("Gamepad").</summary>
        public string GetBindingDisplayString(string controlScheme = null)
        {
            return GetBindingDisplayStringInternal(slot, controlScheme) ?? "";
        }

        // --- what it is (options menu) ----------------------------------------------------- //

        /// <summary>Button, Axis or Vector2.</summary>
        public InputActionType Type { get { int type, rebindable, count; return GetActionInfoInternal(slot, out type, out rebindable, out count) != 0 ? (InputActionType)type : InputActionType.Button; } }

        /// <summary>May the player rebind it? (The pause key and the debug keys may not.)</summary>
        public bool Rebindable { get { int type, rebindable, count; return GetActionInfoInternal(slot, out type, out rebindable, out count) != 0 && rebindable != 0; } }

        /// <summary>Its bindings: one per key, composite (W/A/S/D) or stick, each in a control scheme.</summary>
        public InputBinding[] Bindings
        {
            get
            {
                int type, rebindable, count;
                if (GetActionInfoInternal(slot, out type, out rebindable, out count) == 0) return new InputBinding[0];
                var bindings = new InputBinding[count];
                for (int i = 0; i < count; ++i) bindings[i] = new InputBinding(this, slot, i);
                return bindings;
            }
        }

        public override string ToString() { return Path; }

        // --- internal calls (InputActionBindings.cpp) ------------------------------------ //

        [MethodImpl(MethodImplOptions.InternalCall)] private static extern string GetPathInternal(uint slot);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int IsPressedInternal(uint slot, out int value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int WasPressedThisFrameInternal(uint slot, out int value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int WasReleasedThisFrameInternal(uint slot, out int value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int WasPerformedThisFrameInternal(uint slot, out int value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int IsInProgressInternal(uint slot, out int value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetTimeoutCompletionPercentageInternal(uint slot, out float value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int ReadValueInternal(uint slot, out float value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int ReadVector2Internal(uint slot, out Vector2 value);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern string GetBindingDisplayStringInternal(uint slot, string scheme);
        [MethodImpl(MethodImplOptions.InternalCall)] private static extern int GetActionInfoInternal(uint slot, out int type, out int rebindable, out int bindingCount);
    }
}

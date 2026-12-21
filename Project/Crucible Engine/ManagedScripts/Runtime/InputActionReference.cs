/*************************************************************************
* \file:         InputActionReference.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          12 December 2026
* \version       1.0
* \brief         A script field that points at one action of the game's
*                Input Actions asset, picked in the Inspector. Part of
*                Crucible.ScriptCore.dll.
*
* \details
*    Unity's InputActionReference, same shape (Unity writes .action, we
*    write .Action):
*
*        public InputActionReference jump;            // pick Player/Jump in the Inspector
*        public override void OnUpdate(float deltaTime)
*        {
*            if (jump.Action.WasPressedThisFrame()) Jump();
*        }
*
*    Why not just InputActions.FindAction("Player/Jump")? The scene saves
*    the action's ID (Game.inputactions' "id"), not its name, so renaming
*    Jump to Hop or Player to Pilot changes nothing here; a name in code
*    stops matching and Jump silently stops working.
*
*    The Inspector shows the field as a dropdown of every "Map/Action".
*    If the action is deleted it shows "(missing)" in red, and .Action is
*    invalid (IsValid false) and reads as never pressed, the same as a
*    wrong name. A field left empty in the Inspector is null, like an
*    empty AudioClip field.
*
*    Created by the engine only: native code writes `assetId` into a new
*    object without running a constructor (ScriptRuntime.cpp, WriteFields,
*    the same path as AudioClip) - keep that field name.
*
**************************************************************************/

namespace Crucible
{
    /// <summary>One action of the game's Input Actions, picked in the Inspector. Survives renames.</summary>
    public sealed class InputActionReference
    {
        // Written by native code (ScriptRuntime.cpp, WriteFields). Do not rename: the name is how
        // C++ finds it, shared with the asset fields (Prefab, AudioClip, ...).
#pragma warning disable 0649 // assigned from C++, which the compiler cannot see
        private ulong assetId;
#pragma warning restore 0649

        // Looked up on first use and kept, since an id never changes. Not kept while invalid, so
        // an action added back (an undo in the editor during Play) is found on the next use.
        private InputAction action;

        private InputActionReference() {}

        /// <summary>The action's id in Game.inputactions (the Input Actions window shows it).</summary>
        public ulong ActionId { get { return assetId; } }

        /// <summary>
        /// The action. Keep it in a field from OnCreate if you like: it follows renames. Invalid
        /// (never pressed) if the action was deleted. Unity: InputActionReference.action.
        /// </summary>
        public InputAction Action
        {
            get
            {
                if (action == null || !action.IsValid) action = InputActions.FindActionById(assetId);
                return action;
            }
        }

        /// <summary>False if the action was deleted from Game.inputactions (also mid-Play, in the editor).</summary>
        // Asks by id each time rather than Action.IsValid: a kept action only says it was found
        // once, so it stays "valid" (reading never pressed) if the window deletes it during Play.
        public bool IsValid { get { return InputActions.FindActionById(assetId).IsValid; } }

        /// <summary>The action's map, for a script that switches a whole map off (a pause menu turns Player off).</summary>
        public InputActionMap Map { get { return Action.ActionMap; } }

        /// <summary>"Map/Action", the action's name now.</summary>
        public override string ToString() { return Action.Path; }
    }
}

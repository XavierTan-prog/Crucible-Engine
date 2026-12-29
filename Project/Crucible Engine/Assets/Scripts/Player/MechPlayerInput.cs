/*************************************************************************
* \file:         MechPlayerInput.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.2
* \brief         MechPlayer, part: the controls it reads, as Input Actions
*                (Unity's MechPlayerInput: devices -> actions).
*
* \details
*    Every control the mech reads is an action in Assets/Config/
*    Game.inputactions, picked in the Inspector (the "... Input" fields on
*    Mech Player.cprefab). The player's rebinds (options menu) and the
*    team's key changes (the editor's Input > Input Actions Window) reach
*    the mech without touching any script:
*
*        Player/Move                     walk: W/A/S/D, left stick
*        Player/Jump                     the legs' ability: Space, pad A
*        Player/QuickBoost               dash: Left Shift, pad B
*        Player/FireLeft, FireRight      arm weapons: mouse left / right
*        Player/ShoulderLeft, Right      shoulder weapons: Q, E
*        Player/Reload                   R
*        Player/HeadAbility, TorsoAbility   Tab, Left Ctrl
*        Player/Interact                 open / close the part swap: F
*        Player/Scrap                    held: scrap the part for EXP: F too
*        Player/CyclePart                nearby part (Axis): V or wheel down
*                                        = next, wheel up = previous
*        Player/CycleAimMode             Free Aim -> Soft -> Hard Lock: Z, right stick press
*        Player/Look, LookStick          the hard-lock look offset: mouse, right stick
*        Debug/Damage, Debug/Heal        K, H: in the editor only (the map
*                                        is off in the built game)
*
*    The fields are InputActionReferences (Unity's type and shape), which
*    the scene saves by the action's id: renaming Jump to Hop, or Player to
*    Pilot, in the Input Actions window keeps the mech working. A name in
*    code (InputActions.FindAction("Player/Jump")) would stop matching.
*
*    Unity's names: an action's IsPressed() is "held" and
*    WasPressedThisFrame() is "went down this frame" - the old
*    Input.IsDown and Input.IsPressed. While the pause menu has the Player
*    map off, every Player action reads as not pressed.
*
*    History
*    -v1.0       actions found by name in OnCreate
*    -v1.1       actions picked in the Inspector (InputActionReference),
*                so a rename in the asset keeps working
*    -v1.2       Player/Scrap, its own action (it was Interact, held)
*
**************************************************************************/
namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        // Picked in the Inspector; set on Mech Player.cprefab. "Input" on the end keeps them apart
        // from the cached actions below and from locals such as `move` in OnUpdate.
        public InputActionReference moveInput;
        public InputActionReference jumpInput;
        public InputActionReference quickBoostInput;
        public InputActionReference fireLeftInput;
        public InputActionReference fireRightInput;
        public InputActionReference shoulderLeftInput;
        public InputActionReference shoulderRightInput;
        public InputActionReference reloadInput;
        public InputActionReference headAbilityInput;
        public InputActionReference torsoAbilityInput;
        public InputActionReference interactInput;
        public InputActionReference cyclePartInput;
        public InputActionReference cycleAimModeInput;
        public InputActionReference lookInput;
        public InputActionReference lookStickInput;
        public InputActionReference debugDamageInput;
        public InputActionReference debugHealInput;

        // Player/Scrap, by its id in the asset, which a rename keeps too. Not an Inspector field: the
        // player is copied into every scene, and each copy would need it set.
        const ulong ScrapActionId = 0xa4e19c5d7320f68bUL;

        /// <summary>The action that scraps a part when held (the part card names its key).</summary>
        public InputAction ScrapAction { get { return scrapAction; } }

        // The actions themselves, read every frame. Kept from OnCreate so the reads never touch a
        // null field: an empty Inspector field becomes an action that is never pressed.
        InputAction moveAction, jumpAction, quickBoostAction;
        InputAction fireLeftAction, fireRightAction, shoulderLeftAction, shoulderRightAction;
        InputAction reloadAction, headAbilityAction, torsoAbilityAction;
        InputAction interactAction, scrapAction, cyclePartAction, cycleAimModeAction;
        InputAction lookAction, lookStickAction;
        InputAction debugDamageAction, debugHealAction;

        // Once, from OnCreate. Safe to keep: an action handle follows renames, and an action
        // deleted from the asset reads as never pressed (the Inspector shows it as "(missing)").
        void FindInputActions()
        {
            moveAction          = ActionOf(moveInput,          "moveInput");
            jumpAction          = ActionOf(jumpInput,          "jumpInput");
            quickBoostAction    = ActionOf(quickBoostInput,    "quickBoostInput");
            fireLeftAction      = ActionOf(fireLeftInput,      "fireLeftInput");
            fireRightAction     = ActionOf(fireRightInput,     "fireRightInput");
            shoulderLeftAction  = ActionOf(shoulderLeftInput,  "shoulderLeftInput");
            shoulderRightAction = ActionOf(shoulderRightInput, "shoulderRightInput");
            reloadAction        = ActionOf(reloadInput,        "reloadInput");
            headAbilityAction   = ActionOf(headAbilityInput,   "headAbilityInput");
            torsoAbilityAction  = ActionOf(torsoAbilityInput,  "torsoAbilityInput");
            interactAction      = ActionOf(interactInput,      "interactInput");
            scrapAction         = InputActions.FindActionById(ScrapActionId);
            cyclePartAction     = ActionOf(cyclePartInput,     "cyclePartInput");
            cycleAimModeAction  = ActionOf(cycleAimModeInput,  "cycleAimModeInput");
            lookAction          = ActionOf(lookInput,          "lookInput");
            lookStickAction     = ActionOf(lookStickInput,     "lookStickInput");
            debugDamageAction   = ActionOf(debugDamageInput,   "debugDamageInput");
            debugHealAction     = ActionOf(debugHealInput,     "debugHealInput");
        }

        // An empty field would throw on every read; this warns once and gives an action that is
        // never pressed instead (id 0 finds nothing, quietly), so one missed field costs only
        // that control. A deleted action needs no check: .Action already logs it and reads false.
        InputAction ActionOf(InputActionReference reference, string field)
        {
            if (reference != null) return reference.Action;
            Log.Warning($"MechPlayer: '{field}' has no action set in the Inspector, so it never fires.");
            return InputActions.FindActionById(0);
        }

        /// <summary>Walk input: x right, y forward, length at most 1 (keys and stick together).</summary>
        Vector2 ReadMove()
        {
            return MechMath.ClampLength(moveAction.ReadVector2(), 1f);
        }

        /// <summary>The fire action of a weapon socket, or null for a socket with no weapon.</summary>
        InputAction AttackAction(MechSocket socket)
        {
            switch (socket)
            {
                case MechSocket.ShoulderL: return shoulderLeftAction;
                case MechSocket.ShoulderR: return shoulderRightAction;
                case MechSocket.ArmL:      return fireLeftAction;
                case MechSocket.ArmR:      return fireRightAction;
                default:                   return null;
            }
        }
    }
}

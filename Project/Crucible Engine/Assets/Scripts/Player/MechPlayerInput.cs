/*************************************************************************
* \file:         MechPlayerInput.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          9 December 2026
* \version       1.0
* \brief         MechPlayer, part: the controls it reads, as Input Actions
*                (Unity's MechPlayerInput: devices -> actions).
*
* \details
*    Every control the mech reads is an action in Assets/Config/
*    Game.inputactions, found once here. The player's rebinds (options
*    menu) and the team's key changes (the editor's View > Input Actions)
*    reach the mech without touching any script:
*
*        Player/Move                     walk: W/A/S/D, left stick
*        Player/Jump                     the legs' ability: Space, pad A
*        Player/QuickBoost               dash: Left Shift, pad B
*        Player/FireLeft, FireRight      arm weapons: mouse left / right
*        Player/ShoulderLeft, Right      shoulder weapons: Q, E
*        Player/Reload                   R
*        Player/HeadAbility, TorsoAbility   Tab, Left Ctrl
*        Player/Interact                 open / close the part swap: F
*        Player/CyclePart                next nearby part: V
*        Player/CycleAimMode             Free Aim -> Soft -> Hard Lock: Z, right stick press
*        Player/Look, LookStick          the hard-lock look offset: mouse, right stick
*        Debug/Damage, Debug/Heal        K, H: in the editor only (the map
*                                        is off in the built game)
*
*    Unity's names: an action's IsPressed() is "held" and
*    WasPressedThisFrame() is "went down this frame" - the old
*    Input.IsDown and Input.IsPressed. While the pause menu has the Player
*    map off, every Player action reads as not pressed.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public sealed partial class MechPlayer
    {
        InputAction moveAction, jumpAction, quickBoostAction;
        InputAction fireLeftAction, fireRightAction, shoulderLeftAction, shoulderRightAction;
        InputAction reloadAction, headAbilityAction, torsoAbilityAction;
        InputAction interactAction, cyclePartAction, cycleAimModeAction;
        InputAction lookAction, lookStickAction;
        InputAction debugDamageAction, debugHealAction;

        // Once, from OnCreate: FindAction compares names, the reads afterwards do not. A name the
        // asset doesn't have logs one error and gives an action that is never pressed.
        void FindInputActions()
        {
            moveAction          = InputActions.FindAction("Player/Move");
            jumpAction          = InputActions.FindAction("Player/Jump");
            quickBoostAction    = InputActions.FindAction("Player/QuickBoost");
            fireLeftAction      = InputActions.FindAction("Player/FireLeft");
            fireRightAction     = InputActions.FindAction("Player/FireRight");
            shoulderLeftAction  = InputActions.FindAction("Player/ShoulderLeft");
            shoulderRightAction = InputActions.FindAction("Player/ShoulderRight");
            reloadAction        = InputActions.FindAction("Player/Reload");
            headAbilityAction   = InputActions.FindAction("Player/HeadAbility");
            torsoAbilityAction  = InputActions.FindAction("Player/TorsoAbility");
            interactAction      = InputActions.FindAction("Player/Interact");
            cyclePartAction     = InputActions.FindAction("Player/CyclePart");
            cycleAimModeAction  = InputActions.FindAction("Player/CycleAimMode");
            lookAction          = InputActions.FindAction("Player/Look");
            lookStickAction     = InputActions.FindAction("Player/LookStick");
            debugDamageAction   = InputActions.FindAction("Debug/Damage");
            debugHealAction     = InputActions.FindAction("Debug/Heal");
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

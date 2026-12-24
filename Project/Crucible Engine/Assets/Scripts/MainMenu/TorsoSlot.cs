/*************************************************************************
* \file:         TorsoSlot.cs
* \author:       Hugo Low Ren Hao
* \par:          Email: low.h@digipen.edu
* \date          25 November 2026
* \version       1.0
* \brief         Goes on each torso prefab of the main menu's torso carousel
*                (TorsoSelector's torso1..torso6): which torso PART that slot
*                is, for the game.
*
* \details
*    The prefab itself carries the rest of the slot: its model (the
*    MeshRenderer) and its colour (a MaterialParams tint). Confirm copies
*    those onto the golem and hands partId to the game (MechPlayer's
*    starting torso), so one prefab = one choice, and a real torso model
*    later is just another prefab.
*
**************************************************************************/
namespace Crucible.Scripts
{
    public sealed class TorsoSlot : EntityScript
    {
        public string partId = "golem_torso";   // a MechLoadout part id (MechPartKind.Torso)
        // A torso with its own sockets (the Spinner): the rig MechPlayer spawns on the legs in place of
        // its authored torso - the torso model with its "Mount ..." children. Empty: the authored torso stays.
        public Prefab gameTorso;
        // A torso that comes as a set (the Spinner: shield_head + big_ball_legs) also picks the head
        // and legs the mech starts with. Empty = the mech keeps its own (MechPlayer's startHead / startLegs).
        public string headPartId = "";          // MechPartKind.Head id, or empty
        public string legsPartId = "";          // MechPartKind.Legs id, or empty
        // The set's own models in the game. gameSet: the whole rig MechPlayer stands in place of its
        // legs and torso (legs with a "Torso Rig" child carrying the "Mount ..." entities) - it wins
        // over gameTorso. gameHead: the head part prefab mounted in place of the mech's own head.
        public Prefab gameSet;
        public Prefab gameHead;
        // In the menu the slot shows the whole set: children "Set Head" (stays on the torso) and
        // "Set Legs" (kept upright, legsDrop metres under the torso; the torso then stands that high
        // above the golem's feet). 0 = a torso alone. An empty child "Set Head Light" is where the
        // menu's head light (glow and sparks) goes while the set is worn; without it, no head light.
        public float legsDrop = 0f;

    }   // TORSOSLOT CLASS

}   // NAMESPACE CRUCIBLE.SCRIPTS

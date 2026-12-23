/* Start Header ************************************************************************/
/*!
\file       AnimationCuePlayer.cs
\author     Chewn Thing Kwan, kwan.c@digipen.edu
\date       22 December 2026
\brief      Plays the cues on the clips of every part below it: the sounds and effect prefabs dropped
            on their events in the Animator panel's Timeline (AnimationCues.cs, animation plan step 8).

            Put it on the top entity of an actor whose own scripts do not play cues: an animated
            prop, a door, the network copies (NetMechPlayer, NetEnemyView). The mech (MechPlayer)
            and the golems (Enemy) already play theirs; one there as well is harmless, since the
            same cue from the same part at once plays once.
*/
/* End Header **************************************************************************/

namespace Crucible.Scripts
{
    public sealed class AnimationCuePlayer : EntityScript
    {
        public override void OnAnimationEvent(AnimationEvent e)
        {
            AnimationCues.Play(e);
        }
    }
}

/* Start Header ************************************************************************/
/*!
\file       MechBodyMoves.cs
\author     Chewn Thing Kwan, kwan.c@digipen.edu
\date       22 December 2026
\brief      The body's moves for a mech that MechPlayer does not run (the network copy,
            NetMechPlayer): which hit of a combo an arm attack plays, and the door's calls on the
            torso, the head and the weapon's own model for it, the shoulder recoil and the
            power-up. The same rules as MechPlayer's (MechBodyAnimation.cs), without its timing:
            there the hits land on the clips' Hit events; here it is only what is seen.

                MechBodyMoves.Combo combo = new MechBodyMoves.Combo();          // one per mech, where attacks are decided
                int hit = combo.Next(kind, side, weapon.ShotInterval, now);     // 1, 2, 3 ... (0: the weapon moves no body)
                MechBodyMoves.Attack(torso, head, weaponModel, socket, kind, hit);
                MechBodyMoves.PowerUp(torso, head);

            Combos, as MechBodyAnimation's: an arm attack soon after that arm's last one with the
            same kind of weapon (within that attack's interval + ResetSeconds) plays the next hit,
            otherwise hit 1. Sword 1, 2, 3, 1 ...; mace 1, 2, 3, 2, 3 ... (3 = slam 1, chained from
            slam 2); the throwing axe always 1. One Combo serves both arms: an attack with the other
            arm, or another kind of weapon, starts again at 1.

            Attack: a shoulder weapon kicks the torso (its Recoil layer plays it over a swing); an
            arm's sword, mace or axe plays the move on the torso and the head (BodyAttack), the
            Set 1 mace its own matching slam, and every arm weapon is told its side (the axe's
            throw is left- or right-handed). A weapon model whose controller lacks the parameters
            (the network test's older weapon models: Fire and Idle only) is left to its own Fire.

            On a network object: the torso's parameters are the host's (NetAnimator), so the host's
            calls are what every client's torso plays, a snapshot later, and a client's own calls
            on it are refused, harmlessly. A part's model (the head, the weapons) is not synced:
            every machine calls these for it, with the hit the host decided.

            Not here: the Spinner's torso (its mace combo, its sword hit 3's blaster swing, Spin),
            which the network copy does not have.
*/
/* End Header **************************************************************************/
using System;

namespace Crucible.Scripts
{
    public static class MechBodyMoves
    {
        /// <summary>Which hit of a combo each arm attack plays, decided where the attacks are (MechBodyAnimation's rule).</summary>
        public sealed class Combo
        {
            /// <summary>After an attack's interval, how long the next attack of that arm still continues the combo
            /// (seconds; MechBodyAnimation.comboResetSeconds).</summary>
            public float ResetSeconds = 0.9f;

            int lastSide = -1, lastKind = -1, lastHit;
            float lastAt, lastInterval;

            /// <summary>
            /// An accepted attack of this weapon kind (MechAnimation.WeaponKind) on this arm (0 left, 1 right),
            /// whose interval (its ShotInterval) is `interval`: which hit it plays, 1 to 3. 0 for a weapon that
            /// moves no body (it does not break a combo either).
            /// </summary>
            public int Next(int kind, int side, float interval, float now)
            {
                if (kind == MechAnimation.NoBodyMove) return 0;
                bool continues = kind != MechAnimation.ThrowingAxe && side == lastSide && kind == lastKind
                                 && now - lastAt <= lastInterval + Math.Max(0f, ResetSeconds);
                int hit = !continues ? 1
                        : kind == MechAnimation.Mace ? (lastHit == 2 ? 3 : 2)   // slam 1, 2, 1-chained, 2, ...
                        : lastHit % 3 + 1;                                       // sword 1, 2, 3, 1, ...
                lastSide = side; lastKind = kind; lastHit = hit; lastAt = now; lastInterval = interval;
                return hit;
            }

            /// <summary>The next attack starts a combo afresh (a respawn, a swapped weapon).</summary>
            public void Reset()
            {
                lastSide = -1; lastKind = -1; lastHit = 0;
            }
        }

        /// <summary>
        /// An accepted attack from a socket: a shoulder weapon's recoil on the torso, or an arm's move on the torso, the
        /// head and the weapon's own model. kind: MechAnimation.WeaponKind of the part; hit: Combo.Next's.
        /// </summary>
        public static void Attack(Animator torso, Animator head, Animator weaponModel, MechSocket socket, int kind, int hit)
        {
            if (socket == MechSocket.ShoulderL || socket == MechSocket.ShoulderR)
            {
                MechAnimation.ShoulderRecoil(torso, socket == MechSocket.ShoulderR ? 1 : 0);
                return;
            }
            if (socket != MechSocket.ArmL && socket != MechSocket.ArmR) return;
            int side = socket == MechSocket.ArmR ? 1 : 0;
            if (weaponModel != null && weaponModel.HasParameter("Side")) MechAnimation.WeaponSide(weaponModel, side);
            if (kind == MechAnimation.NoBodyMove || hit < 1) return;
            MechAnimation.BodyAttack(torso, kind, side, hit);
            MechAnimation.BodyAttack(head, kind, side, hit);
            // The Set 1 mace plays the body's slam (MaceSlam takes back the Fire its part just asked for); an older
            // mace model has only that Fire, which must stay.
            if (kind == MechAnimation.Mace && weaponModel != null && weaponModel.HasParameter("Combo"))
                MechAnimation.MaceSlam(weaponModel, hit, side);
        }

        /// <summary>The power-up clip (Damage Amp) on the torso and the head.</summary>
        public static void PowerUp(Animator torso, Animator head)
        {
            MechAnimation.PowerUp(torso);
            MechAnimation.PowerUp(head);
        }
    }
}

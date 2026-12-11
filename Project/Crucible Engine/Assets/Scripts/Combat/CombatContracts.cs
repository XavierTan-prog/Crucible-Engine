/*************************************************************************
* \file:         CombatContracts.cs
* \brief         What one side of a fight may ask of the other, without
*                knowing its class (Unity's IKnockbackReceiver and friends).
*                Enemy code never names MechPlayer and player code never
*                names Enemy: each talks to these instead.
**************************************************************************/
namespace Crucible.Scripts
{
    /// <summary>Can be shoved (the mech, by a spinner's charge).</summary>
    public interface IKnockbackReceiver
    {
        bool ApplyKnockback(Vector3 direction, float speed, float duration);
    }

    /// <summary>Wants to know who hurt it in melee (the mech's hit stop pauses the attacker too).</summary>
    public interface IHurtFeedback
    {
        void ConfirmHurtBy(Entity attacker);
    }

    /// <summary>A melee hit that also pushes (and, if it kills, launches) the target (an enemy).</summary>
    public interface IMeleeHitReceiver
    {
        bool ApplyMeleeHit(float amount, Vector3 push, Vector3 killLaunch, float pushSeconds);
    }

    /// <summary>On the enemies' side: enemy shots pass through it.</summary>
    public interface IEnemyTeam {}
}

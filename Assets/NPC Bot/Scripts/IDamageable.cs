using UnityEngine;

namespace NPCBot
{
    /// <summary>
    /// Implement this on any object that can receive damage from a bot.
    /// Keeping the contract in its own file means bots never need to know
    /// the concrete type of their target (player, destructible prop, other NPC).
    /// </summary>
    public interface IDamageable
    {
        bool IsAlive { get; }

        /// <param name="amount">Damage to apply.</param>
        /// <param name="hitPoint">World position of the impact (for VFX).</param>
        /// <param name="attackerPosition">World position of the attacker (for knockback).</param>
        void TakeDamage(float amount, Vector3 hitPoint, Vector3 attackerPosition);
    }
}

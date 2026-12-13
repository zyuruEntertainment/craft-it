using System.Collections.Generic;
using UnityEngine;

namespace NPCBot
{
    /// <summary>
    /// Lightweight registry of active bots. Avoids FindGameObjectsWithTag on
    /// every scan while still letting bots filter each other by tag.
    /// </summary>
    public static class NpcRegistry
    {
        private static readonly List<BotAI> Bots = new List<BotAI>();

        public static IReadOnlyList<BotAI> All => Bots;

        public static void Register(BotAI bot)
        {
            if (bot != null && !Bots.Contains(bot))
                Bots.Add(bot);
        }

        public static void Unregister(BotAI bot)
        {
            if (bot != null)
                Bots.Remove(bot);
        }

        public static BotAI FindNearest(BotAI self, float range, string tag)
        {
            if (self == null)
                return null;

            return FindNearestToPosition(self.transform.position, range, tag, self);
        }

        /// <summary>Finds the closest living bot to a world position (e.g. an attacker position).</summary>
        public static BotAI FindNearestToPosition(Vector3 position, float range, string tag, BotAI exclude)
        {
            BotAI best = null;
            float bestSqr = range * range;

            for (int i = 0; i < Bots.Count; i++)
            {
                BotAI other = Bots[i];
                if (other == null || other == exclude || !other.isActiveAndEnabled || !other.IsAlive)
                    continue;

                if (!string.IsNullOrEmpty(tag) && !other.CompareTag(tag))
                    continue;

                float sqr = (other.transform.position - position).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    best = other;
                }
            }

            return best;
        }
    }
}

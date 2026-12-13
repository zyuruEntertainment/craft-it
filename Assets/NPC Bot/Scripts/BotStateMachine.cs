namespace NPCBot
{
    /// <summary>All states an NPC bot can be in.</summary>
    public enum BotState
    {
        Idle,
        Wander,
        ChaseNpc,
        AttackNpc,
        Retaliate,
        FleeNpc,
        Return
    }

    /// <summary>
    /// Lightweight, allocation-free state holder. Deliberately a plain class:
    /// the state *logic* lives in BotAI, this only tracks where we are, where
    /// we came from and how long we have been here.
    /// </summary>
    public sealed class BotStateMachine
    {
        public BotState Current { get; private set; }
        public BotState Previous { get; private set; }
        public float TimeInState { get; private set; }
        public bool ChangedThisFrame { get; private set; }

        public void Initialize(BotState state)
        {
            Current = state;
            Previous = state;
            TimeInState = 0f;
            ChangedThisFrame = true;
        }

        /// <summary>Returns true only when an actual transition happened.</summary>
        public bool ChangeState(BotState next)
        {
            if (next == Current)
                return false;

            Previous = Current;
            Current = next;
            TimeInState = 0f;
            ChangedThisFrame = true;
            return true;
        }

        public void Tick(float deltaTime)
        {
            TimeInState += deltaTime;
            ChangedThisFrame = false;
        }
    }
}

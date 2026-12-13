using UnityEngine;
using UnityEngine.AI;

namespace NPCBot
{
    /// <summary>
    /// Random wander helper. There are no patrol points: destinations are
    /// sampled on the NavMesh around the bot's home area.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BotPatrol : MonoBehaviour
    {
        [Header("Wander Area")]
        [SerializeField, Min(1f)] private float _wanderRadius = 12f;
        [SerializeField, Min(0f)] private float _minWaitTime = 0.5f;
        [SerializeField, Min(0f)] private float _maxWaitTime = 2f;
        [SerializeField, Min(0.05f)] private float _arrivalDistance = 0.7f;

        private float _waitTimer;

        public float ArrivalDistance => _arrivalDistance;
        public float WanderRadius => _wanderRadius;
        public bool IsWaiting => _waitTimer > 0f;

        /// <summary>Tries to find a walkable random point around <paramref name="center"/>.</summary>
        public bool TryGetRandomPoint(Vector3 center, out Vector3 point)
        {
            point = center;

            for (int attempt = 0; attempt < 8; attempt++)
            {
                Vector2 offset = Random.insideUnitCircle * _wanderRadius;
                Vector3 candidate = center + new Vector3(offset.x, 0f, offset.y);

                if (NavMesh.SamplePosition(candidate, out NavMeshHit hit, _wanderRadius, NavMesh.AllAreas))
                {
                    point = hit.position;
                    return true;
                }
            }

            return false;
        }

        public void BeginWait()
        {
            _waitTimer = Random.Range(Mathf.Min(_minWaitTime, _maxWaitTime), Mathf.Max(_minWaitTime, _maxWaitTime));
        }

        public bool UpdateWait(float deltaTime)
        {
            if (_waitTimer <= 0f)
                return false;

            _waitTimer = Mathf.Max(0f, _waitTimer - deltaTime);
            return _waitTimer > 0f;
        }

        public void Reset()
        {
            _waitTimer = 0f;
        }
    }
}

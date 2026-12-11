using System;
using System.Collections.Generic;
using UnityEngine;

namespace NPCBot
{
    /// <summary>
    /// Owns the patrol route: point order, arrival tolerance, dwell time and
    /// "home" helpers. BotAI only asks for the next point.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class BotPatrol : MonoBehaviour
    {
        [Header("Patrol Route")]
        [SerializeField] private Transform[] _patrolPoints = Array.Empty<Transform>();
        [SerializeField, Min(0.05f)] private float _arrivalDistance = 0.7f;
        [SerializeField, Min(0f)] private float _waitTimeAtPoint = 0.5f;

        private int _index;
        private float _waitTimer;

        public float ArrivalDistance => _arrivalDistance;
        public bool IsWaiting => _waitTimer > 0f;
        public IReadOnlyList<Transform> Points => _patrolPoints ?? Array.Empty<Transform>();
        public Vector3 CurrentPoint => GetPoint(_index);

        public bool HasPoints
        {
            get
            {
                IReadOnlyList<Transform> points = Points;
                for (int i = 0; i < points.Count; i++)
                {
                    if (points[i] != null)
                        return true;
                }

                return false;
            }
        }

        /// <summary>Nearest valid point to <paramref name="from"/>; falls back to the bot position.</summary>
        public Vector3 GetNearestPoint(Vector3 from)
        {
            IReadOnlyList<Transform> points = Points;
            float bestDistance = float.MaxValue;
            Vector3 result = transform.position;

            for (int i = 0; i < points.Count; i++)
            {
                Transform point = points[i];
                if (point == null)
                    continue;

                float distance = (point.position - from).sqrMagnitude;
                if (distance < bestDistance)
                {
                    bestDistance = distance;
                    result = point.position;
                }
            }

            return result;
        }

        /// <summary>Advances to the next valid point and starts the dwell timer.</summary>
        public Vector3 AdvancePoint()
        {
            _index++;
            _waitTimer = Mathf.Max(0f, _waitTimeAtPoint);
            return GetPoint(_index);
        }

        /// <summary>Returns true while the bot should still wait at the current point.</summary>
        public bool UpdateWait(float deltaTime)
        {
            if (_waitTimer <= 0f)
                return false;

            _waitTimer = Mathf.Max(0f, _waitTimer - deltaTime);
            return _waitTimer > 0f;
        }

        public void Reset()
        {
            _index = 0;
            _waitTimer = 0f;
        }

        private Vector3 GetPoint(int index)
        {
            IReadOnlyList<Transform> points = Points;
            int count = points.Count;
            if (count == 0)
                return transform.position;

            for (int attempt = 0; attempt < count; attempt++)
            {
                int i = ((index + attempt) % count + count) % count;
                Transform point = points[i];
                if (point != null)
                    return point.position;
            }

            return transform.position;
        }
    }
}

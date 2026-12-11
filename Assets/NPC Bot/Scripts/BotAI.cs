using UnityEngine;
using UnityEngine.AI;

namespace NPCBot
{
    /// <summary>
    /// Main NPC controller. Orchestrates detection, navigation, state changes
    /// and animation without implementing any of those responsibilities itself.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NavMeshAgent))]
    [RequireComponent(typeof(Animator))]
    [RequireComponent(typeof(BotAnimationController))]
    [RequireComponent(typeof(BotCombat))]
    [RequireComponent(typeof(BotPatrol))]
    public sealed class BotAI : MonoBehaviour
    {
        [Header("Target")]
        [SerializeField] private Transform _player;

        [Header("Detection")]
        [SerializeField, Min(0f)] private float _detectionRange = 12f;
        [Tooltip("A detected player must exceed this range (or stay hidden this long) before the bot gives up.")]
        [SerializeField, Min(0f)] private float _loseDetectionRange = 16f;
        [SerializeField, Min(0.02f)] private float _detectionInterval = 0.1f;
        [SerializeField, Min(0f)] private float _loseSightDelay = 1.5f;
        [SerializeField] private bool _requireLineOfSight = true;
        [SerializeField] private LayerMask _obstacleLayers = ~0;
        [SerializeField, Min(0f)] private float _eyeHeight = 1.6f;
        [SerializeField, Min(0f)] private float _playerAimHeight = 1.1f;

        [Header("Combat")]
        [SerializeField, Min(0f)] private float _attackRange = 1.8f;

        [Header("Movement")]
        [SerializeField, Min(0.1f)] private float _walkSpeed = 2.2f;
        [SerializeField, Min(0.1f)] private float _runSpeed = 5f;
        [SerializeField, Min(0f)] private float _rotationSpeed = 540f;
        [SerializeField, Min(0.05f)] private float _returnArrivalDistance = 1f;
        [SerializeField, Min(0.05f)] private float _pathRefreshInterval = 0.25f;
        [SerializeField, Min(0f)] private float _destinationMoveThreshold = 0.75f;

        [Header("Jumping")]
        [Tooltip("Plays the Jump clip when the agent starts traversing a NavMesh Off-Mesh Link.")]
        [SerializeField] private bool _jumpOnOffMeshLink = true;

        [Header("Component References")]
        [SerializeField] private NavMeshAgent _agent;
        [SerializeField] private BotAnimationController _animation;
        [SerializeField] private BotCombat _combat;
        [SerializeField] private BotPatrol _patrol;

        private readonly BotStateMachine _stateMachine = new BotStateMachine();

        private Vector3 _homePosition;
        private Vector3 _currentDestination;
        private Vector3 _lastKnownPlayerPosition;
        private float _nextDetectionTime;
        private float _nextPathTime;
        private float _timePlayerUnseen;
        private bool _playerDetected;
        private bool _hasDestination;
        private bool _wasOnOffMeshLink;
        private bool _valid;

        public BotState CurrentState => _stateMachine.Current;
        public bool PlayerDetected => _playerDetected;
        public float AttackRange => _attackRange;
        public Vector3 LastKnownPlayerPosition => _lastKnownPlayerPosition;

        private void Awake()
        {
            _agent = _agent != null ? _agent : GetComponent<NavMeshAgent>();
            _animation = _animation != null ? _animation : GetComponent<BotAnimationController>();
            _combat = _combat != null ? _combat : GetComponent<BotCombat>();
            _patrol = _patrol != null ? _patrol : GetComponent<BotPatrol>();

            if (_agent == null || _animation == null || _combat == null || _patrol == null)
            {
                Debug.LogError($"{nameof(BotAI)} on '{gameObject.name}' is missing required components.", this);
                enabled = false;
                return;
            }

            _valid = true;

            // The agent owns translation; rotate toward the target ourselves so
            // the bot faces the player naturally instead of snapping to its path.
            _agent.autoBraking = true;
            _agent.updateRotation = false;
            _agent.stoppingDistance = 0f;
            _agent.speed = _walkSpeed;

            _homePosition = transform.position;
            _lastKnownPlayerPosition = _homePosition;

            _combat.SetTarget(_player);
            _patrol.Reset();
            _stateMachine.Initialize(_patrol.HasPoints ? BotState.Patrol : BotState.Idle);
        }

        private void OnEnable()
        {
            if (_valid && _agent.isOnNavMesh)
                _agent.isStopped = false;
        }

        private void OnDisable()
        {
            if (_agent != null && _agent.isOnNavMesh)
                _agent.isStopped = true;
        }

        private void Update()
        {
            if (!_valid)
                return;

            float deltaTime = Time.deltaTime;
            _stateMachine.Tick(deltaTime);
            _agent.speed = _stateMachine.Current == BotState.Chase ? _runSpeed : _walkSpeed;

            UpdateDetection();
            UpdateJump();

            // A swing locks movement until its animation event fires, even if
            // the player escaped or the state changed while it was playing.
            if (_combat.IsSwinging && _stateMachine.Current != BotState.Attack)
            {
                StopAgent();
                if (_playerDetected && _player != null)
                    FaceDirection(_player.position - transform.position);

                UpdateAnimatorSpeed();
                return;
            }

            switch (_stateMachine.Current)
            {
                case BotState.Idle:
                    TickIdle();
                    break;
                case BotState.Patrol:
                    TickPatrol(deltaTime);
                    break;
                case BotState.Chase:
                    TickChase();
                    break;
                case BotState.Attack:
                    TickAttack();
                    break;
                case BotState.Return:
                    TickReturn();
                    break;
            }

            UpdateAnimatorSpeed();
        }

        // ---------------------------------------------------------------------
        // Detection (throttled, with hysteresis so the bot does not flicker)
        // ---------------------------------------------------------------------

        private void UpdateDetection()
        {
            if (_player == null)
            {
                _playerDetected = false;
                return;
            }

            if (Time.time < _nextDetectionTime)
                return;

            _nextDetectionTime = Time.time + _detectionInterval;

            float range = _playerDetected ? _loseDetectionRange : _detectionRange;
            Vector3 toPlayer = _player.position - transform.position;
            bool inRange = toPlayer.sqrMagnitude <= range * range;
            bool detected = inRange && (!_requireLineOfSight || HasLineOfSight());

            if (detected)
            {
                _playerDetected = true;
                _timePlayerUnseen = 0f;
                _lastKnownPlayerPosition = _player.position;
                _combat.SetTarget(_player); // early-outs when unchanged
            }
            else if (_playerDetected)
            {
                _timePlayerUnseen += _detectionInterval;
                if (_timePlayerUnseen >= _loseSightDelay)
                    _playerDetected = false;
            }
        }

        private bool HasLineOfSight()
        {
            Vector3 origin = transform.position + Vector3.up * _eyeHeight;
            Vector3 target = _player.position + Vector3.up * _playerAimHeight;
            Vector3 direction = target - origin;

            if (direction.sqrMagnitude < 0.0001f)
                return true;

            if (!Physics.Linecast(origin, target, out RaycastHit hit, _obstacleLayers, QueryTriggerInteraction.Ignore))
                return true;

            Transform hitTransform = hit.transform;

            // Our own collider and the player's collider are not obstacles.
            if (hitTransform == transform || hitTransform.IsChildOf(transform))
                return true;

            if (hitTransform == _player || hitTransform.IsChildOf(_player))
                return true;

            return false;
        }

        // ---------------------------------------------------------------------
        // States
        // ---------------------------------------------------------------------

        private void TickIdle()
        {
            StopAgent();

            if (_playerDetected)
            {
                _stateMachine.ChangeState(BotState.Chase);
                return;
            }

            if (_patrol.HasPoints)
                EnterPatrol();
        }

        private void TickPatrol(float deltaTime)
        {
            if (_playerDetected)
            {
                _stateMachine.ChangeState(BotState.Chase);
                return;
            }

            if (!_patrol.HasPoints)
            {
                StopAgent();
                _stateMachine.ChangeState(BotState.Idle);
                return;
            }

            if (_patrol.IsWaiting)
            {
                StopAgent();
                _patrol.UpdateWait(deltaTime);
                FaceDirection(_patrol.CurrentPoint - transform.position);
                return;
            }

            Vector3 point = _patrol.CurrentPoint;
            RequestDestination(point);

            if (HorizontalSqrDistance(transform.position, point) <= _patrol.ArrivalDistance * _patrol.ArrivalDistance)
            {
                StopAgent();
                Vector3 nextPoint = _patrol.AdvancePoint();
                RequestDestination(nextPoint, true);
                FaceDirection(nextPoint - transform.position);
            }
            else
            {
                FaceDirection(_agent.desiredVelocity);
            }
        }

        private void TickChase()
        {
            if (!_playerDetected || _player == null)
            {
                _stateMachine.ChangeState(BotState.Return);
                return;
            }

            Vector3 toPlayer = _player.position - transform.position;
            toPlayer.y = 0f;

            if (toPlayer.sqrMagnitude <= _attackRange * _attackRange)
            {
                StopAgent();
                _stateMachine.ChangeState(BotState.Attack);
                return;
            }

            RequestDestination(_player.position);
            FaceDirection(toPlayer);
        }

        private void TickAttack()
        {
            if (!_playerDetected || _player == null)
            {
                _stateMachine.ChangeState(BotState.Return);
                return;
            }

            Vector3 toPlayer = _player.position - transform.position;
            toPlayer.y = 0f;

            // Stop moving for the whole swing, then resume via Chase.
            StopAgent();
            FaceDirection(toPlayer);

            if (toPlayer.magnitude > _attackRange + 0.4f)
            {
                _stateMachine.ChangeState(BotState.Chase);
                return;
            }

            // TryAttack enforces cooldown and "one attack at a time".
            // Never overlap a punch with a jump animation.
            if (!_combat.IsSwinging && !_animation.IsJumpAnimationActive)
                _combat.TryAttack(toPlayer.magnitude, _attackRange);
        }

        private void TickReturn()
        {
            if (_playerDetected)
            {
                _stateMachine.ChangeState(BotState.Chase);
                return;
            }

            Vector3 goal = _patrol.HasPoints
                ? _patrol.GetNearestPoint(_homePosition)
                : _homePosition;

            RequestDestination(goal);
            FaceDirection(goal - transform.position);

            if (HorizontalSqrDistance(transform.position, goal) <= _returnArrivalDistance * _returnArrivalDistance)
            {
                StopAgent();

                if (_patrol.HasPoints)
                    EnterPatrol();
                else
                    _stateMachine.ChangeState(BotState.Idle);
            }
        }

        private void EnterPatrol()
        {
            _patrol.Reset();
            RequestDestination(_patrol.CurrentPoint, true);
            _stateMachine.ChangeState(BotState.Patrol);
        }

        // ---------------------------------------------------------------------
        // Navigation, rotation, animation
        // ---------------------------------------------------------------------

        /// <summary>
        /// Recalculates the path only on a new goal or after the refresh
        /// interval when the goal moved significantly.
        /// </summary>
        private void RequestDestination(Vector3 destination, bool force = false)
        {
            if (!_agent.isOnNavMesh)
                return;

            if (_agent.isStopped)
                _agent.isStopped = false;

            if (!force && _hasDestination && Time.time < _nextPathTime &&
                HorizontalSqrDistance(_currentDestination, destination) <=
                _destinationMoveThreshold * _destinationMoveThreshold)
                return;

            if (!_agent.SetDestination(destination))
                return;

            _currentDestination = destination;
            _hasDestination = true;
            _nextPathTime = Time.time + _pathRefreshInterval;
        }

        private void StopAgent()
        {
            if (_agent.isOnNavMesh && !_agent.isStopped)
                _agent.isStopped = true;
        }

        private void FaceDirection(Vector3 direction)
        {
            direction.y = 0f;
            if (direction.sqrMagnitude < 0.0001f)
                return;

            Quaternion target = Quaternion.LookRotation(direction.normalized, Vector3.up);
            transform.rotation = Quaternion.RotateTowards(
                transform.rotation, target, _rotationSpeed * Time.deltaTime);
        }

        private void UpdateAnimatorSpeed()
        {
            // Map real speed to blend-tree thresholds: 0 = idle, 1 = walk, 2 = run.
            float speed = _agent.velocity.magnitude;
            float normalized;

            if (speed <= _walkSpeed)
                normalized = Mathf.Clamp01(speed / Mathf.Max(_walkSpeed, 0.01f));
            else
                normalized = Mathf.Clamp(
                    1f + (speed - _walkSpeed) / Mathf.Max(_runSpeed - _walkSpeed, 0.01f), 1f, 2f);

            _animation.SetNormalizedSpeed(normalized);
        }

        private void UpdateJump()
        {
            if (!_jumpOnOffMeshLink)
                return;

            // NavMeshAgent traverses Off-Mesh Links itself (autoTraverseOffMeshLink
            // stays enabled); we only play the in-place jump animation on entry.
            bool onLink = _agent.isOnOffMeshLink;
            if (onLink && !_wasOnOffMeshLink && !_combat.IsSwinging && !_animation.IsJumpAnimationActive)
                _animation.TriggerJump();

            _wasOnOffMeshLink = onLink;
        }

        /// <summary>Optional external jump trigger (traps, scripted events, etc.).</summary>
        public void RequestJump()
        {
            if (!_valid || _combat.IsSwinging || _animation.IsJumpAnimationActive)
                return;

            _animation.TriggerJump();
        }

        private static float HorizontalSqrDistance(Vector3 a, Vector3 b)
        {
            float dx = a.x - b.x;
            float dz = a.z - b.z;
            return dx * dx + dz * dz;
        }

#if UNITY_EDITOR
        private void OnDrawGizmosSelected()
        {
            Gizmos.color = new Color(0.2f, 0.8f, 1f, 0.7f);
            Gizmos.DrawWireSphere(transform.position, _detectionRange);

            Gizmos.color = new Color(1f, 0.3f, 0.2f, 0.8f);
            Gizmos.DrawWireSphere(transform.position, _attackRange);

            Gizmos.color = Color.green;
            Gizmos.DrawWireSphere(Application.isPlaying ? _homePosition : transform.position, 0.35f);

            if (_patrol == null || !_patrol.HasPoints)
                return;

            Vector3 previous = transform.position;
            System.Collections.Generic.IReadOnlyList<Transform> points = _patrol.Points;

            for (int i = 0; i < points.Count; i++)
            {
                Transform point = points[i];
                if (point == null)
                    continue;

                Gizmos.DrawWireSphere(point.position, 0.25f);
                Gizmos.DrawLine(previous, point.position);
                previous = point.position;
            }
        }
#endif
    }
}

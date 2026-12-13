using UnityEngine;
using UnityEngine.AI;

namespace NPCBot
{
    /// <summary>
    /// Main NPC controller. Bots wander randomly, occasionally chase and attack
    /// other bots, and only react to the player when they are hit first.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(NavMeshAgent))]
    [RequireComponent(typeof(Animator))]
    [RequireComponent(typeof(BotAnimationController))]
    [RequireComponent(typeof(BotCombat))]
    [RequireComponent(typeof(BotPatrol))]
    [RequireComponent(typeof(Damageable))]
    public sealed class BotAI : MonoBehaviour
    {
        [Header("NPC Detection")]
        [SerializeField] private string _npcTag = "npc";
        [SerializeField, Min(0f)] private float _npcDetectionRange = 12f;
        [SerializeField, Range(0f, 1f)] private float _chanceToChaseNpc = 0.35f;
        [SerializeField, Min(0.5f)] private float _scanIntervalMin = 3f;
        [SerializeField, Min(0.5f)] private float _scanIntervalMax = 6f;
        [SerializeField, Min(0.5f)] private float _chaseDurationMin = 4f;
        [SerializeField, Min(0.5f)] private float _chaseDurationMax = 8f;

        [Header("Reaction To Being Hit")]
        [Tooltip("0 = always fight back, 1 = always flee (50/50 = 0.5).")]
        [SerializeField, Range(0f, 1f)] private float _fleeChance = 0.5f;
        [SerializeField, Min(0.5f)] private float _fleeDurationMin = 4f;
        [SerializeField, Min(0.5f)] private float _fleeDurationMax = 8f;

        [Header("Player (tag-based retaliation only)")]
        [Tooltip("Player is detected by tag, not by a serialized reference.")]
        [SerializeField] private string _playerTag = "Player";
        [SerializeField, Min(0f)] private float _retaliationRangeBonus = 1f;
        [SerializeField, Min(0f)] private float _retaliationWindow = 2f;

        [Header("Combat")]
        [SerializeField, Min(0f)] private float _attackRange = 1.8f;

        [Header("Movement")]
        [SerializeField, Min(0.1f)] private float _walkSpeed = 2.2f;
        [SerializeField, Min(0.1f)] private float _runSpeed = 5f;
        [SerializeField, Min(0f)] private float _rotationSpeed = 540f;
        [SerializeField, Min(0.05f)] private float _returnArrivalDistance = 1f;
        [SerializeField, Min(0.05f)] private float _pathRefreshInterval = 0.25f;
        [SerializeField, Min(0f)] private float _destinationMoveThreshold = 0.75f;
        [SerializeField, Min(1f)] private float _homeLeashMultiplier = 1.5f;

        [Header("Death")]
        [Tooltip("Seconds after the Death clip ends before the corpse is removed.")]
        [SerializeField, Min(0f)] private float _deathDestroyDelay = 3f;

        [Header("Jumping")]
        [SerializeField] private bool _jumpOnOffMeshLink = true;
        [SerializeField, Min(1f)] private float _jumpIntervalMin = 5f;
        [SerializeField, Min(1f)] private float _jumpIntervalMax = 12f;

        [Header("Component References")]
        [SerializeField] private NavMeshAgent _agent;
        [SerializeField] private BotAnimationController _animation;
        [SerializeField] private BotCombat _combat;
        [SerializeField] private BotPatrol _patrol;
        [SerializeField] private Damageable _damageable;

        private readonly BotStateMachine _stateMachine = new BotStateMachine();

        private Vector3 _homePosition;
        private Vector3 _currentDestination;
        private Vector3 _lastKnownAttackerPosition;
        private BotAI _npcTarget;
        private Transform _retaliationTarget;
        private Transform _fleeFrom;
        private float _fleeUntil;
        private float _nextScanTime;
        private float _nextJumpTime;
        private float _nextPathTime;
        private float _chaseUntil;
        private float _handledDamageAt = float.NegativeInfinity;
        private bool _hasDestination;
        private bool _wasOnOffMeshLink;
        private bool _deathTriggered;
        private bool _deathPending;
        private float _deathDestroyAt;
        private float _deathStateCheckAt;
        private bool _deathStateChecked;
        private bool _valid;

        public BotState CurrentState => _stateMachine.Current;
        public bool IsAlive => _valid && enabled && (_damageable == null || _damageable.IsAlive);
        public float AttackRange => _attackRange;
        public BotAI NpcTarget => _npcTarget;
        public Transform RetaliationTarget => _retaliationTarget;
        public string PlayerTag => _playerTag;

        private Transform CurrentTargetTransform
        {
            get
            {
                if (_npcTarget != null)
                    return _npcTarget.transform;

                return _retaliationTarget;
            }
        }

        private void Awake()
        {
            _agent = _agent != null ? _agent : GetComponent<NavMeshAgent>();
            _animation = _animation != null ? _animation : GetComponent<BotAnimationController>();
            _combat = _combat != null ? _combat : GetComponent<BotCombat>();
            _patrol = _patrol != null ? _patrol : GetComponent<BotPatrol>();
            _damageable = _damageable != null ? _damageable : GetComponent<Damageable>();

            if (_agent == null || _animation == null || _combat == null || _patrol == null || _damageable == null)
            {
                Debug.LogError($"{nameof(BotAI)} on '{gameObject.name}' is missing required components.", this);
                enabled = false;
                return;
            }

            _valid = true;

            _agent.autoBraking = true;
            _agent.updateRotation = false;
            _agent.stoppingDistance = 0f;
            _agent.speed = _walkSpeed;

            _homePosition = transform.position;
            _lastKnownAttackerPosition = _homePosition;

            _combat.SetTarget(null);
            _patrol.Reset();

            _nextScanTime = Time.time + Random.Range(Mathf.Min(_scanIntervalMin, _scanIntervalMax),
                                                      Mathf.Max(_scanIntervalMin, _scanIntervalMax));
            _nextJumpTime = Time.time + Random.Range(Mathf.Min(_jumpIntervalMin, _jumpIntervalMax),
                                                     Mathf.Max(_jumpIntervalMin, _jumpIntervalMax));

            _stateMachine.Initialize(BotState.Wander);
        }

        private void OnEnable()
        {
            NpcRegistry.Register(this);

            if (_damageable != null)
                _damageable.DamagedWithSource += OnDamagedWithSource;

            if (_valid && _agent.isOnNavMesh)
                _agent.isStopped = false;
        }

        private void OnDisable()
        {
            if (_damageable != null)
                _damageable.DamagedWithSource -= OnDamagedWithSource;

            NpcRegistry.Unregister(this);

            if (_agent != null && _agent.isOnNavMesh)
                _agent.isStopped = true;
        }

        private void Update()
        {
            if (!_valid)
                return;

            // A dead bot stays dead: no movement, no attacks, no scanning.
            if (!IsAlive)
            {
                if (_deathPending || !_deathTriggered)
                    BeginDeath();

                if (!_deathStateChecked && Time.time >= _deathStateCheckAt)
                {
                    _deathStateChecked = true;

                    if (!_animation.IsInDeathState)
                    {
                        Debug.LogWarning(
                            $"{gameObject.name}: Animator did not enter Death state, retrying.", this);
                        _animation.PlayDeathImmediate();
                    }

                    Debug.Log(
                        $"{gameObject.name}: death check | inDeath={_animation.IsInDeathState} " +
                        $"animSpeed={_animation.AnimatorSpeed}", this);
                }

                if (_deathDestroyAt > 0f && Time.time >= _deathDestroyAt)
                    Destroy(gameObject);

                UpdateAnimatorSpeed();
                return;
            }

            float deltaTime = Time.deltaTime;
            _stateMachine.Tick(deltaTime);

            _agent.speed = _stateMachine.Current == BotState.ChaseNpc ||
                           _stateMachine.Current == BotState.Retaliate ||
                           _stateMachine.Current == BotState.FleeNpc
                ? _runSpeed
                : _walkSpeed;

            UpdateJump();
            HandleDamageReaction();

            if (_stateMachine.Current == BotState.Idle ||
                _stateMachine.Current == BotState.Wander ||
                _stateMachine.Current == BotState.Return)
            {
                UpdateNpcScan();
            }

            // A swing locks movement until its animation event fires.
            if (_combat.IsSwinging &&
                _stateMachine.Current != BotState.AttackNpc &&
                _stateMachine.Current != BotState.Retaliate)
            {
                StopAgent();

                Transform target = CurrentTargetTransform;
                if (target != null)
                    FaceDirection(target.position - transform.position);

                UpdateAnimatorSpeed();
                return;
            }

            switch (_stateMachine.Current)
            {
                case BotState.Idle:
                    TickIdle();
                    break;
                case BotState.Wander:
                    TickWander(deltaTime);
                    break;
                case BotState.ChaseNpc:
                    TickChaseNpc();
                    break;
                case BotState.AttackNpc:
                    TickAttackNpc();
                    break;
                case BotState.Retaliate:
                    TickRetaliate();
                    break;
                case BotState.FleeNpc:
                    TickFleeNpc();
                    break;
                case BotState.Return:
                    TickReturn();
                    break;
            }

            UpdateAnimatorSpeed();
        }

        // ---------------------------------------------------------------------
        // NPC detection & player retaliation
        // ---------------------------------------------------------------------

        private void UpdateNpcScan()
        {
            if (Time.time < _nextScanTime)
                return;

            _nextScanTime = Time.time + Random.Range(Mathf.Min(_scanIntervalMin, _scanIntervalMax),
                                                     Mathf.Max(_scanIntervalMin, _scanIntervalMax));

            if (_npcTarget != null && _npcTarget.IsAlive)
                return;

            if (Random.value > _chanceToChaseNpc)
                return;

            BotAI found = NpcRegistry.FindNearest(this, _npcDetectionRange, _npcTag);
            if (found == null)
                return;

            _npcTarget = found;
            _combat.SetTarget(found.transform);
            _chaseUntil = Time.time + Random.Range(Mathf.Min(_chaseDurationMin, _chaseDurationMax),
                                                   Mathf.Max(_chaseDurationMin, _chaseDurationMax));
            _stateMachine.ChangeState(BotState.ChaseNpc);
        }

        private void HandleDamageReaction()
        {
            if (_damageable == null)
                return;

            float sinceDamage = Time.time - _damageable.LastDamagedAt;

            if (sinceDamage < 0f || sinceDamage > _retaliationWindow)
            {
                if (_stateMachine.Current == BotState.Retaliate ||
                    _stateMachine.Current == BotState.FleeNpc)
                {
                    _retaliationTarget = null;
                    _fleeFrom = null;
                    _npcTarget = null;
                    ClearCombatTarget();
                    _stateMachine.ChangeState(BotState.Wander);
                }

                return;
            }

            if (_handledDamageAt == _damageable.LastDamagedAt)
                return;

            _handledDamageAt = _damageable.LastDamagedAt;
            _lastKnownAttackerPosition = _damageable.LastAttackerPosition;

            // 1) Was the attacker another NPC? Find it near the reported position.
            BotAI attacker = NpcRegistry.FindNearestToPosition(
                _lastKnownAttackerPosition, _npcDetectionRange, _npcTag, this);

            if (attacker != null)
            {
                _npcTarget = null; // clear any stale target before reacting
                _retaliationTarget = null;

                if (Random.value < _fleeChance)
                {
                    ClearCombatTarget();
                    _fleeFrom = attacker.transform;
                    _fleeUntil = Time.time + Random.Range(Mathf.Min(_fleeDurationMin, _fleeDurationMax),
                                                           Mathf.Max(_fleeDurationMin, _fleeDurationMax));
                    _stateMachine.ChangeState(BotState.FleeNpc);
                }
                else
                {
                    _npcTarget = attacker;
                    _combat.SetTarget(attacker.transform);
                    _chaseUntil = Time.time + Random.Range(Mathf.Min(_chaseDurationMin, _chaseDurationMax),
                                                           Mathf.Max(_chaseDurationMin, _chaseDurationMax));
                    _stateMachine.ChangeState(BotState.ChaseNpc);
                }

                return;
            }

            // 2) Otherwise try the player by TAG, never by a serialized reference.
            GameObject[] players = GameObject.FindGameObjectsWithTag(_playerTag);
            GameObject nearest = null;
            float bestSqr = float.MaxValue;

            for (int i = 0; i < players.Length; i++)
            {
                float sqr = (players[i].transform.position - _lastKnownAttackerPosition).sqrMagnitude;
                if (sqr < bestSqr)
                {
                    bestSqr = sqr;
                    nearest = players[i];
                }
            }

            if (nearest == null)
                return;

            Vector3 toPlayer = nearest.transform.position - transform.position;
            toPlayer.y = 0f;
            float range = _attackRange + _retaliationRangeBonus;

            if (toPlayer.sqrMagnitude > range * range)
                return; // no pursuit: only defend if the player is close

            _npcTarget = null; // clear stale NPC target
            _retaliationTarget = nearest.transform;
            _combat.SetTarget(_retaliationTarget);
            _stateMachine.ChangeState(BotState.Retaliate);
        }

        private void ClearCombatTarget()
        {
            _combat.SetTarget(null);
        }

        private void ClearNpcTarget()
        {
            _npcTarget = null;
            ClearCombatTarget();
        }

        private void OnDamagedWithSource(float amount, Vector3 hitPoint, Vector3 attackerPosition)
        {
            // Do not touch the Animator from inside an Animation Event: the
            // state machine is still evaluating. Defer to the next Update.
            if (!IsAlive && !_deathTriggered)
                _deathPending = true;
        }

        private void BeginDeath()
        {
            _deathTriggered = true;
            _deathPending = false;
            _deathStateCheckAt = Time.time + 0.5f;
            _deathStateChecked = false;

            _combat.CancelAttack();
            _animation.NotifyJumpEnd();
            ClearNpcTarget();
            _retaliationTarget = null;
            _fleeFrom = null;

            StopAgent();
            _animation.SetNormalizedSpeed(0f);

            if (!_animation.HasController)
            {
                Debug.LogError(
                    $"{nameof(BotAI)} on '{gameObject.name}' cannot play Death: " +
                    "Animator has no AnimatorController assigned.", this);
                return;
            }

            _animation.PlayDeathImmediate();
            Debug.Log(
                $"{gameObject.name}: playing Death animation | controller={_animation.ControllerName} " +
                $"avatar={_animation.AvatarName} | inDeath={_animation.IsInDeathState}", this);
        }

        /// <summary>Animation Event "OnDeathEnd" on the last frame of the Death clip.</summary>
        public void OnDeathEnd()
        {
            if (!_deathTriggered)
                return;

            _animation.NotifyDeathEnd();
            _animation.FreezeAtCurrentPose();

            if (_agent != null)
                _agent.enabled = false;

            Collider[] colliders = GetComponentsInChildren<Collider>();
            for (int i = 0; i < colliders.Length; i++)
                colliders[i].enabled = false;

            _deathDestroyAt = Time.time + _deathDestroyDelay;
        }

        // ---------------------------------------------------------------------
        // States
        // ---------------------------------------------------------------------

        private void TickIdle()
        {
            StopAgent();

            if (_patrol.TryGetRandomPoint(_homePosition, out Vector3 point))
            {
                _currentDestination = point;
                _hasDestination = true;
                RequestDestination(point, true);
                FaceDirection(point - transform.position);
            }
        }

        private void TickWander(float deltaTime)
        {
            if (_patrol.IsWaiting)
            {
                StopAgent();
                _patrol.UpdateWait(deltaTime);
                FaceDirection(_currentDestination - transform.position);
                return;
            }

            bool needNewPoint = !_hasDestination ||
                HorizontalSqrDistance(transform.position, _currentDestination) <=
                _patrol.ArrivalDistance * _patrol.ArrivalDistance;

            if (needNewPoint)
            {
                StopAgent();
                _patrol.BeginWait();

                if (_patrol.TryGetRandomPoint(_homePosition, out Vector3 point))
                {
                    _currentDestination = point;
                    _hasDestination = true;
                    RequestDestination(point, true);
                    FaceDirection(point - transform.position);
                }
                else
                {
                    _hasDestination = false;
                }

                return;
            }

            RequestDestination(_currentDestination);
            FaceDirection(_agent.desiredVelocity);

            float leash = _patrol.WanderRadius * _homeLeashMultiplier;
            if (HorizontalSqrDistance(transform.position, _homePosition) > leash * leash)
                _stateMachine.ChangeState(BotState.Return);
        }

        private void TickChaseNpc()
        {
            if (_npcTarget == null || !_npcTarget.IsAlive || !_npcTarget.isActiveAndEnabled)
            {
                ClearNpcTarget();
                _stateMachine.ChangeState(BotState.Wander);
                return;
            }

            if (Time.time >= _chaseUntil)
            {
                ClearNpcTarget();
                _stateMachine.ChangeState(BotState.Return);
                return;
            }

            Vector3 toTarget = _npcTarget.transform.position - transform.position;
            toTarget.y = 0f;

            if (toTarget.sqrMagnitude <= _attackRange * _attackRange)
            {
                StopAgent();
                _stateMachine.ChangeState(BotState.AttackNpc);
                return;
            }

            RequestDestination(_npcTarget.transform.position);
            FaceDirection(toTarget);
        }

        private void TickAttackNpc()
        {
            if (_npcTarget == null || !_npcTarget.IsAlive || !_npcTarget.isActiveAndEnabled)
            {
                ClearNpcTarget();
                _stateMachine.ChangeState(BotState.Wander);
                return;
            }

            Vector3 toTarget = _npcTarget.transform.position - transform.position;
            toTarget.y = 0f;

            StopAgent();
            FaceDirection(toTarget);

            if (toTarget.magnitude > _attackRange + 0.4f)
            {
                _chaseUntil = Time.time + Random.Range(Mathf.Min(_chaseDurationMin, _chaseDurationMax),
                                                       Mathf.Max(_chaseDurationMin, _chaseDurationMax));
                _stateMachine.ChangeState(BotState.ChaseNpc);
                return;
            }

            if (!_combat.IsSwinging && !_animation.IsJumpAnimationActive)
                _combat.TryAttack(toTarget.magnitude, _attackRange);
        }

        private void TickRetaliate()
        {
            if (_retaliationTarget == null)
            {
                ClearCombatTarget();
                _stateMachine.ChangeState(BotState.Wander);
                return;
            }

            Vector3 toPlayer = _retaliationTarget.position - transform.position;
            toPlayer.y = 0f;
            float range = _attackRange + _retaliationRangeBonus;

            StopAgent();
            FaceDirection(toPlayer);

            if (toPlayer.sqrMagnitude > range * range)
            {
                _retaliationTarget = null;
                ClearCombatTarget();
                _stateMachine.ChangeState(BotState.Wander);
                return;
            }

            if (!_combat.IsSwinging && !_animation.IsJumpAnimationActive)
                _combat.TryAttack(toPlayer.magnitude, _attackRange);
        }

        private void TickFleeNpc()
        {
            if (_fleeFrom == null || Time.time >= _fleeUntil)
            {
                _fleeFrom = null;
                ClearCombatTarget();
                _stateMachine.ChangeState(BotState.Wander);
                return;
            }

            Vector3 away = transform.position - _fleeFrom.position;
            away.y = 0f;

            if (away.sqrMagnitude < 0.0001f)
                away = -transform.forward;

            away.Normalize();
            RequestDestination(transform.position + away * _patrol.WanderRadius);
            FaceDirection(away);
        }

        private void TickReturn()
        {
            if (HorizontalSqrDistance(transform.position, _homePosition) <=
                _returnArrivalDistance * _returnArrivalDistance)
            {
                StopAgent();
                _stateMachine.ChangeState(BotState.Wander);
                return;
            }

            RequestDestination(_homePosition);
            FaceDirection(_homePosition - transform.position);
        }

        // ---------------------------------------------------------------------
        // Navigation, rotation, animation
        // ---------------------------------------------------------------------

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
            bool busy = _combat.IsSwinging || _animation.IsJumpAnimationActive;
            bool onLink = _agent.isOnOffMeshLink;

            BotState state = _stateMachine.Current;
            bool inCombat = state == BotState.ChaseNpc || state == BotState.AttackNpc ||
                            state == BotState.Retaliate || state == BotState.FleeNpc;

            if (!busy && _jumpOnOffMeshLink && onLink && !_wasOnOffMeshLink)
                _animation.TriggerJump();

            // Random jumps are suppressed while fighting so movement stays focused.
            if (!busy && !inCombat && !onLink && Time.time >= _nextJumpTime && _agent.isOnNavMesh)
            {
                _animation.TriggerJump();
                _nextJumpTime = Time.time + Random.Range(Mathf.Min(_jumpIntervalMin, _jumpIntervalMax),
                                                         Mathf.Max(_jumpIntervalMin, _jumpIntervalMax));
            }

            _wasOnOffMeshLink = onLink;
        }

        public void RequestJump()
        {
            if (!_valid || _combat.IsSwinging || _animation.IsJumpAnimationActive)
                return;

            _animation.TriggerJump();
            _nextJumpTime = Time.time + Random.Range(Mathf.Min(_jumpIntervalMin, _jumpIntervalMax),
                                                     Mathf.Max(_jumpIntervalMin, _jumpIntervalMax));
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
            Gizmos.DrawWireSphere(transform.position, _npcDetectionRange);

            Gizmos.color = new Color(1f, 0.3f, 0.2f, 0.8f);
            Gizmos.DrawWireSphere(transform.position, _attackRange);

            if (_patrol != null)
            {
                Gizmos.color = new Color(0.4f, 1f, 0.4f, 0.5f);
                Vector3 home = Application.isPlaying ? _homePosition : transform.position;
                Gizmos.DrawWireSphere(home, _patrol.WanderRadius);
            }

            if (_npcTarget != null)
            {
                Gizmos.color = Color.yellow;
                Gizmos.DrawLine(transform.position + Vector3.up, _npcTarget.transform.position + Vector3.up);
            }
        }
#endif
    }
}

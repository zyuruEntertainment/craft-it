using UnityEngine;

namespace NPCBot
{
    /// <summary>
    /// Single point of contact with the Animator. Owns parameter hashes,
    /// trigger lifecycle and the "is this clip still playing" flags used by
    /// the AI to know when it may move again.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(Animator))]
    public sealed class BotAnimationController : MonoBehaviour
    {
        public const string SpeedParameter = "Speed";
        public const string AttackTrigger = "IsAttacking";
        public const string JumpTrigger = "IsJumping";

        [Header("References")]
        [SerializeField] private Animator _animator;

        [Header("Failsafes")]
        [Tooltip("Used if the Attack clip has no OnAttackEnd animation event.")]
        [SerializeField, Min(0.1f)] private float _attackFallbackDuration = 1.3f;
        [Tooltip("Used if the Jump clip has no OnJumpEnd animation event.")]
        [SerializeField, Min(0.1f)] private float _jumpFallbackDuration = 1.5f;

        private static readonly int SpeedId = Animator.StringToHash(SpeedParameter);
        private static readonly int AttackId = Animator.StringToHash(AttackTrigger);
        private static readonly int JumpId = Animator.StringToHash(JumpTrigger);

        private bool _attackActive;
        private bool _jumpActive;
        private float _attackExpiresAt;
        private float _jumpExpiresAt;
        private float _speed = -1f;

        public bool IsAttackAnimationActive => _attackActive;
        public bool IsJumpAnimationActive => _jumpActive;
        public float NormalizedSpeed => _speed;

        private void Awake()
        {
            if (_animator == null)
                _animator = GetComponent<Animator>();

            if (_animator == null)
            {
                Debug.LogError($"{nameof(BotAnimationController)} requires an Animator on '{gameObject.name}'.", this);
                enabled = false;
                return;
            }

            // NavMeshAgent is the only source of root movement for this bot.
            _animator.applyRootMotion = false;
        }

        private void Update()
        {
            // Animation events are the normal path; these timers keep the bot
            // from getting stuck if a custom controller forgets an event.
            if (_attackActive && Time.time >= _attackExpiresAt)
                EndAttack();

            if (_jumpActive && Time.time >= _jumpExpiresAt)
                EndJump();
        }

        /// <summary>
        /// 0 = Idle, 1 = Walk, 2 = Run (must match the blend-tree thresholds).
        /// </summary>
        public void SetNormalizedSpeed(float speed)
        {
            float value = Mathf.Clamp(speed, 0f, 2f);
            if (Mathf.Abs(value - _speed) < 0.001f)
                return;

            _speed = value;
            if (_animator != null)
                _animator.SetFloat(SpeedId, value);
        }

        public void TriggerAttack()
        {
            if (_attackActive)
                return;

            _attackActive = true;
            _attackExpiresAt = Time.time + _attackFallbackDuration;

            if (_animator == null)
                return;

            _animator.ResetTrigger(AttackId); // drop a stale, unconsumed trigger
            _animator.SetTrigger(AttackId);
        }

        public void TriggerJump()
        {
            if (_jumpActive)
                return;

            _jumpActive = true;
            _jumpExpiresAt = Time.time + _jumpFallbackDuration;

            if (_animator == null)
                return;

            _animator.ResetTrigger(JumpId);
            _animator.SetTrigger(JumpId);
        }

        /// <summary>Called by BotCombat.OnAttackEnd animation event.</summary>
        public void NotifyAttackEnd() => EndAttack();

        /// <summary>Called by BotCombat.OnJumpEnd animation event.</summary>
        public void NotifyJumpEnd() => EndJump();

        private void EndAttack()
        {
            if (!_attackActive)
                return;

            _attackActive = false;
            if (_animator != null)
                _animator.ResetTrigger(AttackId);
        }

        private void EndJump()
        {
            if (!_jumpActive)
                return;

            _jumpActive = false;
            if (_animator != null)
                _animator.ResetTrigger(JumpId);
        }

        private void OnDisable()
        {
            _attackActive = false;
            _jumpActive = false;

            if (_animator == null)
                return;

            _animator.ResetTrigger(AttackId);
            _animator.ResetTrigger(JumpId);
        }
    }
}

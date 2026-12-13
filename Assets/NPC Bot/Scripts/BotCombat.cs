using UnityEngine;

namespace NPCBot
{
    /// <summary>
    /// Attack timing, damage and cooldown. Damage is applied from the Animation
    /// Event "OnAttackHit" placed on the punch clip's impact frame, so visuals
    /// and damage can never drift apart.
    /// </summary>
    [DisallowMultipleComponent]
    [RequireComponent(typeof(BotAnimationController))]
    public sealed class BotCombat : MonoBehaviour
    {
        [Header("Damage & Cooldown")]
        [SerializeField, Min(0f)] private float _attackDamage = 12f;
        [SerializeField, Min(0f)] private float _attackCooldown = 1.2f;
        [SerializeField, Min(0f)] private float _reachTolerance = 0.4f;

        [Header("References")]
        [SerializeField] private BotAnimationController _animation;
        [Tooltip("Optional: Hand_R bone. Used as the reported hit point for VFX.")]
        [SerializeField] private Transform _hitOrigin;

        private BotAI _owner;
        private Transform _target;
        private IDamageable _targetDamageable;
        private bool _swingActive;
        private bool _hitApplied;
        private float _nextAttackAllowedAt;
        private float _swingRange;

        public float Damage => _attackDamage;
        public float Cooldown => _attackCooldown;
        public bool IsSwinging => _swingActive;
        public bool IsReady => !_swingActive && Time.time >= _nextAttackAllowedAt;

        private void Awake()
        {
            _owner = GetComponent<BotAI>();

            if (_animation == null)
                _animation = GetComponent<BotAnimationController>();

            if (_animation == null)
            {
                Debug.LogError($"{nameof(BotCombat)} requires a {nameof(BotAnimationController)} on '{gameObject.name}'.", this);
                enabled = false;
            }
        }

        public void SetTarget(Transform target)
        {
            if (_target == target)
                return;

            _target = target;
            _targetDamageable = target != null ? target.GetComponentInParent<IDamageable>() : null;
        }

        /// <summary>Aborts the current swing (used when the bot dies).</summary>
        public void CancelAttack()
        {
            EndSwing();
        }

        /// <summary>Starts one swing. Safe to call every frame; it self-guards.</summary>
        public bool TryAttack(float distance, float attackRange)
        {
            if (!IsReady || _target == null || _targetDamageable == null || !_targetDamageable.IsAlive)
                return false;

            if (distance > attackRange + _reachTolerance)
                return false;

            _swingActive = true;
            _hitApplied = false;
            _swingRange = attackRange;
            _nextAttackAllowedAt = Time.time + _attackCooldown;

            if (_animation != null)
                _animation.TriggerAttack();

            return true;
        }

        private void Update()
        {
            // If the clip has no OnAttackEnd event, the animation controller's
            // fallback timer ends the clip and this releases the lock.
            if (_swingActive && (_animation == null || !_animation.IsAttackAnimationActive))
                EndSwing();
        }

        // ---------------------------------------------------------------------
        // Animation Event receivers: add these to the Punch/Attack and Jump
        // clips (see Tools > NPC Bot > Generate Animator Controller).
        // They must live on the same GameObject as the Animator.
        // ---------------------------------------------------------------------

        /// <summary>Animation Event "OnAttackHit" at the impact frame.</summary>
        public void OnAttackHit()
        {
            if (!_swingActive || _hitApplied)
                return;

            if (_owner != null && !_owner.IsAlive)
                return;

            // One hit per swing, no matter how many times the event is placed.
            _hitApplied = true;

            if (_target == null || _targetDamageable == null || !_targetDamageable.IsAlive)
                return;

            // Re-check reach in case the player dashed away during the wind-up.
            if (Vector3.Distance(transform.position, _target.position) > _swingRange + _reachTolerance)
                return;

            Vector3 hitPoint = _hitOrigin != null
                ? _hitOrigin.position
                : _target.position + Vector3.up * 0.5f;

            _targetDamageable.TakeDamage(_attackDamage, hitPoint, transform.position);
        }

        /// <summary>Animation Event "OnAttackEnd" on the last frame of the punch.</summary>
        public void OnAttackEnd() => EndSwing();

        /// <summary>Animation Event "OnJumpEnd" on the last frame of the jump.</summary>
        public void OnJumpEnd()
        {
            if (_animation != null)
                _animation.NotifyJumpEnd();
        }

        private void EndSwing()
        {
            if (!_swingActive)
                return;

            _swingActive = false;
            _hitApplied = false;

            if (_animation != null)
                _animation.NotifyAttackEnd();
        }

        private void OnDisable()
        {
            _swingActive = false;
            _hitApplied = false;
        }
    }
}

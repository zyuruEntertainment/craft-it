using System;
using UnityEngine;
using UnityEngine.Events;

namespace NPCBot
{
    /// <summary>
    /// Optional, ready-to-use health component implementing <see cref="IDamageable"/>.
    /// Attach it to the player (or to any NPC that should be damageable) and wire
    /// the UnityEvents in the Inspector for HUD, death, etc.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class Damageable : MonoBehaviour, IDamageable
    {
        [Header("Health")]
        [SerializeField, Min(1f)] private float _maxHealth = 100f;
        [SerializeField] private bool _invulnerable;

        [Header("Events")]
        [SerializeField] private UnityEvent _onDamaged = new UnityEvent();
        [SerializeField] private UnityEvent _onDied = new UnityEvent();

        private float _health;

        public float Health => _health;
        public float MaxHealth => _maxHealth;
        public bool IsAlive => _health > 0f;

        /// <summary>Set externally (e.g. from i-frames in a player controller) to block damage.</summary>
        public bool IsInvulnerable
        {
            get => _invulnerable;
            set => _invulnerable = value;
        }

        public event Action<float, Vector3> Damaged;

        private void Awake()
        {
            _health = _maxHealth;
        }

        public void TakeDamage(float amount, Vector3 hitPoint, Vector3 attackerPosition)
        {
            if (!IsAlive || _invulnerable || amount <= 0f)
                return;

            _health = Mathf.Max(0f, _health - amount);

            _onDamaged?.Invoke();
            Damaged?.Invoke(amount, hitPoint);

            if (!IsAlive)
                _onDied?.Invoke();
        }

        public void Heal(float amount)
        {
            if (amount <= 0f || !IsAlive)
                return;

            _health = Mathf.Min(_maxHealth, _health + amount);
        }

        public void ResetHealth()
        {
            _health = _maxHealth;
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            _maxHealth = Mathf.Max(1f, _maxHealth);
        }
#endif
    }
}

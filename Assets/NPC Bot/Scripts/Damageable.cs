using System;
using UnityEngine;
using UnityEngine.Events;
using UnityEngine.UI;

namespace NPCBot
{
    /// <summary>
    /// Ready-to-use health component implementing <see cref="IDamageable"/>.
    /// Attach it to the player or to any NPC that should receive damage.
    /// A Slider can be assigned in the Inspector; the UI is never created automatically.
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

        [Header("UI (optional)")]
        [Tooltip("Drag your own Slider here. It is never created automatically. Set Interactable = off.")]
        [SerializeField] private Slider _healthSlider;

        private float _health;
        private float _lastDamagedAt = float.NegativeInfinity;
        private Vector3 _lastAttackerPosition;

        public float Health => _health;
        public float MaxHealth => _maxHealth;
        public bool IsAlive => _health > 0f;
        public float LastDamagedAt => _lastDamagedAt;
        public Vector3 LastAttackerPosition => _lastAttackerPosition;
        public Slider HealthSlider
        {
            get => _healthSlider;
            set
            {
                _healthSlider = value;
                UpdateSlider();
            }
        }

        /// <summary>Set externally (e.g. from i-frames in a player controller) to block damage.</summary>
        public bool IsInvulnerable
        {
            get => _invulnerable;
            set => _invulnerable = value;
        }

        public event Action<float, Vector3> Damaged;
        public event Action<float, Vector3, Vector3> DamagedWithSource;

        private void Awake()
        {
            _health = _maxHealth;
            InitializeSlider();
        }

        public void TakeDamage(float amount, Vector3 hitPoint, Vector3 attackerPosition)
        {
            if (!IsAlive || _invulnerable || amount <= 0f)
                return;

            _health = Mathf.Max(0f, _health - amount);
            _lastDamagedAt = Time.time;
            _lastAttackerPosition = attackerPosition;

            _onDamaged?.Invoke();
            Damaged?.Invoke(amount, hitPoint);
            DamagedWithSource?.Invoke(amount, hitPoint, attackerPosition);
            UpdateSlider();

            if (!IsAlive)
                _onDied?.Invoke();
        }

        public void Heal(float amount)
        {
            if (amount <= 0f || !IsAlive)
                return;

            _health = Mathf.Min(_maxHealth, _health + amount);
            UpdateSlider();
        }

        public void ResetHealth()
        {
            _health = _maxHealth;
            UpdateSlider();
        }

        private void InitializeSlider()
        {
            if (_healthSlider == null)
                return;

            _healthSlider.minValue = 0f;
            _healthSlider.maxValue = _maxHealth;
            _healthSlider.wholeNumbers = false;
            _healthSlider.SetValueWithoutNotify(_health);
        }

        private void UpdateSlider()
        {
            if (_healthSlider == null)
                return;

            if (!Mathf.Approximately(_healthSlider.maxValue, _maxHealth))
                _healthSlider.maxValue = _maxHealth;

            _healthSlider.SetValueWithoutNotify(_health);
        }

#if UNITY_EDITOR
        private void OnValidate()
        {
            _maxHealth = Mathf.Max(1f, _maxHealth);
            if (Application.isPlaying)
                UpdateSlider();
        }
#endif
    }
}

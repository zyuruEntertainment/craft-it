using CraftIt.Cameras;
using CraftIt.Placement;
using NPCBot;
using UnityEngine;
using UnityEngine.InputSystem;

namespace CraftIt.Player
{
    /// <summary>
    /// Player melee attack. Left click in first-person only; the crosshair
    /// (screen center) decides what gets hit. Top-down left click is reserved
    /// for grid placement.
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class PlayerAttack : MonoBehaviour
    {
        [Header("References")]
        [SerializeField] private Camera _camera;
        [SerializeField] private PlayerInput _playerInput;
        [SerializeField] private CameraPerspectiveToggle _cameraToggle;
        [SerializeField] private PlacementController _placementController;

        [Header("Attack")]
        [SerializeField, Min(0f)] private float _damage = 15f;
        [SerializeField, Min(0f)] private float _range = 3f;
        [SerializeField, Min(0f)] private float _cooldown = 0.5f;
        [SerializeField] private LayerMask _targetLayers = ~0;

        private InputAction _attackAction;
        private float _nextAttackAt;

        private void Awake()
        {
            if (_camera == null)
                _camera = Camera.main;

            if (_camera == null)
                _camera = FindAnyObjectByType<Camera>();

            if (_playerInput == null)
                _playerInput = GetComponent<PlayerInput>();

            if (_playerInput == null)
                _playerInput = FindAnyObjectByType<PlayerInput>();

            if (_cameraToggle == null)
                _cameraToggle = FindAnyObjectByType<CameraPerspectiveToggle>();

            if (_placementController == null)
                _placementController = FindAnyObjectByType<PlacementController>();

            if (_playerInput != null && _playerInput.actions != null)
                _attackAction = _playerInput.actions.FindAction("Attack", false);

            if (_attackAction == null || _camera == null)
            {
                Debug.LogError(
                    $"{nameof(PlayerAttack)} needs an Attack action and a Camera on '{gameObject.name}'.", this);
                enabled = false;
            }
        }

        private void Update()
        {
            if (_attackAction == null || !_attackAction.WasPressedThisFrame())
                return;

            TryAttack();
        }

        /// <summary>Executes one crosshair attack if allowed. Returns true when damage was sent.</summary>
        public bool TryAttack()
        {
            if (!CanAttack())
                return false;

            _nextAttackAt = Time.time + _cooldown;

            Vector2 center = new Vector2(Screen.width * 0.5f, Screen.height * 0.5f);
            Ray ray = _camera.ScreenPointToRay(new Vector3(center.x, center.y, 0f));

            if (!Physics.Raycast(ray, out RaycastHit hit, _range, _targetLayers, QueryTriggerInteraction.Ignore))
                return false;

            IDamageable target = hit.collider.GetComponentInParent<IDamageable>();
            if (target == null || !target.IsAlive)
                return false;

            target.TakeDamage(_damage, hit.point, transform.position);
            return true;
        }

        private bool CanAttack()
        {
            if (Time.time < _nextAttackAt)
                return false;

            if (_cameraToggle != null &&
                (_cameraToggle.CurrentPerspective != CameraPerspectiveToggle.Perspective.FirstPerson ||
                 _cameraToggle.IsTransitioning))
            {
                return false;
            }

            if (_placementController != null && _placementController.BuildMode)
                return false;

            return true;
        }
    }
}

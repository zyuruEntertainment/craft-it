using UnityEngine;
using UnityEngine.InputSystem;

namespace CraftIt.Cameras
{
    /// <summary>
    /// Toggles the player camera between first-person and an angled, sandbox-style
    /// top-down view. The transition is written in LateUpdate so it overrides the
    /// FirstPersonController's own camera writes without modifying that package.
    ///
    /// Add this component to the same GameObject as PlayerInput and bind the
    /// "ToggleCamera" action to OnToggleCamera() (PlayerInput SendMessages).
    /// </summary>
    [DisallowMultipleComponent]
    public sealed class CameraPerspectiveToggle : MonoBehaviour
    {
        public enum Perspective
        {
            FirstPerson,
            TopDown
        }

        [Header("References")]
        [SerializeField] private Transform _player;
        [SerializeField] private Camera _camera;
        [SerializeField] private PlayerInput _playerInput;

        [Header("Transition")]
        [SerializeField, Min(0.01f)] private float _transitionDuration = 0.9f;
        [SerializeField] private AnimationCurve _ease = AnimationCurve.EaseInOut(0f, 0f, 1f, 1f);

        [Header("Look Suppression")]
        [Tooltip("Ignore mouse look briefly after re-locking the cursor, so the first warped mouse delta cannot fling the view.")]
        [SerializeField, Min(0f)] private float _lookSuppressionTime = 0.15f;

        [Header("Top-Down View")]
        [SerializeField, Min(1f)] private float _topDownDistance = 16f;
        [SerializeField, Range(20f, 85f)] private float _topDownPitch = 55f;
        [SerializeField, Min(0f)] private float _topDownLookAtHeight = 1.2f;
        [SerializeField] private float _topDownFov = 45f;
        [SerializeField, Min(0.01f)] private float _followSmoothness = 8f;

        [Header("Placement Focus")]
        [Tooltip("Minimum camera distance for small objects.")]
        [SerializeField, Min(1f)] private float _minPlacementDistance = 6f;
        [Tooltip("Distance added per world unit of the object's largest horizontal size.")]
        [SerializeField, Min(0f)] private float _placementDistanceFactor = 1.5f;
        [Tooltip("Extra distance per world unit of object height.")]
        [SerializeField, Min(0f)] private float _placementHeightFactor = 0.5f;

        private Perspective _current = Perspective.FirstPerson;
        private Perspective _target;
        private bool _transitioning;
        private bool _valid;
        private float _t;

        private Vector3 _firstPersonLocalPosition;
        private Quaternion _firstPersonLocalRotation;
        private float _firstPersonFov;

        private Vector3 _fromPosition;
        private Quaternion _fromRotation;
        private float _fromFov;

        // Owned state. Never read the camera back while top-down, otherwise the
        // FirstPersonController's head-bob/FOV writes make the view jitter.
        private Vector3 _smoothedPosition;
        private Quaternion _smoothedRotation;
        private float _smoothedFov;

        private InputAction _lookAction;
        private bool _lookWasEnabled;
        private float _lookSuppressUntil;
        private Transform _followTarget;
        private bool _usePlacementFocus;
        private Vector3 _placementSize;
        private Vector3 _placementCenterOffset = Vector3.up * 1.2f;

        public Perspective CurrentPerspective => _current;
        public bool IsTransitioning => _transitioning;
        public Camera Camera => _camera;
        public Transform Player => _player;
        public Transform FollowTarget => _followTarget;

        /// <summary>Overrides what the top-down camera follows (e.g. a placement ghost).</summary>
        public void SetFollowTarget(Transform target)
        {
            _followTarget = target;
            _usePlacementFocus = false;
        }

        /// <summary>Follows a placement ghost and sizes the camera from its mesh bounds.</summary>
        public void SetPlacementFocus(Transform target, Bounds meshBounds)
        {
            _followTarget = target;
            _usePlacementFocus = target != null;

            if (target == null)
                return;

            _placementSize = meshBounds.size;
            _placementCenterOffset = meshBounds.center - target.position;
        }

        /// <summary>Clears the follow override and returns to the player.</summary>
        public void ClearFollowTarget()
        {
            _followTarget = null;
            _usePlacementFocus = false;
        }

        private void Awake()
        {
            if (_player == null)
                _player = transform;

            if (_camera == null)
                _camera = GetComponentInChildren<Camera>();

            if (_player == null || _camera == null)
            {
                Debug.LogError(
                    $"{nameof(CameraPerspectiveToggle)} needs a Player transform and a Camera on '{gameObject.name}'.",
                    this);
                enabled = false;
                return;
            }

            _valid = true;

            if (_playerInput == null)
                _playerInput = GetComponent<PlayerInput>();

            if (_playerInput != null && _playerInput.actions != null)
                _lookAction = _playerInput.actions.FindAction("Look", false);

            CacheFirstPersonPose();

            _smoothedPosition = _camera.transform.position;
            _smoothedRotation = _camera.transform.rotation;
            _smoothedFov = _camera.fieldOfView;
        }

        private void CacheFirstPersonPose()
        {
            _firstPersonLocalPosition = _player.InverseTransformPoint(_camera.transform.position);
            _firstPersonLocalRotation = Quaternion.Inverse(_player.rotation) * _camera.transform.rotation;
            _firstPersonFov = _camera.fieldOfView;
        }

        /// <summary>
        /// PlayerInput SendMessages callback for the ToggleCamera action.
        /// Repeated presses during a transition are ignored to avoid flicker.
        /// </summary>
        public void OnToggleCamera()
        {
            if (!_valid || _transitioning)
                return;

            BeginTransition(_current == Perspective.FirstPerson
                ? Perspective.TopDown
                : Perspective.FirstPerson);
        }

        private void BeginTransition(Perspective target)
        {
            _transitioning = true;
            _target = target;
            _t = 0f;

            _fromPosition = _smoothedPosition;
            _fromRotation = _smoothedRotation;
            _fromFov = _smoothedFov;

            // Mouse becomes usable immediately when leaving first person.
            if (target == Perspective.TopDown)
                SetCursor(true);
        }

        private void Update()
        {
            if (!_valid)
                return;

            if (_lookSuppressUntil > 0f && Time.time >= _lookSuppressUntil)
                RestoreLookAction();

            if (!_transitioning)
                return;

            _t += Time.deltaTime / Mathf.Max(0.01f, _transitionDuration);
        }

        private void LateUpdate()
        {
            if (!_valid)
                return;

            if (_transitioning)
            {
                ComputeTargetPose(out Vector3 targetPosition, out Quaternion targetRotation, out float targetFov);

                float eased = EvaluateEase(Mathf.Clamp01(_t));
                _smoothedPosition = Vector3.Lerp(_fromPosition, targetPosition, eased);
                _smoothedRotation = Quaternion.Slerp(_fromRotation, targetRotation, eased);
                _smoothedFov = Mathf.Lerp(_fromFov, targetFov, eased);

                ApplyOwnedState();

                if (_t >= 1f)
                    FinishTransition();

                return;
            }

            if (_current == Perspective.TopDown)
            {
                ComputeTargetPose(out Vector3 targetPosition, out Quaternion targetRotation, out float targetFov);
                float alpha = 1f - Mathf.Exp(-_followSmoothness * Time.deltaTime);

                // Smooth from our own state, not from the camera: the
                // FirstPersonController rewrites the camera every Update.
                _smoothedPosition = Vector3.Lerp(_smoothedPosition, targetPosition, alpha);
                _smoothedRotation = Quaternion.Slerp(_smoothedRotation, targetRotation, alpha);
                _smoothedFov = Mathf.Lerp(_smoothedFov, targetFov, alpha);

                ApplyOwnedState();
            }
            else
            {
                // First-person: let the controller own the camera, but track its
                // pose so the next transition starts from exactly what we see.
                _smoothedPosition = _camera.transform.position;
                _smoothedRotation = _camera.transform.rotation;
                _smoothedFov = _camera.fieldOfView;

                _firstPersonLocalPosition = _player.InverseTransformPoint(_smoothedPosition);
                _firstPersonLocalRotation = Quaternion.Inverse(_player.rotation) * _smoothedRotation;
                _firstPersonFov = _smoothedFov;
            }
        }

        private void ApplyOwnedState()
        {
            _camera.transform.SetPositionAndRotation(_smoothedPosition, _smoothedRotation);
            _camera.fieldOfView = _smoothedFov;
        }

        private void ComputeTargetPose(out Vector3 position, out Quaternion rotation, out float fov)
        {
            if (_target == Perspective.TopDown)
            {
                Transform follow = _followTarget != null ? _followTarget : _player;
                Vector3 focus = follow.position + Vector3.up * _topDownLookAtHeight;
                float distance = _topDownDistance;

                if (_usePlacementFocus && _followTarget != null)
                {
                    // Size comes from the mesh bounds. Small objects get a
                    // minimum distance; large objects have no upper limit.
                    float horizontal = Mathf.Max(_placementSize.x, _placementSize.z);
                    distance = Mathf.Max(
                        _minPlacementDistance,
                        horizontal * _placementDistanceFactor +
                        _placementSize.y * _placementHeightFactor);

                    // Center the whole object in view, not just its top surface.
                    focus = follow.position + _placementCenterOffset;
                }

                float radians = _topDownPitch * Mathf.Deg2Rad;
                Vector3 offset = new Vector3(
                    0f,
                    Mathf.Sin(radians) * distance,
                    -Mathf.Cos(radians) * distance);

                position = focus + offset;
                rotation = Quaternion.LookRotation((focus - position).normalized, Vector3.up);
                fov = _topDownFov;
            }
            else
            {
                // Drop strafe roll: FirstPersonController writes local Euler
                // angles as (pitch, 0, roll), so returning with roll 0 avoids
                // a small pop when it takes control back.
                Vector3 localEuler = _firstPersonLocalRotation.eulerAngles;
                Quaternion localRotation = Quaternion.Euler(localEuler.x, 0f, 0f);

                position = _player.TransformPoint(_firstPersonLocalPosition);
                rotation = _player.rotation * localRotation;
                fov = _firstPersonFov;
            }
        }

        private float EvaluateEase(float t)
        {
            if (_ease == null || _ease.length < 2)
                return Mathf.SmoothStep(0f, 1f, t);

            return Mathf.Clamp01(_ease.Evaluate(t));
        }

        private void FinishTransition()
        {
            _transitioning = false;
            _current = _target;

            if (_current == Perspective.FirstPerson)
            {
                // Disable Look BEFORE re-locking: the first mouse delta after a
                // cursor warp can be huge, and FirstPersonController would apply
                // it instantly as yaw/pitch. _lookInput is already zero from the
                // unlocked top-down frames, so no spike reaches the controller.
                if (_lookAction != null && _lookAction.enabled)
                {
                    _lookWasEnabled = true;
                    _lookAction.Disable();
                    _lookSuppressUntil = Time.time + _lookSuppressionTime;
                }

                SetCursor(false);
            }
        }

        private void RestoreLookAction()
        {
            if (_lookAction == null)
            {
                _lookSuppressUntil = 0f;
                return;
            }

            if (_lookWasEnabled)
                _lookAction.Enable();

            _lookWasEnabled = false;
            _lookSuppressUntil = 0f;
        }

        private static void SetCursor(bool visible)
        {
            Cursor.visible = visible;
            Cursor.lockState = visible ? CursorLockMode.None : CursorLockMode.Locked;
        }

        private void OnDisable()
        {
            if (_lookSuppressUntil > 0f)
                RestoreLookAction();

            // Do not leave the mouse unlocked if the component is removed while top-down.
            if (_valid && !_transitioning && _current == Perspective.TopDown)
                SetCursor(false);
        }
    }
}

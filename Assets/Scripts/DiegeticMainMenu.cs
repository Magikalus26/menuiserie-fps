using UnityEngine;
using UnityEngine.InputSystem;

namespace MenuiserieFPS
{
    /// <summary>
    /// Menu principal 100 % diegetique compatible Souris, Tactile Safari iOS et Manette PS5 DualSense.
    /// Au lancement, la camera fait face a Panneau_Menu_3D au-dessus de l'etabli.
    /// </summary>
    public class DiegeticMainMenu : MonoBehaviour
    {
        [Header("References de la scene")]
        public FPSInteractionController fpsController;
        public Camera mainCamera;
        public Transform menuCameraAnchor;
        public Transform fpsCameraParent;

        [Header("Planchettes interactives de Panneau_Menu_3D")]
        public Transform btnJouer;
        public Transform btnOptions;
        public Transform btnQuitter;

        [Header("Transitions")]
        [SerializeField] private float cameraTransitionDuration = 0.75f;
        [SerializeField] private float hoverPullDistance = 0.045f;

        public bool IsMenuActive { get; private set; } = true;

        private Vector3 _jouerRestPos;
        private Vector3 _optionsRestPos;
        private Vector3 _quitterRestPos;
        private Transform _hoveredButton;

        private bool _isTransitioning;
        private float _transitionTime;
        private Vector3 _transStartPos;
        private Quaternion _transStartRot;
        private bool _transitioningToGameplay;

        private int _sensitivityIndex = 1;
        private readonly float[] _sensitivityValues = { 0.08f, 0.14f, 0.22f };
        private readonly string[] _sensitivityLabels = { "OPTIONS : LENT", "OPTIONS : NORMAL", "OPTIONS : RAPIDE" };
        private TextMesh _optionsTextMesh;

        // Navigation manette DualSense sur le panneau 3D (0=Jouer, 1=Options, 2=Quitter)
        private int _gamepadSelectionIndex;
        private float _gamepadNavCooldown;

        private void Start()
        {
            if (mainCamera == null) mainCamera = Camera.main;

            CacheButtonTransform(btnJouer, out _jouerRestPos);
            CacheButtonTransform(btnOptions, out _optionsRestPos);
            CacheButtonTransform(btnQuitter, out _quitterRestPos);

            if (btnOptions != null)
                _optionsTextMesh = btnOptions.GetComponentInChildren<TextMesh>();

            EnterMenuImmediate();
        }

        private void CacheButtonTransform(Transform btn, out Vector3 restPos)
        {
            if (btn != null)
            {
                restPos = btn.localPosition;
                if (btn.GetComponent<DiegeticHighlight>() == null)
                    btn.gameObject.AddComponent<DiegeticHighlight>();
            }
            else
            {
                restPos = Vector3.zero;
            }
        }

        public void EnterMenuImmediate()
        {
            IsMenuActive = true;
            _isTransitioning = false;

            if (fpsController != null)
                fpsController.SetGameplayEnabled(false);

            if (mainCamera != null && menuCameraAnchor != null)
            {
                mainCamera.transform.SetParent(null, true);
                mainCamera.transform.SetPositionAndRotation(menuCameraAnchor.position, menuCameraAnchor.rotation);
            }

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;
        }

        public void OpenMenuFromGameplay()
        {
            if (IsMenuActive || _isTransitioning) return;

            IsMenuActive = true;
            if (fpsController != null)
                fpsController.SetGameplayEnabled(false);

            Cursor.lockState = CursorLockMode.None;
            Cursor.visible = true;

            if (mainCamera != null && menuCameraAnchor != null)
            {
                mainCamera.transform.SetParent(null, true);
                _transStartPos = mainCamera.transform.position;
                _transStartRot = mainCamera.transform.rotation;
                _transitionTime = 0f;
                _transitioningToGameplay = false;
                _isTransitioning = true;
            }
        }

        private void StartGameplay()
        {
            if (_isTransitioning) return;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip,
                btnJouer != null ? btnJouer.position : transform.position, 0.8f);

            ClearHover();
            IsMenuActive = false;

            if (mainCamera != null && fpsCameraParent != null)
            {
                _transStartPos = mainCamera.transform.position;
                _transStartRot = mainCamera.transform.rotation;
                _transitionTime = 0f;
                _transitioningToGameplay = true;
                _isTransitioning = true;
            }
            else
            {
                FinishEnterGameplay();
            }
        }

        private void FinishEnterGameplay()
        {
            _isTransitioning = false;
            if (mainCamera != null && fpsCameraParent != null)
            {
                mainCamera.transform.SetParent(fpsCameraParent, false);
                mainCamera.transform.localPosition = Vector3.zero;
                mainCamera.transform.localRotation = Quaternion.identity;
            }

            if (fpsController != null)
            {
                fpsController.mouseSensitivity = _sensitivityValues[_sensitivityIndex];
                fpsController.SetGameplayEnabled(true);
            }
        }

        private void Update()
        {
            if (_isTransitioning)
            {
                UpdateCameraTransition();
                return;
            }

            // Retour au menu via Echap (clavier) ou Options (PS5 DualSense)
            if (!IsMenuActive)
            {
                bool esc = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
                bool start = Gamepad.current != null && Gamepad.current.startButton.wasPressedThisFrame;
                if (esc || start)
                    OpenMenuFromGameplay();
                return;
            }

            UpdateMenuInteractions();
        }

        private void UpdateCameraTransition()
        {
            _transitionTime += Time.deltaTime;
            float t = Mathf.Clamp01(_transitionTime / cameraTransitionDuration);
            float smooth = t * t * (3f - 2f * t);

            Vector3 targetPos = _transitioningToGameplay && fpsCameraParent != null
                ? fpsCameraParent.position
                : menuCameraAnchor.position;
            Quaternion targetRot = _transitioningToGameplay && fpsCameraParent != null
                ? fpsCameraParent.rotation
                : menuCameraAnchor.rotation;

            mainCamera.transform.SetPositionAndRotation(
                Vector3.Lerp(_transStartPos, targetPos, smooth),
                Quaternion.Slerp(_transStartRot, targetRot, smooth));

            if (t >= 1f)
            {
                if (_transitioningToGameplay)
                    FinishEnterGameplay();
                else
                    _isTransitioning = false;
            }
        }

        private void UpdateMenuInteractions()
        {
            if (mainCamera == null) return;

            Transform hitBtn = null;
            bool activateTriggered = false;

            // 1. Tactile Safari iOS / Mobile : tap direct sur les planchettes 3D
            if (Touchscreen.current != null && Touchscreen.current.primaryTouch.press.wasPressedThisFrame)
            {
                Vector2 touchPos = Touchscreen.current.primaryTouch.position.ReadValue();
                hitBtn = RaycastMenuButton(touchPos);
                if (hitBtn != null)
                {
                    SetHoveredButton(hitBtn);
                    activateTriggered = true;
                }
            }

            // 2. Souris Desktop
            if (!activateTriggered && Mouse.current != null)
            {
                Vector2 mousePos = Mouse.current.position.ReadValue();
                hitBtn = RaycastMenuButton(mousePos);
                if (hitBtn != null || Gamepad.current == null)
                    SetHoveredButton(hitBtn);

                if (_hoveredButton != null && Mouse.current.leftButton.wasPressedThisFrame)
                    activateTriggered = true;
            }

            // 3. Manette PS5 DualSense : D-Pad / Stick gauche + Croix (buttonSouth)
            Gamepad gp = Gamepad.current;
            if (gp != null)
            {
                if (_gamepadNavCooldown > 0f) _gamepadNavCooldown -= Time.deltaTime;

                float navY = gp.leftStick.ReadValue().y;
                int delta = 0;
                if (gp.dpad.down.wasPressedThisFrame || (navY < -0.6f && _gamepadNavCooldown <= 0f)) delta = 1;
                else if (gp.dpad.up.wasPressedThisFrame || (navY > 0.6f && _gamepadNavCooldown <= 0f)) delta = -1;

                if (delta != 0)
                {
                    _gamepadSelectionIndex = (_gamepadSelectionIndex + delta + 3) % 3;
                    _gamepadNavCooldown = 0.22f;
                    SetHoveredButton(GetButtonByIndex(_gamepadSelectionIndex));
                }
                else if (_hoveredButton == null)
                {
                    SetHoveredButton(GetButtonByIndex(_gamepadSelectionIndex));
                }

                if (gp.buttonSouth.wasPressedThisFrame && _hoveredButton != null)
                    activateTriggered = true;
            }

            AnimateButtonHover(btnJouer, _jouerRestPos, _hoveredButton == btnJouer);
            AnimateButtonHover(btnOptions, _optionsRestPos, _hoveredButton == btnOptions);
            AnimateButtonHover(btnQuitter, _quitterRestPos, _hoveredButton == btnQuitter);

            if (activateTriggered && _hoveredButton != null)
            {
                if (_hoveredButton == btnJouer) StartGameplay();
                else if (_hoveredButton == btnOptions) CycleSensitivityOption();
                else if (_hoveredButton == btnQuitter) QuitGame();
            }
        }

        private Transform RaycastMenuButton(Vector2 screenPos)
        {
            Ray ray = mainCamera.ScreenPointToRay(screenPos);
            if (Physics.Raycast(ray, out RaycastHit hit, 12f))
            {
                if (IsSameOrChild(hit.transform, btnJouer)) return btnJouer;
                if (IsSameOrChild(hit.transform, btnOptions)) return btnOptions;
                if (IsSameOrChild(hit.transform, btnQuitter)) return btnQuitter;
            }
            return null;
        }

        private Transform GetButtonByIndex(int idx)
        {
            return idx == 0 ? btnJouer : (idx == 1 ? btnOptions : btnQuitter);
        }

        private void SetHoveredButton(Transform target)
        {
            if (target == _hoveredButton) return;
            ClearHover();
            _hoveredButton = target;
            if (_hoveredButton != null)
            {
                DiegeticHighlight hl = _hoveredButton.GetComponent<DiegeticHighlight>();
                if (hl != null) hl.SetHighlighted(true);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, _hoveredButton.position, 0.35f);
            }
        }

        private void CycleSensitivityOption()
        {
            _sensitivityIndex = (_sensitivityIndex + 1) % _sensitivityValues.Length;
            if (fpsController != null)
                fpsController.mouseSensitivity = _sensitivityValues[_sensitivityIndex];
            if (_optionsTextMesh != null)
                _optionsTextMesh.text = _sensitivityLabels[_sensitivityIndex];

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, btnOptions.position, 0.7f);
        }

        private void QuitGame()
        {
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, btnQuitter.position, 0.7f);
#if UNITY_EDITOR
            UnityEditor.EditorApplication.isPlaying = false;
#else
            Application.Quit();
#endif
        }

        private void AnimateButtonHover(Transform btn, Vector3 restPos, bool hovered)
        {
            if (btn == null) return;
            Vector3 target = restPos + (hovered ? new Vector3(0f, 0f, -hoverPullDistance) : Vector3.zero);
            btn.localPosition = Vector3.Lerp(btn.localPosition, target, Time.deltaTime * 14f);
        }

        private void ClearHover()
        {
            if (_hoveredButton != null)
            {
                DiegeticHighlight hl = _hoveredButton.GetComponent<DiegeticHighlight>();
                if (hl != null) hl.SetHighlighted(false);
                _hoveredButton = null;
            }
        }

        private static bool IsSameOrChild(Transform candidate, Transform target)
        {
            if (candidate == null || target == null) return false;
            return candidate == target || candidate.IsChildOf(target);
        }
    }
}

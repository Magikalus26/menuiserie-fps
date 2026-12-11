using UnityEngine;
using UnityEngine.InputSystem;

namespace MenuiserieFPS
{
    /// <summary>
    /// Menu principal & Options 100 % diegetiques sur Panneau_Menu_3D.
    /// Compatible Souris, Tactile Safari iOS (Portrait/Paysage) et Manette PS5 DualSense.
    /// - Vue Principale : JOUER (ou REPRENDRE), OPTIONS, QUITTER
    /// - Vue Options (Btn_Options) :
    ///   1. Orientation ecran : Horizontal / Vertical / Auto (OrientationManager)
    ///   2. Mode de travail du bois : Preset Guide / Taille Libre Sur-Mesure (WoodCuttingSettings)
    ///   3. Sensibilite camera : Lent / Normal / Rapide
    ///   4. Retour
    /// </summary>
    public class DiegeticMainMenu : MonoBehaviour
    {
        [Header("References de la scene")]
        public FPSInteractionController fpsController;
        public Camera mainCamera;
        public Transform menuCameraAnchor;
        public Transform fpsCameraParent;
        public OrientationManager orientationManager;
        public WoodCuttingSettings woodCuttingSettings;

        [Header("Planchettes interactives de Panneau_Menu_3D")]
        public Transform btnJouer;
        public Transform btnOptions;
        public Transform btnQuitter;
        public Transform btnRetourOptions;
        public TextMesh titleTextMesh;

        [Header("Transitions")]
        [SerializeField] private float cameraTransitionDuration = 0.75f;
        [SerializeField] private float hoverPullDistance = 0.045f;

        public bool IsMenuActive { get; private set; } = true;
        public bool IsOptionsOpen { get; private set; }

        private Vector3 _jouerRestPos;
        private Vector3 _optionsRestPos;
        private Vector3 _quitterRestPos;
        private Vector3 _retourRestPos;
        private Transform _hoveredButton;

        private bool _isTransitioning;
        private float _transitionTime;
        private Vector3 _transStartPos;
        private Quaternion _transStartRot;
        private bool _transitioningToGameplay;
        private bool _hasEnteredGameplayOnce;

        private int _sensitivityIndex = 1;
        private readonly float[] _sensitivityValues = { 0.08f, 0.14f, 0.22f };
        private readonly float[] _keyboardLookValues = { 75f, 115f, 165f };
        private readonly string[] _sensitivityShortLabels = { "LENT", "NORMAL", "RAPIDE" };

        private TextMesh _jouerTextMesh;
        private TextMesh _optionsTextMesh;
        private TextMesh _quitterTextMesh;
        private TextMesh _retourTextMesh;

        // Navigation manette DualSense sur le panneau 3D
        private int _gamepadSelectionIndex;
        private float _gamepadNavCooldown;

        private void Start()
        {
            if (mainCamera == null) mainCamera = Camera.main;
            if (orientationManager == null) orientationManager = FindAnyObjectByType<OrientationManager>();
            if (woodCuttingSettings == null) woodCuttingSettings = FindAnyObjectByType<WoodCuttingSettings>();

            CacheButtonTransform(btnJouer, out _jouerRestPos);
            CacheButtonTransform(btnOptions, out _optionsRestPos);
            CacheButtonTransform(btnQuitter, out _quitterRestPos);
            CacheButtonTransform(btnRetourOptions, out _retourRestPos);

            if (btnJouer != null) _jouerTextMesh = btnJouer.GetComponentInChildren<TextMesh>(true);
            if (btnOptions != null) _optionsTextMesh = btnOptions.GetComponentInChildren<TextMesh>(true);
            if (btnQuitter != null) _quitterTextMesh = btnQuitter.GetComponentInChildren<TextMesh>(true);
            if (btnRetourOptions != null) _retourTextMesh = btnRetourOptions.GetComponentInChildren<TextMesh>(true);

            IsOptionsOpen = false;
            RefreshBoardLabels();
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
            RefreshBoardLabels();
        }

        public void OpenMenuFromGameplay()
        {
            OpenMenuInternal(openDirectlyInOptions: false);
        }

        public void OpenOptionsFromGameplay()
        {
            OpenMenuInternal(openDirectlyInOptions: true);
        }

        private void OpenMenuInternal(bool openDirectlyInOptions)
        {
            if (IsMenuActive || _isTransitioning) return;

            IsMenuActive = true;
            IsOptionsOpen = openDirectlyInOptions;
            _gamepadSelectionIndex = 0;
            RefreshBoardLabels();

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

        public void OpenOptionsView()
        {
            IsOptionsOpen = true;
            _gamepadSelectionIndex = 0;
            ClearHover();
            RefreshBoardLabels();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                btnOptions != null ? btnOptions.position : transform.position, 0.7f);
        }

        public void CloseOptionsView()
        {
            IsOptionsOpen = false;
            _gamepadSelectionIndex = 0;
            ClearHover();
            RefreshBoardLabels();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                btnOptions != null ? btnOptions.position : transform.position, 0.7f);
        }

        private void StartGameplay()
        {
            if (_isTransitioning) return;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip,
                btnJouer != null ? btnJouer.position : transform.position, 0.8f);

            ClearHover();
            IsOptionsOpen = false;
            IsMenuActive = false;
            _hasEnteredGameplayOnce = true;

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
                fpsController.keyboardLookSpeed = _keyboardLookValues[_sensitivityIndex];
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

            // Retour au menu via Echap / Options (DualSense) ou acces direct aux options via touche O
            if (!IsMenuActive)
            {
                // Ne pas ouvrir le menu Pause si le Quest Book est ouvert (Echap/A sert a fermer le livre)
                if (DiegeticQuestBook.Instance != null && DiegeticQuestBook.Instance.IsOpen)
                    return;

                bool esc = Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame;
                bool openOptKey = Keyboard.current != null && Keyboard.current.oKey.wasPressedThisFrame;
                bool start = Gamepad.current != null && Gamepad.current.startButton.wasPressedThisFrame;

                if (openOptKey)
                    OpenOptionsFromGameplay();
                else if (esc || start)
                    OpenMenuFromGameplay();
                return;
            }

            // Touche A (Fermer) ou Echap / Rond DualSense : ferme les Options ou reprend le jeu
            bool closeActionPressed = FPSInteractionController.IsCloseOrDropKeyPressed()
                || (Keyboard.current != null && Keyboard.current.escapeKey.wasPressedThisFrame)
                || (Gamepad.current != null && Gamepad.current.buttonEast.wasPressedThisFrame);

            if (closeActionPressed)
            {
                if (IsOptionsOpen)
                {
                    CloseOptionsView();
                    return;
                }
                if (_hasEnteredGameplayOnce)
                {
                    StartGameplay();
                    return;
                }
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

            // 2b. Clavier PC dans le menu (Fleches Haut/Bas + E ou Entree pour valider)
            if (!activateTriggered && Keyboard.current != null)
            {
                int itemCount = (IsOptionsOpen && btnRetourOptions != null) ? 4 : 3;
                int kbDelta = 0;
                if (Keyboard.current.downArrowKey.wasPressedThisFrame || Keyboard.current.sKey.wasPressedThisFrame) kbDelta = 1;
                else if (Keyboard.current.upArrowKey.wasPressedThisFrame || Keyboard.current.wKey.wasPressedThisFrame) kbDelta = -1;

                if (kbDelta != 0)
                {
                    _gamepadSelectionIndex = (_gamepadSelectionIndex + kbDelta + itemCount) % itemCount;
                    SetHoveredButton(GetButtonByIndex(_gamepadSelectionIndex));
                }
                if ((Keyboard.current.eKey.wasPressedThisFrame || Keyboard.current.enterKey.wasPressedThisFrame) && _hoveredButton != null)
                    activateTriggered = true;
            }

            // 3. Manette PS5 DualSense : D-Pad / Stick gauche + Croix (buttonSouth)
            Gamepad gp = Gamepad.current;
            if (gp != null)
            {
                if (_gamepadNavCooldown > 0f) _gamepadNavCooldown -= Time.deltaTime;

                int itemCount = (IsOptionsOpen && btnRetourOptions != null) ? 4 : 3;
                float navY = gp.leftStick.ReadValue().y;
                int delta = 0;
                if (gp.dpad.down.wasPressedThisFrame || (navY < -0.6f && _gamepadNavCooldown <= 0f)) delta = 1;
                else if (gp.dpad.up.wasPressedThisFrame || (navY > 0.6f && _gamepadNavCooldown <= 0f)) delta = -1;

                if (delta != 0)
                {
                    _gamepadSelectionIndex = (_gamepadSelectionIndex + delta + itemCount) % itemCount;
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
            if (btnRetourOptions != null && btnRetourOptions.gameObject.activeSelf)
                AnimateButtonHover(btnRetourOptions, _retourRestPos, _hoveredButton == btnRetourOptions);

            if (activateTriggered && _hoveredButton != null)
            {
                ActivatePlank(_hoveredButton);
            }
        }

        public void ActivatePlank(Transform plank)
        {
            if (plank == null) return;

            if (!IsOptionsOpen)
            {
                if (plank == btnJouer) StartGameplay();
                else if (plank == btnOptions) OpenOptionsView();
                else if (plank == btnQuitter) QuitGame();
            }
            else
            {
                if (plank == btnJouer)
                {
                    CycleOrientationOption();
                }
                else if (plank == btnOptions)
                {
                    CycleWoodCuttingModeOption();
                }
                else if (plank == btnQuitter)
                {
                    if (btnRetourOptions != null)
                        CycleSensitivityOption();
                    else
                        CloseOptionsView();
                }
                else if (plank == btnRetourOptions)
                {
                    CloseOptionsView();
                }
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
                if (IsOptionsOpen && btnRetourOptions != null && btnRetourOptions.gameObject.activeSelf
                    && IsSameOrChild(hit.transform, btnRetourOptions))
                    return btnRetourOptions;
            }
            return null;
        }

        private Transform GetButtonByIndex(int idx)
        {
            if (idx == 0) return btnJouer;
            if (idx == 1) return btnOptions;
            if (idx == 2) return btnQuitter;
            return btnRetourOptions != null ? btnRetourOptions : btnQuitter;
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

        public void CycleOrientationOption()
        {
            if (orientationManager == null)
                orientationManager = FindAnyObjectByType<OrientationManager>();

            orientationManager?.CycleMode();
            RefreshBoardLabels();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                btnJouer != null ? btnJouer.position : transform.position, 0.7f);
        }

        public void CycleWoodCuttingModeOption()
        {
            if (woodCuttingSettings == null)
                woodCuttingSettings = FindAnyObjectByType<WoodCuttingSettings>();

            woodCuttingSettings?.CycleMode();
            RefreshBoardLabels();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                btnOptions != null ? btnOptions.position : transform.position, 0.7f);
        }

        private void CycleSensitivityOption()
        {
            _sensitivityIndex = (_sensitivityIndex + 1) % _sensitivityValues.Length;
            if (fpsController != null)
            {
                fpsController.mouseSensitivity = _sensitivityValues[_sensitivityIndex];
                fpsController.keyboardLookSpeed = _keyboardLookValues[_sensitivityIndex];
            }
            RefreshBoardLabels();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                btnQuitter != null ? btnQuitter.position : transform.position, 0.7f);
        }

        public void RefreshBoardLabels()
        {
            if (btnRetourOptions != null)
                btnRetourOptions.gameObject.SetActive(IsOptionsOpen);

            if (!IsOptionsOpen)
            {
                if (titleTextMesh != null) titleTextMesh.text = "ATELIER MENUISERIE";
                if (_jouerTextMesh != null) _jouerTextMesh.text = _hasEnteredGameplayOnce ? "REPRENDRE" : "JOUER";
                if (_optionsTextMesh != null) _optionsTextMesh.text = "OPTIONS";
                if (_quitterTextMesh != null) _quitterTextMesh.text = "QUITTER";
            }
            else
            {
                string orientLabel = orientationManager != null ? orientationManager.GetCurrentModeLabel() : "AUTO";
                string cutLabel = woodCuttingSettings != null ? woodCuttingSettings.GetModeDisplayLabel() : "PRESET GUIDE";

                if (titleTextMesh != null) titleTextMesh.text = "OPTIONS ATELIER";
                if (_jouerTextMesh != null) _jouerTextMesh.text = $"ECRAN : {orientLabel}";
                if (_optionsTextMesh != null) _optionsTextMesh.text = $"BOIS : {cutLabel}";
                if (_quitterTextMesh != null)
                    _quitterTextMesh.text = btnRetourOptions != null
                        ? $"CAMERA : {_sensitivityShortLabels[_sensitivityIndex]}"
                        : "RETOUR";
                if (_retourTextMesh != null) _retourTextMesh.text = "RETOUR";
            }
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

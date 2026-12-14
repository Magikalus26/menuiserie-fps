using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Controles tactiles minimalistes pour iPhone 16e (Horizontal, Vertical & Auto sur Safari iOS)
    /// respectant dynamiquement Screen.safeArea :
    /// - Mode a pied : stick gauche, rotation moitie droite, boutons contextuels (Attraper/Poser, Utiliser, Pivoter, Prix boutique)
    /// - Mode conduite Utilitaire_Trafic : fleches Gauche/Droite + pedales Frein/Gaz + boutons Camera / Sortir
    /// - Indicateur carriere discret en haut a gauche et bouton Options en haut a droite dans la Safe Area.
    /// </summary>
    public class MobileTouchControls : MonoBehaviour
    {
        [Header("References")]
        public FPSInteractionController fpsController;
        public DiegeticMainMenu mainMenu;
        public OrientationManager orientationManager;

        [Header("Parametres Stick Virtuel")]
        [SerializeField] private float stickRadius = 72f;

        private Canvas _canvas;
        private CanvasScaler _scaler;
        private RectTransform _safeAreaRoot;
        private RectTransform _stickBaseRect;
        private RectTransform _stickKnobRect;

        // Boutons contextuels a pied
        private RectTransform _btnPrimaryRect;
        private Image _btnPrimaryBg;
        private Text _btnPrimaryLabel;
        private RectTransform _btnUseToolRect;
        private Text _btnUseToolLabel;
        private RectTransform _btnRotateRect;
        private RectTransform _btnCycleToolRect;
        private Text _btnCycleToolLabel;
        private RectTransform _btnPriceUpRect;
        private RectTransform _btnPriceDownRect;
        private RectTransform _btnOptionsRect;
        private RectTransform _btnQuestBookRect;
        private Image _btnQuestBookImage;
        private Text _btnQuestBookLabel;
        private RectTransform _careerPillRect;
        private Text _careerPillText;

        // Boutons dedies a la conduite du fourgon Renault Trafic
        private RectTransform _btnSteerLeftRect;
        private RectTransform _btnSteerRightRect;
        private RectTransform _btnGasRect;
        private RectTransform _btnBrakeRect;
        private RectTransform _btnVanCamRect;
        private RectTransform _btnVanExitRect;

        private bool _touchDetected;
        private bool _isTouchHardware;
        private Rect _lastSafeArea;
        private int _lastScreenWidth;
        private int _lastScreenHeight;
        private bool _lastIsPortrait;

        private int _stickTouchId = -1;
        private int _lookTouchId = -1;
        private int _useToolTouchId = -1;
        private Vector2 _lastLookPos;

        private static Sprite _circleSprite;

        public bool IsUsingPortraitLayout => _lastIsPortrait;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern int SafariTouchDetect_IsTouchDevice();
#endif

        private void Awake()
        {
            if (fpsController == null)
                fpsController = FindAnyObjectByType<FPSInteractionController>();
            if (mainMenu == null)
                mainMenu = FindAnyObjectByType<DiegeticMainMenu>();
            if (orientationManager == null)
                orientationManager = FindAnyObjectByType<OrientationManager>();

            _isTouchHardware = DetectInitialTouchSupport();
            _touchDetected = _isTouchHardware;
            BuildTouchCanvas();
            SetCanvasVisible(false);
        }

        private void OnEnable()
        {
            if (orientationManager != null)
                orientationManager.OnOrientationChanged += HandleOrientationChanged;
        }

        private void OnDisable()
        {
            if (orientationManager != null)
                orientationManager.OnOrientationChanged -= HandleOrientationChanged;
        }

        private void HandleOrientationChanged(bool isPortrait)
        {
            ApplyOrientationAndSafeArea(force: true);
        }

        private static bool DetectInitialTouchSupport()
        {
            if (Application.isMobilePlatform) return true;
#if UNITY_WEBGL && !UNITY_EDITOR
            try
            {
                if (SafariTouchDetect_IsTouchDevice() == 1) return true;
            }
            catch { }
#endif
            return false;
        }

        private void Update()
        {
            if (fpsController == null) return;

            if (!_touchDetected && Touchscreen.current != null && Touchscreen.current.primaryTouch.press.wasPressedThisFrame)
                _touchDetected = true;
            else if (_touchDetected && !_isTouchHardware && !Application.isMobilePlatform && Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
                _touchDetected = false;

            fpsController.TouchModeActive = _touchDetected;

            TraficVehicleController activeTrafic = TraficVehicleController.ActiveVehicle;
            VanController activeVan = VanController.ActiveDrivingVan;
            bool isDriving = (activeTrafic != null && activeTrafic.IsPlayerSeated) || (activeVan != null && activeVan.IsDriving);
            bool questBookOpen = DiegeticQuestBook.Instance != null && DiegeticQuestBook.Instance.IsOpen;
            bool workstationFocused = (WorkstationCameraFocus.Instance != null && WorkstationCameraFocus.Instance.IsFocused)
                                   || (PlayerInteractionStateMachine.Instance != null && PlayerInteractionStateMachine.Instance.IsWorkstationZoom);
            bool gameplayActive = fpsController.GameplayEnabled || isDriving;

            // Bascule proprement le bouton "LIVRE" entre "LIVRE" (ouvrir) et "FERMER LIVRE" (fermer)
            // sans jamais figer la camera ni masquer la fermeture tactile !
            if (_btnQuestBookLabel != null)
                _btnQuestBookLabel.text = questBookOpen ? "FERMER" : "LIVRE";

            if (questBookOpen || workstationFocused)
            {
                // Garde le HUD tactile hors-jeu desactive pendant le Quest Book ou le Zoom Camera Machine
                // (qui affiche son propre bouton Safe Area "QUITTER LA MACHINE [A]")!
                SetCanvasVisible(false);
                ResetTouchState();
                return;
            }

            SetCanvasVisible(gameplayActive);
            if (!gameplayActive)
            {
                ResetTouchState();
                return;
            }

            ApplyOrientationAndSafeArea(force: false);
            UpdateCareerPill();

            if (isDriving)
            {
                SetOnFootControlsActive(false);
                SetDrivingControlsActive(_touchDetected);
                if (activeTrafic != null && activeTrafic.IsPlayerSeated)
                {
                    if (_touchDetected) ProcessTraficMultiTouch(activeTrafic);
                    else ProcessDesktopTraficReset(activeTrafic);
                }
                else
                {
                    if (_touchDetected) ProcessDrivingMultiTouch(activeVan);
                    else ProcessDesktopDrivingClicks(activeVan);
                }
                return;
            }

            SetDrivingControlsActive(false);
            if (_stickBaseRect != null)
                _stickBaseRect.gameObject.SetActive(_touchDetected);

            if (_touchDetected)
            {
                UpdateContextualButtonsVisibility();
                ProcessMultiTouch();
            }
            else
            {
                ResetTouchState();
                SetOnFootControlsActive(false);
                ProcessDesktopOptionsClick();
            }
        }

        private void UpdateCareerPill()
        {
            if (_careerPillText == null) return;
            TraficVehicleController trafic = TraficVehicleController.ActiveVehicle;
            if (trafic != null && trafic.IsPlayerSeated && !string.IsNullOrEmpty(trafic.CockpitStatusHint))
            {
                _careerPillText.text = trafic.CockpitStatusHint;
            }
            else
            {
                CareerProgressionManager c = CareerProgressionManager.Instance;
                if (c != null)
                    _careerPillText.text = c.GetCompactHudSummary();
            }

            if (_btnQuestBookImage != null && DiegeticQuestBook.Instance != null)
            {
                bool ready = DiegeticQuestBook.Instance.HasAnyReadyQuest();
                _btnQuestBookImage.color = ready
                    ? new Color(0.88f, 0.64f, 0.08f, 0.90f)
                    : new Color(0.28f, 0.16f, 0.09f, 0.72f);
            }
        }

        private void SetOnFootControlsActive(bool active)
        {
            if (_stickBaseRect != null) _stickBaseRect.gameObject.SetActive(active);
            if (_btnPrimaryRect != null) _btnPrimaryRect.gameObject.SetActive(active);
            if (_btnUseToolRect != null) _btnUseToolRect.gameObject.SetActive(active);
            if (_btnRotateRect != null) _btnRotateRect.gameObject.SetActive(active);
            if (_btnCycleToolRect != null) _btnCycleToolRect.gameObject.SetActive(active);
            if (_btnPriceUpRect != null) _btnPriceUpRect.gameObject.SetActive(active);
            if (_btnPriceDownRect != null) _btnPriceDownRect.gameObject.SetActive(active);
        }

        private void SetDrivingControlsActive(bool touchActive)
        {
            if (_btnSteerLeftRect != null) _btnSteerLeftRect.gameObject.SetActive(touchActive);
            if (_btnSteerRightRect != null) _btnSteerRightRect.gameObject.SetActive(touchActive);
            if (_btnGasRect != null) _btnGasRect.gameObject.SetActive(touchActive);
            if (_btnBrakeRect != null) _btnBrakeRect.gameObject.SetActive(touchActive);
            if (_btnVanCamRect != null) _btnVanCamRect.gameObject.SetActive(touchActive);
            if (_btnVanExitRect != null) _btnVanExitRect.gameObject.SetActive(touchActive);
        }

        private void ProcessDesktopOptionsClick()
        {
            if (Mouse.current != null && Cursor.lockState != CursorLockMode.Locked
                && Mouse.current.leftButton.wasPressedThisFrame)
            {
                Vector2 pos = Mouse.current.position.ReadValue();
                if (HitTestRect(_btnOptionsRect, pos))
                    mainMenu?.OpenOptionsFromGameplay();
                else if (HitTestRect(_btnQuestBookRect, pos))
                    DiegeticQuestBook.Instance?.ToggleOpen();
            }
        }

        private void ProcessDesktopTraficReset(TraficVehicleController trafic)
        {
            if (trafic == null) return;
            trafic.TouchThrottle = 0f;
            trafic.TouchSteer = 0f;
        }

        private void ProcessTraficMultiTouch(TraficVehicleController trafic)
        {
            if (trafic == null) return;
            Touchscreen ts = Touchscreen.current;
            if (ts == null)
            {
                trafic.TouchThrottle = 0f;
                trafic.TouchSteer = 0f;
                return;
            }

            float throttle = 0f;
            float steer = 0f;

            var touches = ts.touches;
            for (int i = 0; i < touches.Count; i++)
            {
                TouchControl touch = touches[i];
                if (!touch.press.isPressed && !touch.press.wasPressedThisFrame) continue;

                Vector2 pos = touch.position.ReadValue();
                bool began = touch.press.wasPressedThisFrame;

                if (began)
                {
                    if (HitTestRect(_btnVanExitRect, pos)) { trafic.ExitVehicle(); return; }
                    if (HitTestRect(_btnVanCamRect, pos)) { trafic.ToggleCameraView(); continue; }
                    if (HitTestRect(_btnOptionsRect, pos)) { mainMenu?.OpenOptionsFromGameplay(); continue; }

                    bool onDriveUi = HitTestRect(_btnSteerLeftRect, pos) || HitTestRect(_btnSteerRightRect, pos)
                                  || HitTestRect(_btnGasRect, pos) || HitTestRect(_btnBrakeRect, pos);
                    if (!onDriveUi)
                    {
                        // Tap direct sur l'ecran OS OpenR Link ou sur un bouton du tableau de bord (Lecteur carte / Start-Stop)
                        if (trafic.TriggerCockpitScreenTap(pos))
                            continue;
                        _lookTouchId = touch.touchId.ReadValue();
                        _lastLookPos = pos;
                    }
                }

                if (touch.touchId.ReadValue() == _lookTouchId && !began)
                {
                    Vector2 delta = pos - _lastLookPos;
                    _lastLookPos = pos;
                    trafic.AddTouchCockpitLookDelta(delta);
                }

                if (HitTestRect(_btnSteerLeftRect, pos)) steer -= 1f;
                if (HitTestRect(_btnSteerRightRect, pos)) steer += 1f;
                if (HitTestRect(_btnGasRect, pos)) throttle += 1f;
                if (HitTestRect(_btnBrakeRect, pos)) throttle -= 1f;
            }

            trafic.TouchThrottle = Mathf.Clamp(throttle, -1f, 1f);
            trafic.TouchSteer = Mathf.Clamp(steer, -1f, 1f);
        }

        private void ProcessDesktopDrivingClicks(VanController van)
        {
            if (van == null) return;
            van.TouchThrottle = 0f;
            van.TouchSteer = 0f;
        }

        private void ProcessDrivingMultiTouch(VanController van)
        {
            if (van == null) return;
            Touchscreen ts = Touchscreen.current;
            if (ts == null)
            {
                van.TouchThrottle = 0f;
                van.TouchSteer = 0f;
                return;
            }

            float throttle = 0f;
            float steer = 0f;

            var touches = ts.touches;
            for (int i = 0; i < touches.Count; i++)
            {
                TouchControl touch = touches[i];
                if (!touch.press.isPressed && !touch.press.wasPressedThisFrame) continue;

                Vector2 pos = touch.position.ReadValue();
                bool began = touch.press.wasPressedThisFrame;

                if (began)
                {
                    if (HitTestRect(_btnVanExitRect, pos)) { van.ExitVan(); return; }
                    if (HitTestRect(_btnVanCamRect, pos)) { van.ToggleCameraView(); continue; }
                    if (HitTestRect(_btnOptionsRect, pos)) { mainMenu?.OpenOptionsFromGameplay(); continue; }
                }

                if (HitTestRect(_btnSteerLeftRect, pos)) steer -= 1f;
                if (HitTestRect(_btnSteerRightRect, pos)) steer += 1f;
                if (HitTestRect(_btnGasRect, pos)) throttle += 1f;
                if (HitTestRect(_btnBrakeRect, pos)) throttle -= 1f;
            }

            van.TouchThrottle = Mathf.Clamp(throttle, -1f, 1f);
            van.TouchSteer = Mathf.Clamp(steer, -1f, 1f);
        }

        private void ResetTouchState()
        {
            _stickTouchId = -1;
            _lookTouchId = -1;
            _useToolTouchId = -1;
            if (fpsController != null)
            {
                fpsController.TouchMoveInput = Vector2.zero;
                fpsController.SetTouchToolUseHeld(false);
            }
            if (_stickKnobRect != null)
                _stickKnobRect.anchoredPosition = Vector2.zero;
        }

        private ShopPodiumSlot GetTargetedOccupiedPodium()
        {
            Collider col = fpsController != null ? fpsController.CurrentHitCollider : null;
            if (col == null) return null;
            ShopPodiumSlot slot = col.GetComponentInParent<ShopPodiumSlot>();
            return (slot != null && slot.HasFurniture) ? slot : null;
        }

        private void UpdateContextualButtonsVisibility()
        {
            InteractionContextInfo ctx = fpsController.CurrentContext;
            ShopPodiumSlot targetPodium = GetTargetedOccupiedPodium();
            bool hasTarget = fpsController.CurrentHitCollider != null && ctx.CanGrabOrInteract;

            // Si MobileWoodworkingHUD est actif, il gere de facon exclusive ActionBtn / DropBtn / RotateBtn / ExitZoomBtn
            // (zero bouton duplique, zero chevauchement sur iPhone 16e!)
            if (MobileWoodworkingHUD.Instance != null)
            {
                if (_btnPrimaryRect != null) _btnPrimaryRect.gameObject.SetActive(false);
                if (_btnUseToolRect != null) _btnUseToolRect.gameObject.SetActive(false);
                if (_btnRotateRect != null) _btnRotateRect.gameObject.SetActive(false);
                if (_btnCycleToolRect != null) _btnCycleToolRect.gameObject.SetActive(false);

                bool showShopPrice = targetPodium != null && !ctx.IsHoldingObject;
                if (_btnPriceUpRect != null) _btnPriceUpRect.gameObject.SetActive(showShopPrice);
                if (_btnPriceDownRect != null) _btnPriceDownRect.gameObject.SetActive(showShopPrice);
                return;
            }

            if (_btnPrimaryRect != null)
            {
                bool showPrimary = ctx.CanGrabOrInteract;
                _btnPrimaryRect.gameObject.SetActive(showPrimary);
                if (showPrimary && _btnPrimaryLabel != null)
                {
                    _btnPrimaryLabel.text = FormatMobilePrimaryLabel(ctx, hasTarget);
                    if (_btnPrimaryBg != null)
                    {
                        bool isDropOnly = ctx.IsHoldingObject && ctx.PrimaryActionLabel == "POSER";
                        _btnPrimaryBg.color = isDropOnly
                            ? new Color(0.82f, 0.42f, 0.14f, 0.90f)
                            : new Color(0.95f, 0.68f, 0.08f, 0.92f);
                    }
                }
            }

            if (_btnUseToolRect != null)
            {
                bool showUse = ctx.HasEquippedTool && !ctx.IsHoldingObject;
                _btnUseToolRect.gameObject.SetActive(showUse);
                if (showUse && _btnUseToolLabel != null)
                    _btnUseToolLabel.text = ctx.PrimaryActionLabel == "VERNIR" ? "VERNIR" : "UTILISER OUTIL";
            }

            if (_btnRotateRect != null)
                _btnRotateRect.gameObject.SetActive(ctx.IsHoldingWood);

            if (_btnCycleToolRect != null)
            {
                bool canDropOrPark = (ctx.HasEquippedTool && !ctx.IsHoldingObject)
                    || fpsController.HeldKeyCard != null
                    || fpsController.PushedCart != null
                    || (ctx.IsHoldingObject && ctx.PrimaryActionLabel != "POSER");
                _btnCycleToolRect.gameObject.SetActive(canDropOrPark);
                if (canDropOrPark && _btnCycleToolLabel != null)
                {
                    if (fpsController.PushedCart != null) _btnCycleToolLabel.text = "GARER CHARIOT";
                    else if (ctx.IsHoldingObject) _btnCycleToolLabel.text = "POSER OBJET";
                    else if (fpsController.HeldKeyCard != null) _btnCycleToolLabel.text = "POSER CARTE";
                    else _btnCycleToolLabel.text = "POSER OUTIL";
                }
            }

            bool showPriceControls = targetPodium != null && !ctx.IsHoldingObject;
            if (_btnPriceUpRect != null) _btnPriceUpRect.gameObject.SetActive(showPriceControls);
            if (_btnPriceDownRect != null) _btnPriceDownRect.gameObject.SetActive(showPriceControls);
        }

        private static string FormatMobilePrimaryLabel(InteractionContextInfo ctx, bool hasTarget)
        {
            string raw = string.IsNullOrEmpty(ctx.PrimaryActionLabel) ? "" : ctx.PrimaryActionLabel.Trim();
            raw = raw.Replace(" [E]", "").Replace("[E]", "").Replace(" (E)", "").Replace("(E)", "").Replace(" [A / E]", "").Trim();

            if (string.IsNullOrEmpty(raw))
                return "PRENDRE / UTILISER";

            if (ctx.IsHoldingObject && raw == "POSER")
                return "POSER";

            if (raw.StartsWith("MAINS PLEINES"))
                return "MAINS PLEINES";

            if (raw.StartsWith("FACONNER"))
                return "FAÇONNER";

            // Garde un libelle tactile court, tres lisible et clairement identifie "PRENDRE / UTILISER"
            string detail = raw;
            if (detail.StartsWith("ACHETER / PRENDRE ")) detail = detail.Substring("ACHETER / PRENDRE ".Length);
            else if (detail.StartsWith("PRENDRE ")) detail = detail.Substring("PRENDRE ".Length);
            else if (detail.StartsWith("ATTRAPER ")) detail = detail.Substring("ATTRAPER ".Length);

            if (detail.Length > 26)
                detail = detail.Substring(0, 25) + ".";

            if (!hasTarget || detail == "ATTRAPER" || detail == "PRENDRE")
                return "PRENDRE / UTILISER";

            return $"PRENDRE / UTILISER\n{detail}";
        }

        private void ProcessMultiTouch()
        {
            Touchscreen ts = Touchscreen.current;
            if (ts == null) return;

            bool stickStillActive = false;
            bool lookStillActive = false;
            bool useToolStillActive = false;

            var touches = ts.touches;
            for (int i = 0; i < touches.Count; i++)
            {
                TouchControl touch = touches[i];
                if (!touch.press.isPressed && !touch.press.wasPressedThisFrame)
                    continue;

                int id = touch.touchId.ReadValue();
                Vector2 pos = touch.position.ReadValue();
                bool began = touch.press.wasPressedThisFrame;

                if (began)
                {
                    if (MobileWoodworkingHUD.Instance != null && MobileWoodworkingHUD.Instance.IsScreenPointOverAnyActiveButton(pos))
                        continue;

                    if (HitTestRect(_btnPriceUpRect, pos))
                    {
                        GetTargetedOccupiedPodium()?.AdjustPrice(10);
                        continue;
                    }
                    if (HitTestRect(_btnPriceDownRect, pos))
                    {
                        GetTargetedOccupiedPodium()?.AdjustPrice(-10);
                        continue;
                    }
                    if (HitTestRect(_btnPrimaryRect, pos))
                    {
                        fpsController.TriggerTouchPrimaryAction();
                        continue;
                    }
                    if (HitTestRect(_btnRotateRect, pos))
                    {
                        fpsController.TriggerRotateHeldPiece(1f);
                        continue;
                    }
                    if (HitTestRect(_btnCycleToolRect, pos))
                    {
                        if (fpsController.PushedCart != null)
                            fpsController.PushedCart.SetPushed(fpsController, false);
                        else
                            fpsController.DropOrStowCurrentHandItem();
                        continue;
                    }
                    if (HitTestRect(_btnOptionsRect, pos))
                    {
                        mainMenu?.OpenOptionsFromGameplay();
                        continue;
                    }
                    if (HitTestRect(_btnQuestBookRect, pos))
                    {
                        ResetTouchState();
                        DiegeticQuestBook.Instance?.ToggleOpen();
                        return;
                    }
                    if (HitTestRect(_btnUseToolRect, pos))
                    {
                        _useToolTouchId = id;
                        useToolStillActive = true;
                        fpsController.SetTouchToolUseHeld(true);
                        continue;
                    }

                    // Tap tactile direct sur l'ecran 3D d'une caisse automatique (SelfCheckoutOS) sur iPhone 16e
                    if (Camera.main != null && SelfCheckoutOS.AllCheckouts.Count > 0)
                    {
                        Ray tapRay = Camera.main.ScreenPointToRay(pos);
                        if (SelfCheckoutOS.TryGlobalTouchRay(tapRay, fpsController))
                            continue;
                    }

                    float splitX = Screen.width * (_lastIsPortrait ? 0.50f : 0.45f);
                    if (pos.x < splitX && _stickTouchId == -1)
                    {
                        _stickTouchId = id;
                    }
                    else if (pos.x >= splitX && _lookTouchId == -1)
                    {
                        _lookTouchId = id;
                        _lastLookPos = pos;
                    }
                }

                if (id == _useToolTouchId)
                {
                    useToolStillActive = true;
                }
                else if (id == _stickTouchId)
                {
                    stickStillActive = true;
                    UpdateVirtualStick(pos);
                }
                else if (id == _lookTouchId)
                {
                    lookStillActive = true;
                    Vector2 delta = pos - _lastLookPos;
                    _lastLookPos = pos;
                    fpsController.AddTouchLookDelta(delta);
                }
            }

            if (!stickStillActive)
            {
                _stickTouchId = -1;
                fpsController.TouchMoveInput = Vector2.zero;
                if (_stickKnobRect != null)
                    _stickKnobRect.anchoredPosition = Vector2.zero;
            }

            if (!lookStillActive) _lookTouchId = -1;

            if (!useToolStillActive)
            {
                _useToolTouchId = -1;
                fpsController.SetTouchToolUseHeld(false);
            }
        }

        private void UpdateVirtualStick(Vector2 screenPos)
        {
            if (_stickBaseRect == null || _stickKnobRect == null) return;
            if (RectTransformUtility.ScreenPointToLocalPointInRectangle(_stickBaseRect, screenPos, null, out Vector2 localPt))
            {
                Vector2 clamped = Vector2.ClampMagnitude(localPt, stickRadius);
                _stickKnobRect.anchoredPosition = clamped;
                fpsController.TouchMoveInput = clamped / stickRadius;
            }
        }

        private static bool HitTestRect(RectTransform rt, Vector2 screenPos)
        {
            if (rt == null || !rt.gameObject.activeInHierarchy) return false;
            return RectTransformUtility.RectangleContainsScreenPoint(rt, screenPos, null);
        }

        private void SetCanvasVisible(bool visible)
        {
            if (_canvas != null && _canvas.gameObject.activeSelf != visible)
                _canvas.gameObject.SetActive(visible);
        }

        public void ApplyOrientationAndSafeArea(bool force)
        {
            if (_safeAreaRoot == null || Screen.width <= 0 || Screen.height <= 0) return;

            bool isPortrait = orientationManager != null
                ? orientationManager.IsPortrait
                : Screen.height > Screen.width;
            Rect safe = Screen.safeArea;

            if (!force && safe == _lastSafeArea && Screen.width == _lastScreenWidth
                && Screen.height == _lastScreenHeight && isPortrait == _lastIsPortrait)
            {
                return;
            }

            _lastSafeArea = safe;
            _lastScreenWidth = Screen.width;
            _lastScreenHeight = Screen.height;
            _lastIsPortrait = isPortrait;

            Vector2 min = safe.position;
            Vector2 max = safe.position + safe.size;
            min.x /= Screen.width;
            min.y /= Screen.height;
            max.x /= Screen.width;
            max.y /= Screen.height;

            _safeAreaRoot.anchorMin = min;
            _safeAreaRoot.anchorMax = max;
            _safeAreaRoot.offsetMin = Vector2.zero;
            _safeAreaRoot.offsetMax = Vector2.zero;

            if (_scaler != null)
            {
                _scaler.referenceResolution = isPortrait
                    ? new Vector2(544f, 1179f)
                    : new Vector2(1179f, 544f);
            }

            if (isPortrait)
            {
                if (_stickBaseRect != null) { _stickBaseRect.anchoredPosition = new Vector2(96f, 128f); _stickBaseRect.sizeDelta = new Vector2(146f, 146f); }
                if (_btnPrimaryRect != null) { _btnPrimaryRect.anchoredPosition = new Vector2(-108f, 126f); _btnPrimaryRect.sizeDelta = new Vector2(188f, 76f); }
                if (_btnUseToolRect != null) { _btnUseToolRect.anchoredPosition = new Vector2(-108f, 214f); _btnUseToolRect.sizeDelta = new Vector2(168f, 64f); }
                if (_btnRotateRect != null) { _btnRotateRect.anchoredPosition = new Vector2(-282f, 126f); _btnRotateRect.sizeDelta = new Vector2(142f, 56f); }
                if (_btnCycleToolRect != null) { _btnCycleToolRect.anchoredPosition = new Vector2(-108f, 290f); _btnCycleToolRect.sizeDelta = new Vector2(154f, 54f); }
                if (_btnPriceUpRect != null) { _btnPriceUpRect.anchoredPosition = new Vector2(-92f, 360f); }
                if (_btnPriceDownRect != null) { _btnPriceDownRect.anchoredPosition = new Vector2(-216f, 360f); }
                if (_btnOptionsRect != null) { _btnOptionsRect.anchoredPosition = new Vector2(-68f, -44f); }
                if (_btnQuestBookRect != null) { _btnQuestBookRect.anchoredPosition = new Vector2(-68f, -92f); }
                if (_careerPillRect != null) { _careerPillRect.anchoredPosition = new Vector2(158f, -44f); _careerPillRect.sizeDelta = new Vector2(284f, 36f); }
                // Conduite Portrait
                if (_btnSteerLeftRect != null) { _btnSteerLeftRect.anchoredPosition = new Vector2(68f, 122f); }
                if (_btnSteerRightRect != null) { _btnSteerRightRect.anchoredPosition = new Vector2(174f, 122f); }
                if (_btnGasRect != null) { _btnGasRect.anchoredPosition = new Vector2(-74f, 194f); }
                if (_btnBrakeRect != null) { _btnBrakeRect.anchoredPosition = new Vector2(-74f, 108f); }
                if (_btnVanCamRect != null) { _btnVanCamRect.anchoredPosition = new Vector2(-68f, -100f); }
                if (_btnVanExitRect != null) { _btnVanExitRect.anchoredPosition = new Vector2(-180f, -44f); }
            }
            else
            {
                if (_stickBaseRect != null) { _stickBaseRect.anchoredPosition = new Vector2(108f, 102f); _stickBaseRect.sizeDelta = new Vector2(156f, 156f); }
                if (_btnPrimaryRect != null) { _btnPrimaryRect.anchoredPosition = new Vector2(-114f, 96f); _btnPrimaryRect.sizeDelta = new Vector2(198f, 76f); }
                if (_btnUseToolRect != null) { _btnUseToolRect.anchoredPosition = new Vector2(-114f, 184f); _btnUseToolRect.sizeDelta = new Vector2(172f, 64f); }
                if (_btnRotateRect != null) { _btnRotateRect.anchoredPosition = new Vector2(-298f, 166f); _btnRotateRect.sizeDelta = new Vector2(142f, 56f); }
                if (_btnCycleToolRect != null) { _btnCycleToolRect.anchoredPosition = new Vector2(-298f, 96f); _btnCycleToolRect.sizeDelta = new Vector2(142f, 54f); }
                if (_btnPriceUpRect != null) { _btnPriceUpRect.anchoredPosition = new Vector2(-298f, 178f); }
                if (_btnPriceDownRect != null) { _btnPriceDownRect.anchoredPosition = new Vector2(-422f, 178f); }
                if (_btnOptionsRect != null) { _btnOptionsRect.anchoredPosition = new Vector2(-68f, -38f); }
                if (_btnQuestBookRect != null) { _btnQuestBookRect.anchoredPosition = new Vector2(-176f, -38f); }
                if (_careerPillRect != null) { _careerPillRect.anchoredPosition = new Vector2(196f, -38f); _careerPillRect.sizeDelta = new Vector2(360f, 36f); }
                // Conduite Paysage
                if (_btnSteerLeftRect != null) { _btnSteerLeftRect.anchoredPosition = new Vector2(82f, 98f); }
                if (_btnSteerRightRect != null) { _btnSteerRightRect.anchoredPosition = new Vector2(194f, 98f); }
                if (_btnGasRect != null) { _btnGasRect.anchoredPosition = new Vector2(-84f, 106f); }
                if (_btnBrakeRect != null) { _btnBrakeRect.anchoredPosition = new Vector2(-206f, 98f); }
                if (_btnVanCamRect != null) { _btnVanCamRect.anchoredPosition = new Vector2(-184f, -38f); }
                if (_btnVanExitRect != null) { _btnVanExitRect.anchoredPosition = new Vector2(-296f, -38f); }
            }
        }

        private void BuildTouchCanvas()
        {
            GameObject canvasGo = new GameObject("TouchControls_SafeArea_Canvas");
            canvasGo.transform.SetParent(transform, false);

            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 50;

            _scaler = canvasGo.AddComponent<CanvasScaler>();
            _scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            _scaler.referenceResolution = new Vector2(1179f, 544f);
            _scaler.matchWidthOrHeight = 0.5f;

            GameObject safeGo = new GameObject("SafeAreaRoot");
            safeGo.transform.SetParent(canvasGo.transform, false);
            _safeAreaRoot = safeGo.AddComponent<RectTransform>();
            _safeAreaRoot.anchorMin = Vector2.zero;
            _safeAreaRoot.anchorMax = Vector2.one;
            _safeAreaRoot.offsetMin = Vector2.zero;
            _safeAreaRoot.offsetMax = Vector2.zero;

            Sprite circle = GetCircleSprite();

            // Stick virtuel gauche
            GameObject stickBase = new GameObject("VirtualStick_Base");
            stickBase.transform.SetParent(_safeAreaRoot, false);
            _stickBaseRect = stickBase.AddComponent<RectTransform>();
            _stickBaseRect.anchorMin = Vector2.zero;
            _stickBaseRect.anchorMax = Vector2.zero;
            _stickBaseRect.pivot = new Vector2(0.5f, 0.5f);
            _stickBaseRect.anchoredPosition = new Vector2(108f, 102f);
            _stickBaseRect.sizeDelta = new Vector2(156f, 156f);

            Image baseImg = stickBase.AddComponent<Image>();
            baseImg.sprite = circle;
            baseImg.color = new Color(0.14f, 0.10f, 0.07f, 0.38f);
            baseImg.raycastTarget = false;

            GameObject stickKnob = new GameObject("VirtualStick_Knob");
            stickKnob.transform.SetParent(stickBase.transform, false);
            _stickKnobRect = stickKnob.AddComponent<RectTransform>();
            _stickKnobRect.anchorMin = new Vector2(0.5f, 0.5f);
            _stickKnobRect.anchorMax = new Vector2(0.5f, 0.5f);
            _stickKnobRect.sizeDelta = new Vector2(68f, 68f);

            Image knobImg = stickKnob.AddComponent<Image>();
            knobImg.sprite = circle;
            knobImg.color = new Color(0.95f, 0.72f, 0.16f, 0.78f);
            knobImg.raycastTarget = false;

            // Boutons contextuels a pied
            (_btnPrimaryRect, _btnPrimaryLabel) = CreateAnchoredButton(
                "Btn_ContextPrimary", "PRENDRE / UTILISER", new Vector2(1f, 0f), new Vector2(-114f, 96f), new Vector2(198f, 76f),
                new Color(0.95f, 0.68f, 0.08f, 0.92f), new Color(0.10f, 0.07f, 0.03f, 1f), 16);
            _btnPrimaryBg = _btnPrimaryRect.GetComponent<Image>();
            _btnPrimaryLabel.resizeTextForBestFit = true;
            _btnPrimaryLabel.resizeTextMinSize = 11;
            _btnPrimaryLabel.resizeTextMaxSize = 17;
            Outline primaryOutline = _btnPrimaryRect.gameObject.AddComponent<Outline>();
            primaryOutline.effectColor = new Color(1f, 0.96f, 0.80f, 0.90f);
            primaryOutline.effectDistance = new Vector2(2f, -2f);

            (_btnUseToolRect, _btnUseToolLabel) = CreateAnchoredButton(
                "Btn_ContextUseTool", "UTILISER OUTIL", new Vector2(1f, 0f), new Vector2(-114f, 184f), new Vector2(172f, 64f),
                new Color(0.22f, 0.68f, 0.36f, 0.88f), Color.white, 16);

            (_btnRotateRect, _) = CreateAnchoredButton(
                "Btn_ContextRotate45", "PIVOTER 45°", new Vector2(1f, 0f), new Vector2(-298f, 96f), new Vector2(142f, 58f),
                new Color(0.22f, 0.25f, 0.30f, 0.84f), Color.white, 16);

            (_btnCycleToolRect, _btnCycleToolLabel) = CreateAnchoredButton(
                "Btn_DropTool", "POSER OUTIL", new Vector2(1f, 0f), new Vector2(-298f, 96f), new Vector2(142f, 54f),
                new Color(0.20f, 0.15f, 0.11f, 0.84f), new Color(0.97f, 0.90f, 0.75f, 1f), 15);

            // Boutons etiquetage prix en boutique
            (_btnPriceUpRect, _) = CreateAnchoredButton(
                "Btn_ShopPriceUp", "PRIX +10€", new Vector2(1f, 0f), new Vector2(-248f, 170f), new Vector2(114f, 50f),
                new Color(0.18f, 0.56f, 0.28f, 0.85f), Color.white, 16);
            (_btnPriceDownRect, _) = CreateAnchoredButton(
                "Btn_ShopPriceDown", "PRIX -10€", new Vector2(1f, 0f), new Vector2(-372f, 170f), new Vector2(114f, 50f),
                new Color(0.72f, 0.22f, 0.18f, 0.85f), Color.white, 16);

            // Boutons dedies conduite fourgon Trafic
            (_btnSteerLeftRect, _) = CreateAnchoredButton(
                "Btn_VanSteerLeft", "◀", new Vector2(0f, 0f), new Vector2(82f, 98f), new Vector2(96f, 76f),
                new Color(0.18f, 0.20f, 0.24f, 0.82f), Color.white, 28);
            (_btnSteerRightRect, _) = CreateAnchoredButton(
                "Btn_VanSteerRight", "▶", new Vector2(0f, 0f), new Vector2(194f, 98f), new Vector2(96f, 76f),
                new Color(0.18f, 0.20f, 0.24f, 0.82f), Color.white, 28);
            (_btnGasRect, _) = CreateAnchoredButton(
                "Btn_VanGas", "GAZ", new Vector2(1f, 0f), new Vector2(-84f, 106f), new Vector2(106f, 82f),
                new Color(0.20f, 0.68f, 0.32f, 0.86f), Color.white, 20);
            (_btnBrakeRect, _) = CreateAnchoredButton(
                "Btn_VanBrake", "FREIN", new Vector2(1f, 0f), new Vector2(-206f, 98f), new Vector2(106f, 68f),
                new Color(0.80f, 0.22f, 0.16f, 0.86f), Color.white, 18);
            (_btnVanCamRect, _) = CreateAnchoredButton(
                "Btn_VanCam", "CAM", new Vector2(1f, 1f), new Vector2(-184f, -38f), new Vector2(94f, 38f),
                new Color(0.16f, 0.22f, 0.30f, 0.78f), Color.white, 16);
            (_btnVanExitRect, _) = CreateAnchoredButton(
                "Btn_VanExit", "SORTIR", new Vector2(1f, 1f), new Vector2(-296f, -38f), new Vector2(102f, 38f),
                new Color(0.76f, 0.34f, 0.12f, 0.84f), Color.white, 16);

            // Bouton discret Options (haut droite), bouton Livre (Quest Book) & indicateur Carriere (haut gauche)
            (_btnOptionsRect, _) = CreateAnchoredButton(
                "Btn_InGameOptions", "OPTIONS", new Vector2(1f, 1f), new Vector2(-68f, -38f), new Vector2(100f, 38f),
                new Color(0.16f, 0.11f, 0.08f, 0.58f), new Color(0.97f, 0.90f, 0.75f, 0.92f), 17);
            (_btnQuestBookRect, _btnQuestBookLabel) = CreateAnchoredButton(
                "Btn_QuestBook", "LIVRE", new Vector2(1f, 1f), new Vector2(-176f, -38f), new Vector2(96f, 38f),
                new Color(0.28f, 0.16f, 0.09f, 0.72f), new Color(0.99f, 0.94f, 0.78f, 0.98f), 17);
            _btnQuestBookImage = _btnQuestBookRect.GetComponent<Image>();
            (_careerPillRect, _careerPillText) = CreateAnchoredButton(
                "CareerStatus_Pill", "J1 | 150 EUR | NRJ 100%", new Vector2(0f, 1f), new Vector2(196f, -38f), new Vector2(360f, 36f),
                new Color(0.14f, 0.10f, 0.07f, 0.52f), new Color(0.98f, 0.90f, 0.68f, 0.95f), 15);

            SetDrivingControlsActive(false);
            ApplyOrientationAndSafeArea(force: true);
        }

        private (RectTransform rect, Text label) CreateAnchoredButton(
            string name, string text, Vector2 anchor, Vector2 anchoredPos, Vector2 size,
            Color bgColor, Color textColor, int fontSize)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(_safeAreaRoot, false);

            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchor;
            rt.anchorMax = anchor;
            rt.pivot = new Vector2(0.5f, 0.5f);
            rt.anchoredPosition = anchoredPos;
            rt.sizeDelta = size;

            Image bg = go.AddComponent<Image>();
            bg.color = bgColor;
            bg.raycastTarget = false;

            GameObject txtGo = new GameObject("Label");
            txtGo.transform.SetParent(go.transform, false);
            RectTransform trt = txtGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(6f, 4f);
            trt.offsetMax = new Vector2(-6f, -4f);

            Text label = txtGo.AddComponent<Text>();
            label.text = text;
            label.alignment = TextAnchor.MiddleCenter;
            label.fontStyle = FontStyle.Bold;
            label.fontSize = fontSize;
            label.color = textColor;
            label.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            label.raycastTarget = false;

            return (rt, label);
        }

        private static Sprite GetCircleSprite()
        {
            if (_circleSprite != null) return _circleSprite;

            const int size = 64;
            Texture2D tex = new Texture2D(size, size, TextureFormat.RGBA32, false);
            float center = (size - 1) * 0.5f;
            float r = size * 0.48f;

            for (int y = 0; y < size; y++)
            {
                for (int x = 0; x < size; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(center, center));
                    float a = Mathf.Clamp01((r - d) * 0.9f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            _circleSprite = Sprite.Create(tex, new Rect(0, 0, size, size), new Vector2(0.5f, 0.5f));
            return _circleSprite;
        }
    }
}

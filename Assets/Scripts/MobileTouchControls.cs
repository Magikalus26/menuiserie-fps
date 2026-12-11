using System.Runtime.InteropServices;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.InputSystem.Controls;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Controles tactiles minimalistes pour iPhone 16e (Paysage, Safari iOS) respectant Screen.safeArea :
    /// - Stick virtuel gauche pour se deplacer
    /// - Glisser sur la moitie droite de l'ecran pour tourner la camera
    /// - Boutons tactiles contextuels en bas a droite qui n'apparaissent que lorsqu'une action est disponible
    ///   (Attraper/Poser, Utiliser outil, Pivoter 45 deg).
    /// Totalement masque sur PC / Clavier-Souris.
    /// </summary>
    public class MobileTouchControls : MonoBehaviour
    {
        [Header("References")]
        public FPSInteractionController fpsController;
        public DiegeticMainMenu mainMenu;

        [Header("Parametres Stick Virtuel")]
        [SerializeField] private float stickRadius = 72f;

        private Canvas _canvas;
        private RectTransform _safeAreaRoot;
        private RectTransform _stickBaseRect;
        private RectTransform _stickKnobRect;

        // Boutons contextuels (visibles uniquement quand l'action est disponible)
        private RectTransform _btnPrimaryRect;
        private Text _btnPrimaryLabel;
        private RectTransform _btnUseToolRect;
        private Text _btnUseToolLabel;
        private RectTransform _btnRotateRect;
        private RectTransform _btnCycleToolRect;
        private RectTransform _btnMenuRect;

        private bool _touchDetected;
        private Rect _lastSafeArea;
        private int _stickTouchId = -1;
        private int _lookTouchId = -1;
        private int _useToolTouchId = -1;
        private Vector2 _lastLookPos;

        private static Sprite _circleSprite;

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

            _touchDetected = DetectInitialTouchSupport();
            BuildTouchCanvas();
            SetCanvasVisible(false);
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

            // Active dynamiquement le mode tactile si l'utilisateur touche l'ecran
            if (!_touchDetected && Touchscreen.current != null && Touchscreen.current.primaryTouch.press.wasPressedThisFrame)
            {
                _touchDetected = true;
            }
            else if (_touchDetected && !Application.isMobilePlatform && Keyboard.current != null && Keyboard.current.anyKey.wasPressedThisFrame)
            {
                _touchDetected = false;
            }

            fpsController.TouchModeActive = _touchDetected;

            bool shouldShow = _touchDetected && fpsController.GameplayEnabled;
            SetCanvasVisible(shouldShow);
            if (!shouldShow)
            {
                ResetTouchState();
                return;
            }

            ApplySafeAreaIfNeeded();
            UpdateContextualButtonsVisibility();
            ProcessMultiTouch();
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

        private void UpdateContextualButtonsVisibility()
        {
            InteractionContextInfo ctx = fpsController.CurrentContext;

            if (_btnPrimaryRect != null)
            {
                _btnPrimaryRect.gameObject.SetActive(ctx.CanGrabOrInteract);
                if (ctx.CanGrabOrInteract && _btnPrimaryLabel != null)
                    _btnPrimaryLabel.text = ctx.PrimaryActionLabel;
            }

            if (_btnUseToolRect != null)
            {
                bool showUse = ctx.HasEquippedTool && !ctx.IsHoldingObject;
                _btnUseToolRect.gameObject.SetActive(showUse);
                if (showUse && _btnUseToolLabel != null)
                {
                    _btnUseToolLabel.text = ctx.PrimaryActionLabel == "VERNIR" ? "VERNIR" : "UTILISER";
                }
            }

            if (_btnRotateRect != null)
                _btnRotateRect.gameObject.SetActive(ctx.IsHoldingWood);

            if (_btnCycleToolRect != null)
                _btnCycleToolRect.gameObject.SetActive(!ctx.IsHoldingObject);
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
                    // Verifie d'abord les boutons contextuels en bas a droite (et le bouton Menu)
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
                        fpsController.CycleWorkshopTool(1);
                        continue;
                    }
                    if (HitTestRect(_btnMenuRect, pos))
                    {
                        mainMenu?.OpenMenuFromGameplay();
                        continue;
                    }
                    if (HitTestRect(_btnUseToolRect, pos))
                    {
                        _useToolTouchId = id;
                        useToolStillActive = true;
                        fpsController.SetTouchToolUseHeld(true);
                        continue;
                    }

                    // Zone stick virtuel (moitie gauche) vs Camera Look (moitie droite)
                    if (pos.x < Screen.width * 0.45f && _stickTouchId == -1)
                    {
                        _stickTouchId = id;
                    }
                    else if (pos.x >= Screen.width * 0.45f && _lookTouchId == -1)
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

            if (!lookStillActive)
                _lookTouchId = -1;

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

        private void ApplySafeAreaIfNeeded()
        {
            if (_safeAreaRoot == null || Screen.width <= 0 || Screen.height <= 0) return;
            Rect safe = Screen.safeArea;
            if (safe == _lastSafeArea) return;
            _lastSafeArea = safe;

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
        }

        private void BuildTouchCanvas()
        {
            GameObject canvasGo = new GameObject("TouchControls_SafeArea_Canvas");
            canvasGo.transform.SetParent(transform, false);

            _canvas = canvasGo.AddComponent<Canvas>();
            _canvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _canvas.sortingOrder = 50;

            CanvasScaler scaler = canvasGo.AddComponent<CanvasScaler>();
            scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            scaler.referenceResolution = new Vector2(1179f, 544f); // Ratio paysage iPhone 16e
            scaler.matchWidthOrHeight = 0.5f;

            // Conteneur Safe Area (evite l'encoche / Dynamic Island et la barre Home iPhone 16e)
            GameObject safeGo = new GameObject("SafeAreaRoot");
            safeGo.transform.SetParent(canvasGo.transform, false);
            _safeAreaRoot = safeGo.AddComponent<RectTransform>();
            _safeAreaRoot.anchorMin = Vector2.zero;
            _safeAreaRoot.anchorMax = Vector2.one;
            _safeAreaRoot.offsetMin = Vector2.zero;
            _safeAreaRoot.offsetMax = Vector2.zero;

            Sprite circle = GetCircleSprite();

            // 1. Stick virtuel gauche (bas gauche dans la Safe Area)
            GameObject stickBase = new GameObject("VirtualStick_Base");
            stickBase.transform.SetParent(_safeAreaRoot, false);
            _stickBaseRect = stickBase.AddComponent<RectTransform>();
            _stickBaseRect.anchorMin = new Vector2(0f, 0f);
            _stickBaseRect.anchorMax = new Vector2(0f, 0f);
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

            // 2. Boutons contextuels minimalistes en bas a droite (Safe Area)
            (_btnPrimaryRect, _btnPrimaryLabel) = CreateContextualButton(
                "Btn_ContextPrimary", "ATTRAPER", new Vector2(-95f, 92f), new Vector2(126f, 64f),
                new Color(0.94f, 0.66f, 0.08f, 0.84f), new Color(0.12f, 0.08f, 0.04f, 1f));

            (_btnUseToolRect, _btnUseToolLabel) = CreateContextualButton(
                "Btn_ContextUseTool", "UTILISER", new Vector2(-95f, 170f), new Vector2(126f, 64f),
                new Color(0.22f, 0.68f, 0.36f, 0.86f), Color.white);

            (_btnRotateRect, _) = CreateContextualButton(
                "Btn_ContextRotate45", "PIVOTER 45°", new Vector2(-238f, 92f), new Vector2(130f, 58f),
                new Color(0.22f, 0.25f, 0.30f, 0.82f), Color.white);

            (_btnCycleToolRect, _) = CreateContextualButton(
                "Btn_CycleTool", "OUTIL ↻", new Vector2(-238f, 92f), new Vector2(114f, 52f),
                new Color(0.20f, 0.15f, 0.11f, 0.72f), new Color(0.97f, 0.90f, 0.75f, 1f));

            // Bouton discret retour menu en haut a droite (Safe Area)
            (_btnMenuRect, _) = CreateContextualButton(
                "Btn_ReturnMenu", "MENU", new Vector2(-64f, -40f), new Vector2(88f, 40f),
                new Color(0.16f, 0.11f, 0.08f, 0.65f), new Color(0.97f, 0.90f, 0.75f, 1f),
                anchorTopRight: true);

            ApplySafeAreaIfNeeded();
        }

        private (RectTransform rect, Text label) CreateContextualButton(
            string name, string text, Vector2 anchoredPos, Vector2 size,
            Color bgColor, Color textColor, bool anchorTopRight = false)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(_safeAreaRoot, false);

            RectTransform rt = go.AddComponent<RectTransform>();
            Vector2 anchor = anchorTopRight ? new Vector2(1f, 1f) : new Vector2(1f, 0f);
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
            label.fontSize = 19;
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

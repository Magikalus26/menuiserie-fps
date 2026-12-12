using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Couche de fermeture tactile 100 % fiable pour iPhone 16e (Vertical, Horizontal et Auto) :
    /// - Affiche au premier plan (sortingOrder = 500, au-dessus de tous les autres calques UI) dans
    ///   la Safe Area superieure droite un gros bouton rouge/dore "FERMER LE LIVRE [X]" (>= 64x64 px).
    /// - Permet egalement de fermer le Quest Book en tapant sur les bords exterieurs autour du livre.
    /// - Zero cout CPU/UI quand le Quest Book est ferme (GameObject du Canvas desactive).
    /// </summary>
    public class QuestBookSystem : MonoBehaviour
    {
        public static QuestBookSystem Instance { get; private set; }

        public DiegeticQuestBook questBook;
        public OrientationManager orientationManager;

        private Canvas _overlayCanvas;
        private CanvasScaler _scaler;
        private RectTransform _safeAreaRoot;
        private RectTransform _btnCloseRect;
        private Button _btnClose;

        private Rect _lastSafeArea;
        private int _lastScreenW;
        private int _lastScreenH;
        private bool _lastPortrait;

        public RectTransform CloseButtonRect => _btnCloseRect;
        public bool IsOverlayVisible => _overlayCanvas != null && _overlayCanvas.gameObject.activeSelf;

        private void Awake()
        {
            Instance = this;
            if (questBook == null) questBook = FindAnyObjectByType<DiegeticQuestBook>();
            if (orientationManager == null) orientationManager = FindAnyObjectByType<OrientationManager>();
            BuildCloseOverlayCanvas();
            SetOverlayVisible(false);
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

        private void HandleOrientationChanged(bool _)
        {
            if (IsOverlayVisible) ApplySafeArea(force: true);
        }

        public void SetOverlayVisible(bool visible)
        {
            if (_overlayCanvas == null) return;
            if (_overlayCanvas.gameObject.activeSelf != visible)
            {
                _overlayCanvas.gameObject.SetActive(visible);
                if (visible) ApplySafeArea(force: true);
            }
        }

        /// <summary>
        /// Teste si un clic/tap ecran tombe sur le gros bouton "FERMER LE LIVRE [X]".
        /// Appele en priorite absolue avant tout hit-test des pages du livre.
        /// </summary>
        public bool IsPointOnCloseButton(Vector2 screenPos)
        {
            if (!IsOverlayVisible || _btnCloseRect == null) return false;
            return RectTransformUtility.RectangleContainsScreenPoint(_btnCloseRect, screenPos, null);
        }

        private void Update()
        {
            if (questBook == null) questBook = DiegeticQuestBook.Instance;
            bool open = questBook != null && questBook.IsOpen;
            SetOverlayVisible(open);
            if (!open) return;

            ApplySafeArea(force: false);
        }

        private void OnCloseButtonClicked()
        {
            if (questBook == null) questBook = DiegeticQuestBook.Instance;
            questBook?.CloseBook();
        }

        private void ApplySafeArea(bool force)
        {
            if (_safeAreaRoot == null || Screen.width <= 0 || Screen.height <= 0) return;

            bool isPortrait = orientationManager != null
                ? orientationManager.IsPortrait
                : Screen.height > Screen.width;
            Rect safe = Screen.safeArea;

            if (!force && safe == _lastSafeArea && Screen.width == _lastScreenW
                && Screen.height == _lastScreenH && isPortrait == _lastPortrait)
            {
                return;
            }

            _lastSafeArea = safe;
            _lastScreenW = Screen.width;
            _lastScreenH = Screen.height;
            _lastPortrait = isPortrait;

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

            // Taille garantie >= 64x64 px physiques sur iPhone 16e dans tous les modes (Vertical, Horizontal, Auto)
            if (_btnCloseRect != null)
            {
                _btnCloseRect.sizeDelta = isPortrait
                    ? new Vector2(228f, 70f)
                    : new Vector2(236f, 68f);
                _btnCloseRect.anchoredPosition = isPortrait
                    ? new Vector2(-126f, -48f)
                    : new Vector2(-132f, -46f);
            }
        }

        private void BuildCloseOverlayCanvas()
        {
            GameObject go = new GameObject("QuestBook_TopCloseOverlay_Canvas");
            go.transform.SetParent(transform, false);

            _overlayCanvas = go.AddComponent<Canvas>();
            _overlayCanvas.renderMode = RenderMode.ScreenSpaceOverlay;
            _overlayCanvas.sortingOrder = 500; // Toujours au-dessus de tous les autres calques UI !

            _scaler = go.AddComponent<CanvasScaler>();
            _scaler.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            _scaler.referenceResolution = new Vector2(1179f, 544f);
            _scaler.matchWidthOrHeight = 0.5f;

            go.AddComponent<GraphicRaycaster>();

            GameObject safeGo = new GameObject("SafeAreaRoot");
            safeGo.transform.SetParent(go.transform, false);
            _safeAreaRoot = safeGo.AddComponent<RectTransform>();
            _safeAreaRoot.anchorMin = Vector2.zero;
            _safeAreaRoot.anchorMax = Vector2.one;
            _safeAreaRoot.offsetMin = Vector2.zero;
            _safeAreaRoot.offsetMax = Vector2.zero;

            // Bordure doree + fond rouge contraste "FERMER LE LIVRE [X]" en haut a droite dans la Safe Area
            GameObject btnGo = new GameObject("Btn_FermerLeLivre_SafeArea");
            btnGo.transform.SetParent(_safeAreaRoot, false);
            _btnCloseRect = btnGo.AddComponent<RectTransform>();
            _btnCloseRect.anchorMin = new Vector2(1f, 1f);
            _btnCloseRect.anchorMax = new Vector2(1f, 1f);
            _btnCloseRect.pivot = new Vector2(0.5f, 0.5f);
            _btnCloseRect.sizeDelta = new Vector2(236f, 68f);
            _btnCloseRect.anchoredPosition = new Vector2(-132f, -46f);

            Image borderImg = btnGo.AddComponent<Image>();
            borderImg.color = new Color(0.95f, 0.76f, 0.22f, 1f); // Lisere dore visible

            GameObject innerGo = new GameObject("InnerRedBg");
            innerGo.transform.SetParent(btnGo.transform, false);
            RectTransform innerRt = innerGo.AddComponent<RectTransform>();
            innerRt.anchorMin = Vector2.zero;
            innerRt.anchorMax = Vector2.one;
            innerRt.offsetMin = new Vector2(4f, 4f);
            innerRt.offsetMax = new Vector2(-4f, -4f);
            Image innerImg = innerGo.AddComponent<Image>();
            innerImg.color = new Color(0.76f, 0.14f, 0.14f, 0.98f);
            innerImg.raycastTarget = false;

            _btnClose = btnGo.AddComponent<Button>();
            _btnClose.targetGraphic = borderImg;
            _btnClose.onClick.AddListener(OnCloseButtonClicked);

            GameObject txtGo = new GameObject("Label");
            txtGo.transform.SetParent(innerGo.transform, false);
            RectTransform trt = txtGo.AddComponent<RectTransform>();
            trt.anchorMin = Vector2.zero;
            trt.anchorMax = Vector2.one;
            trt.offsetMin = new Vector2(6f, 2f);
            trt.offsetMax = new Vector2(-6f, -2f);

            Text txt = txtGo.AddComponent<Text>();
            txt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            txt.text = "FERMER LE LIVRE [X]";
            txt.fontSize = 18;
            txt.fontStyle = FontStyle.Bold;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.color = Color.white;
            txt.raycastTarget = false;

            // Petit bandeau d'indice discret en bas de la Safe Area (tap hors livre ferme aussi)
            GameObject hintGo = new GameObject("TapOutsideHint");
            hintGo.transform.SetParent(_safeAreaRoot, false);
            RectTransform hrt = hintGo.AddComponent<RectTransform>();
            hrt.anchorMin = new Vector2(0.5f, 0f);
            hrt.anchorMax = new Vector2(0.5f, 0f);
            hrt.pivot = new Vector2(0.5f, 0.5f);
            hrt.sizeDelta = new Vector2(390f, 34f);
            hrt.anchoredPosition = new Vector2(0f, 26f);
            Image himg = hintGo.AddComponent<Image>();
            himg.color = new Color(0.08f, 0.06f, 0.04f, 0.72f);
            himg.raycastTarget = false;

            GameObject htxtGo = new GameObject("HintTxt");
            htxtGo.transform.SetParent(hintGo.transform, false);
            RectTransform htrt = htxtGo.AddComponent<RectTransform>();
            htrt.anchorMin = Vector2.zero;
            htrt.anchorMax = Vector2.one;
            htrt.offsetMin = Vector2.zero;
            htrt.offsetMax = Vector2.zero;
            Text htxt = htxtGo.AddComponent<Text>();
            htxt.font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            htxt.text = "Tapez en dehors du livre ou sur [X] pour fermer (PC: A / Tab)";
            htxt.fontSize = 13;
            htxt.fontStyle = FontStyle.Bold;
            htxt.alignment = TextAnchor.MiddleCenter;
            htxt.color = new Color(0.96f, 0.88f, 0.65f, 1f);
            htxt.raycastTarget = false;
        }
    }
}

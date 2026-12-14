using UnityEngine;
using UnityEngine.EventSystems;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Interface mobile contextuelle iPhone 16e pour la menuiserie facon Made by Hand (MobileWoodworkingHUD) :
    /// - Zero surcharge a l'ecran : affiche UNIQUEMENT les boutons utiles a l'etat courant, dans la Safe Area
    ///   (modes Vertical, Horizontal et Auto).
    /// - 1) ActionBtn (bas droite, >= 76x76 px) : libelle mis a jour en direct selon la cible
    ///      (PRENDRE, POSER PLAN, POSER BOIS, FACONNER, COLLER, VISSER, OUVRIR, POSER).
    /// - 2) DropBtn (LACHER, >= 64x64 px) : visible uniquement quand un objet ou outil est en main.
    /// - 3) RotateBtn (PIVOTER 90 deg, >= 64x64 px) : visible uniquement quand une piece de bois est tenue
    ///      pres de Atelier_Table_Montage_Etabli.
    /// - 4) ExitZoomBtn (QUITTER [A], haut droite, rouge, >= 68x68 px) : visible uniquement en vue zoomee
    ///      Machine/Etabli ou dans le Quest Book.
    /// - 5) CutHoldBtn (COUPER / ACTIONNER) : visible uniquement en vue zoomee sur tactile iPhone 16e.
    /// - raycastTarget = false sur TOUS les fonds et textes non interactifs -> zero blocage tactile!
    /// </summary>
    public class MobileWoodworkingHUD : MonoBehaviour
    {
        public static MobileWoodworkingHUD Instance { get; private set; }

        public FPSInteractionController fpsController;
        public float rotateNearTableDistance = 3.85f;

        /// <summary>Permet d'activer l'affichage tactile lors des tests automatises ou sur appareil tactile.</summary>
        public bool ForceShowTouchButtonsForTest { get; set; }

        public bool IsCutButtonHeld { get; private set; }
        public bool IsWorkButtonHeld { get; private set; }
        public bool IsActionBtnVisible => _actionBtnGo != null && _actionBtnGo.activeSelf;
        public string ActionBtnLabel => _actionBtnText != null ? _actionBtnText.text : "";
        public bool IsDropBtnVisible => _dropBtnGo != null && _dropBtnGo.activeSelf;
        public bool IsRotateBtnVisible => _rotateBtnGo != null && _rotateBtnGo.activeSelf;
        public bool IsWorkBtnVisible => _workBtnGo != null && _workBtnGo.activeSelf;
        public bool IsExitZoomBtnVisible => _exitZoomBtnGo != null && _exitZoomBtnGo.activeSelf;
        public bool IsCutHoldBtnVisible => _cutHoldBtnGo != null && _cutHoldBtnGo.activeSelf;

        private GameObject _canvasGo;
        private RectTransform _safeAreaRt;
        private Font _font;

        private GameObject _actionBtnGo;
        private Image _actionBtnBg;
        private Text _actionBtnText;

        private GameObject _dropBtnGo;
        private Text _dropBtnText;

        private GameObject _rotateBtnGo;
        private GameObject _workBtnGo;

        private GameObject _exitZoomBtnGo;
        private Text _exitZoomBtnText;

        private GameObject _cutHoldBtnGo;

        private Rect _lastSafeArea;
        private int _lastW, _lastH;

        private void Awake()
        {
            Instance = this;
            if (fpsController == null) fpsController = FindAnyObjectByType<FPSInteractionController>();
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildSafeAreaCanvas();
            RefreshContextualButtonsNow();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void Update()
        {
            ApplySafeAreaIfChanged();
            RefreshContextualButtonsNow();
        }

        public void RefreshContextualButtonsNow()
        {
            if (_canvasGo == null) return;
            if (fpsController == null) fpsController = FindAnyObjectByType<FPSInteractionController>();

            PlayerInteractionStateMachine sm = PlayerInteractionStateMachine.Instance;
            PlayerInteractionState state = sm != null ? sm.CurrentState : PlayerInteractionState.FreeFPS;

            bool isTouch = ForceShowTouchButtonsForTest || (fpsController != null && fpsController.TouchModeActive) || Application.isMobilePlatform;
            bool questBookOpen = DiegeticQuestBook.Instance != null && DiegeticQuestBook.Instance.IsOpen;

            // 1. ExitZoomBtn (QUITTER [A], haut droite rouge Safe Area) :
            //    TOUJOURS visible en WorkstationZoom (PC + iPhone 16e) et en Quest Book tactile!
            bool showExit = (state == PlayerInteractionState.WorkstationZoom)
                         || (questBookOpen && isTouch);
            SetActiveSafe(_exitZoomBtnGo, showExit);
            if (showExit && _exitZoomBtnText != null)
                _exitZoomBtnText.text = state == PlayerInteractionState.WorkstationZoom ? "QUITTER [A]" : "QUITTER [X]";

            // 2. CutHoldBtn (COUPER / ACTIONNER) : visible uniquement en vue zoomee sur tactile iPhone 16e
            bool showCutHold = state == PlayerInteractionState.WorkstationZoom && isTouch;
            SetActiveSafe(_cutHoldBtnGo, showCutHold);
            if (!showCutHold) IsCutButtonHeld = false;

            // 3. Boutons FreeFPS (ActionBtn, DropBtn, RotateBtn) : strictement masques hors FreeFPS ou hors mode tactile!
            bool allowFreeTouch = state == PlayerInteractionState.FreeFPS
                               && fpsController != null
                               && fpsController.GameplayEnabled
                               && isTouch;

            if (!allowFreeTouch)
            {
                SetActiveSafe(_actionBtnGo, false);
                SetActiveSafe(_dropBtnGo, false);
                SetActiveSafe(_rotateBtnGo, false);
                SetActiveSafe(_workBtnGo, false);
                IsWorkButtonHeld = false;
                return;
            }

            InteractionContextInfo ctx = fpsController.CurrentContext;

            // 3a. ActionBtn contextuel (bas droite, 82x82 px)
            string verb = ResolveContextVerb(fpsController, ctx, out Color btnColor);
            bool showAction = !string.IsNullOrEmpty(verb);
            SetActiveSafe(_actionBtnGo, showAction);
            if (showAction)
            {
                if (_actionBtnText != null) _actionBtnText.text = verb;
                if (_actionBtnBg != null) _actionBtnBg.color = btnColor;
            }

            // 3b. DropBtn (LACHER, 68x68 px) : visible uniquement si un objet/outil/carte/chariot est en main!
            bool showDrop = fpsController.HasAnythingInHand;
            SetActiveSafe(_dropBtnGo, showDrop);
            if (showDrop && _dropBtnText != null)
                _dropBtnText.text = fpsController.PushedCart != null ? "GARER" : "LÂCHER";

            // 3c. RotateBtn (PIVOTER 90°, 68x68 px) : visible pres de la Table de Montage avec bois en main
            //     OU devant Atelier_Etabli_Faconnage_Manuel quand une planche est posee dessus (pivot multi-axes X/Y/Z)!
            bool showRotate = false;
            if (ctx.IsHoldingWood && fpsController.HeldObject != null && ProgressiveFurnitureBuilder.Instance != null)
            {
                float dist = Vector3.Distance(fpsController.HeldObject.transform.position, ProgressiveFurnitureBuilder.Instance.transform.position);
                showRotate = dist <= rotateNearTableDistance;
            }
            else if (!ctx.IsHoldingWood && ManualCraftingBench.Instance != null
                     && ManualCraftingBench.Instance.GetActiveWoodOnBench() != null
                     && Vector3.Distance(fpsController.transform.position, ManualCraftingBench.Instance.transform.position) <= 3.05f)
            {
                showRotate = true;
            }
            SetActiveSafe(_rotateBtnGo, showRotate);

            // 3d. WorkBtn (TRAVAILLER, >= 76x76 px, orange/dore) : visible quand le joueur tient un outil face a un etabli!
            bool showWork = fpsController.IsFacingWorkbenchWithTool();
            SetActiveSafe(_workBtnGo, showWork);
            if (showRotate && showWork && _rotateBtnGo != null)
            {
                // Decale proprement PIVOTER a gauche de TRAVAILLER pour zero chevauchement tactile sur iPhone 16e!
                _rotateBtnGo.GetComponent<RectTransform>().anchoredPosition = new Vector2(-152f, 120f);
            }
            else if (showRotate && _rotateBtnGo != null)
            {
                _rotateBtnGo.GetComponent<RectTransform>().anchoredPosition = new Vector2(-24f, 120f);
            }
            if (!showWork) IsWorkButtonHeld = false;
        }

        /// <summary>
        /// Traduit la cible sous le viseur en un verbe court et sans ambiguite pour iPhone 16e :
        /// PRENDRE, POSER PLAN, POSER BOIS, FACONNER, COLLER, VISSER, OUVRIR, POSER.
        /// </summary>
        public static string ResolveContextVerb(FPSInteractionController fps, InteractionContextInfo ctx, out Color color)
        {
            color = new Color(0.94f, 0.66f, 0.10f, 0.94f); // Or artisan par defaut
            if (fps == null) return "";

            string raw = string.IsNullOrEmpty(ctx.PrimaryActionLabel) ? "" : ctx.PrimaryActionLabel.ToUpperInvariant();
            if (raw.StartsWith("MAINS PLEINES")) return "";

            // Priorite 1 : Fixation sur Table de Montage (COLLER / VISSER)
            if (raw.Contains("FIXER ETAPE") || raw.Contains("APPLIQUER COLLE"))
            {
                WorkshopToolType t = fps.EquippedTool != null ? fps.EquippedTool.toolType : WorkshopToolType.None;
                color = new Color(0.16f, 0.78f, 0.36f, 0.96f);
                return t == WorkshopToolType.Colle ? "COLLER" : "VISSER";
            }

            // Priorite 2 : Zoom coupe guidee Made by Hand
            if (raw.Contains("FACONNER") || raw.Contains("COUPE GUIDEE") || raw.Contains("SCIER") || raw.Contains("RABOTER") || raw.Contains("SCULPTER"))
            {
                color = new Color(0.14f, 0.74f, 0.42f, 0.96f);
                return "FAÇONNER";
            }

            // Priorite 3 : Pose du plan sur le pupitre
            if (raw.Contains("POSER PLAN"))
            {
                color = new Color(0.18f, 0.62f, 0.92f, 0.96f);
                return "POSER PLAN";
            }

            // Priorite 4 : Pose du bois sur etabli / machine / surface de contact verte
            if (raw.Contains("SURFACE VERTE") || raw.Contains("POSER BOIS") || raw.Contains("SUR L'ETABLI")
                || (ctx.IsHoldingWood && (raw.Contains("POSER ") || raw.Contains("BROYER"))))
            {
                color = new Color(0.16f, 0.78f, 0.42f, 0.96f);
                return raw.Contains("BROYER") ? "BROYER" : "POSER BOIS";
            }

            // Priorite 5 : Ouvrir portes / tiroirs / portillon / imprimante
            if (raw.Contains("OUVRIR") || raw.Contains("FERMER") || raw.Contains("IMPRIMER") || raw.Contains("PLAN "))
            {
                color = new Color(0.22f, 0.64f, 0.88f, 0.94f);
                return raw.Contains("IMPRIMER") ? "IMPRIMER" : "OUVRIR";
            }

            // Priorite 6 : Prendre un outil / bois / plan / produit
            if (!ctx.IsHoldingObject && (raw.Contains("PRENDRE") || raw.Contains("ATTRAPER") || raw.Contains("REPRENDRE") || raw.Contains("RETIRER")))
            {
                color = new Color(0.94f, 0.68f, 0.10f, 0.94f);
                return "PRENDRE";
            }

            // Priorite 7 : Utiliser outil ou autre interaction contextuelle
            if (ctx.CanGrabOrInteract)
            {
                if (raw.Contains("TRACER")) { color = new Color(0.88f, 0.22f, 0.18f, 0.95f); return "TRACER"; }
                if (raw.Contains("ANNULER")) { color = new Color(0.82f, 0.24f, 0.16f, 0.95f); return "ANNULER"; }
                if (raw.Contains("MODE ")) { color = new Color(0.22f, 0.66f, 0.88f, 0.94f); return "CHANGER"; }
                if (ctx.IsHoldingObject)
                {
                    color = new Color(0.84f, 0.44f, 0.14f, 0.92f);
                    return "POSER";
                }
                return "UTILISER";
            }

            return "";
        }

        /// <summary>
        /// Indique si une coordonnee tactile ecran touche l'un des boutons actifs du HUD
        /// (empeche le camera look drag de se declencher quand on appuie sur un bouton sur iPhone 16e).
        /// </summary>
        public bool IsScreenPointOverAnyActiveButton(Vector2 screenPos)
        {
            return IsHit(_actionBtnGo, screenPos)
                || IsHit(_dropBtnGo, screenPos)
                || IsHit(_rotateBtnGo, screenPos)
                || IsHit(_workBtnGo, screenPos)
                || IsHit(_exitZoomBtnGo, screenPos)
                || IsHit(_cutHoldBtnGo, screenPos);
        }

        private static bool IsHit(GameObject go, Vector2 screenPos)
        {
            if (go == null || !go.activeInHierarchy) return false;
            RectTransform rt = go.GetComponent<RectTransform>();
            return rt != null && RectTransformUtility.RectangleContainsScreenPoint(rt, screenPos, null);
        }

        /// <summary>
        /// Verifie qu'AUCUN element non-interactif du HUD n'a raycastTarget == true (zero blocage tactile!).
        /// </summary>
        public int CountUnexpectedBlockingRaycasts()
        {
            if (_canvasGo == null) return 0;
            int bad = 0;
            Graphic[] graphics = _canvasGo.GetComponentsInChildren<Graphic>(true);
            for (int i = 0; i < graphics.Length; i++)
            {
                Graphic g = graphics[i];
                if (g == null || !g.raycastTarget) continue;
                bool isButtonTarget = g.GetComponent<Button>() != null || g.GetComponent<EventTrigger>() != null;
                if (!isButtonTarget) bad++;
            }
            return bad;
        }

        // Helpers de simulation tactile pour tests automatises
        public void SimulateTapActionBtn() => PlayerInteractionStateMachine.Instance?.TriggerPrimaryAction();
        public void SimulateTapDropBtn() => PlayerInteractionStateMachine.Instance?.TriggerDropAction();
        public void SimulateTapRotateBtn() => PlayerInteractionStateMachine.Instance?.TriggerRotate90Action();
        public void SimulateTapExitZoomBtn() => PlayerInteractionStateMachine.Instance?.TriggerExitZoomOrQuestBook();
        public void SetCutHoldForTest(bool held) => IsCutButtonHeld = held;
        public void SetWorkHoldForTest(bool held) => IsWorkButtonHeld = held;

        private void BuildSafeAreaCanvas()
        {
            _canvasGo = new GameObject("MobileWoodworkingHUD_Canvas");
            _canvasGo.transform.SetParent(transform, false);

            Canvas c = _canvasGo.AddComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 155;

            CanvasScaler cs = _canvasGo.AddComponent<CanvasScaler>();
            cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            cs.referenceResolution = new Vector2(1280f, 720f);
            cs.matchWidthOrHeight = 0.5f;

            _canvasGo.AddComponent<GraphicRaycaster>();

            GameObject safeGo = new GameObject("SafeAreaRoot");
            safeGo.transform.SetParent(_canvasGo.transform, false);
            _safeAreaRt = safeGo.AddComponent<RectTransform>();
            _safeAreaRt.anchorMin = Vector2.zero;
            _safeAreaRt.anchorMax = Vector2.one;
            _safeAreaRt.offsetMin = Vector2.zero;
            _safeAreaRt.offsetMax = Vector2.zero;

            // 1. ActionBtn (bas droite, 96x84 px >= 76x76 px)
            _actionBtnGo = CreateHudButton(
                safeGo.transform, "ActionBtn",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-24f, 24f), new Vector2(116f, 84f),
                new Color(0.94f, 0.68f, 0.10f, 0.94f), new Color(1f, 0.96f, 0.80f, 1f),
                "PRENDRE", 18, out _actionBtnBg, out _actionBtnText,
                () => PlayerInteractionStateMachine.Instance?.TriggerPrimaryAction());

            // 2. DropBtn (LACHER, a gauche d'ActionBtn, 86x68 px >= 64x64 px)
            _dropBtnGo = CreateHudButton(
                safeGo.transform, "DropBtn",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-152f, 24f), new Vector2(92f, 68f),
                new Color(0.68f, 0.28f, 0.16f, 0.92f), new Color(1f, 0.86f, 0.72f, 1f),
                "LÂCHER", 16, out _, out _dropBtnText,
                () => PlayerInteractionStateMachine.Instance?.TriggerDropAction());

            // 3. RotateBtn (PIVOTER 90°, au-dessus d'ActionBtn, 116x68 px >= 64x64 px)
            _rotateBtnGo = CreateHudButton(
                safeGo.transform, "RotateBtn",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-24f, 120f), new Vector2(116f, 68f),
                new Color(0.18f, 0.56f, 0.86f, 0.94f), new Color(0.86f, 0.96f, 1f, 1f),
                "PIVOTER 90°", 15, out _, out _,
                () => PlayerInteractionStateMachine.Instance?.TriggerRotate90Action());

            // 3b. WorkBtn (TRAVAILLER, orange/dore bien distinct, >= 76x76 px, juste au-dessus d'ActionBtn)
            _workBtnGo = CreateHoldButton(
                safeGo.transform, "WorkBtn",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-24f, 120f), new Vector2(126f, 82f),
                new Color(0.96f, 0.46f, 0.06f, 0.96f), new Color(1f, 0.90f, 0.36f, 1f),
                "TRAVAILLER", 17, isWorkBtn: true);

            // 4. ExitZoomBtn (QUITTER [A], haut droite rouge Safe Area, 196x68 px >= 68x68 px)
            _exitZoomBtnGo = CreateHudButton(
                safeGo.transform, "ExitZoomBtn",
                new Vector2(1f, 1f), new Vector2(1f, 1f), new Vector2(1f, 1f),
                new Vector2(-18f, -18f), new Vector2(196f, 68f),
                new Color(0.82f, 0.14f, 0.12f, 0.96f), new Color(1f, 0.82f, 0.24f, 1f),
                "QUITTER [A]", 20, out _, out _exitZoomBtnText,
                () => PlayerInteractionStateMachine.Instance?.TriggerExitZoomOrQuestBook());

            // 5. CutHoldBtn (COUPER / ACTIONNER, bas droite en vue zoom tactile, 210x74 px)
            _cutHoldBtnGo = CreateHoldButton(
                safeGo.transform, "CutHoldBtn",
                new Vector2(1f, 0f), new Vector2(1f, 0f), new Vector2(1f, 0f),
                new Vector2(-24f, 24f), new Vector2(210f, 74f),
                new Color(0.14f, 0.78f, 0.36f, 0.95f), new Color(0.90f, 1f, 0.90f, 1f),
                "COUPER / ACTIONNER", 17);
        }

        private GameObject CreateHudButton(
            Transform parent, string name,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
            Vector2 pos, Vector2 size,
            Color bgCol, Color outlineCol, string label, int fontSize,
            out Image bgImg, out Text txt, UnityEngine.Events.UnityAction onClick)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            bgImg = go.AddComponent<Image>();
            bgImg.color = bgCol;
            bgImg.raycastTarget = true; // Seul le bouton interactif recoit le raycast!

            Outline ol = go.AddComponent<Outline>();
            ol.effectColor = outlineCol;
            ol.effectDistance = new Vector2(2.5f, -2.5f);

            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = bgImg;
            btn.onClick.AddListener(onClick);

            txt = AddNonBlockingText(go.transform, label, fontSize);
            go.SetActive(false);
            return go;
        }

        private GameObject CreateHoldButton(
            Transform parent, string name,
            Vector2 anchorMin, Vector2 anchorMax, Vector2 pivot,
            Vector2 pos, Vector2 size,
            Color bgCol, Color outlineCol, string label, int fontSize, bool isWorkBtn = false)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = anchorMin;
            rt.anchorMax = anchorMax;
            rt.pivot = pivot;
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;

            Image bgImg = go.AddComponent<Image>();
            bgImg.color = bgCol;
            bgImg.raycastTarget = true;

            Outline ol = go.AddComponent<Outline>();
            ol.effectColor = outlineCol;
            ol.effectDistance = new Vector2(2.5f, -2.5f);

            EventTrigger et = go.AddComponent<EventTrigger>();
            var down = new EventTrigger.Entry { eventID = EventTriggerType.PointerDown };
            down.callback.AddListener(_ =>
            {
                if (isWorkBtn)
                {
                    IsWorkButtonHeld = true;
                    // Declenche aussitot une frappe/passee immediate meme sur un tap rapide du doigt sur iPhone 16e!
                    PlayerInteractionStateMachine.Instance?.TriggerWorkToolStep(justPressed: true, dt: 0.016f);
                }
                else
                {
                    IsCutButtonHeld = true;
                }
            });
            et.triggers.Add(down);

            var up = new EventTrigger.Entry { eventID = EventTriggerType.PointerUp };
            up.callback.AddListener(_ => { if (isWorkBtn) IsWorkButtonHeld = false; else IsCutButtonHeld = false; });
            et.triggers.Add(up);

            var exit = new EventTrigger.Entry { eventID = EventTriggerType.PointerExit };
            exit.callback.AddListener(_ => { if (isWorkBtn) IsWorkButtonHeld = false; else IsCutButtonHeld = false; });
            et.triggers.Add(exit);

            AddNonBlockingText(go.transform, label, fontSize);
            go.SetActive(false);
            return go;
        }

        private Text AddNonBlockingText(Transform parent, string content, int fontSize)
        {
            GameObject tGo = new GameObject("Label");
            tGo.transform.SetParent(parent, false);
            RectTransform rt = tGo.AddComponent<RectTransform>();
            rt.anchorMin = Vector2.zero;
            rt.anchorMax = Vector2.one;
            rt.offsetMin = new Vector2(4f, 4f);
            rt.offsetMax = new Vector2(-4f, -4f);

            Text t = tGo.AddComponent<Text>();
            t.font = _font;
            t.text = content;
            t.fontSize = fontSize;
            t.fontStyle = FontStyle.Bold;
            t.color = Color.white;
            t.alignment = TextAnchor.MiddleCenter;
            t.raycastTarget = false; // Jamais de raycast bloquant sur un label!
            return t;
        }

        private void ApplySafeAreaIfChanged()
        {
            if (_safeAreaRt == null || Screen.width <= 0 || Screen.height <= 0) return;
            Rect sa = Screen.safeArea;
            if (sa == _lastSafeArea && Screen.width == _lastW && Screen.height == _lastH) return;
            _lastSafeArea = sa;
            _lastW = Screen.width;
            _lastH = Screen.height;

            _safeAreaRt.anchorMin = new Vector2(sa.x / Screen.width, sa.y / Screen.height);
            _safeAreaRt.anchorMax = new Vector2((sa.x + sa.width) / Screen.width, (sa.y + sa.height) / Screen.height);
        }

        private static void SetActiveSafe(GameObject go, bool active)
        {
            if (go != null && go.activeSelf != active)
                go.SetActive(active);
        }
    }
}

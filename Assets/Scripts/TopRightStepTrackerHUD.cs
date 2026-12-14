using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Panneau compact de suivi d'etape du meuble en haut a droite de l'ecran (TopRightStepTrackerHUD) :
    /// - Emplacement ergonomique Safe Area iPhone 16e (modes Vertical, Horizontal & Auto) + PC,
    ///   place juste sous les boutons LIVRE et OPTIONS (sans jamais chevaucher ni l'encoche ni les boutons tactiles).
    /// - raycastTarget = false partout -> ZERO interception tactile.
    /// - Optimisation 60 FPS iPhone 16e : ne met a jour les textes QUE lors d'un changement d'etape,
    ///   d'outil tenu ou d'etat de piece (signature entiere zero-GC -> 0 allocation par frame!).
    /// </summary>
    public class TopRightStepTrackerHUD : MonoBehaviour
    {
        public static TopRightStepTrackerHUD Instance { get; private set; }

        public bool IsPanelVisible => _panelGo != null && _panelGo.activeSelf;
        public int ActivePhaseNumber { get; private set; } // 0 = aucun plan, 1 = Decoupe, 2 = Taillage, 3 = Collage & Assemblage
        public string HeaderText => _headerTxt != null ? _headerTxt.text : "";
        public string ActionText => _actionTxt != null ? _actionTxt.text : "";
        public string ToolLineText => _toolTxt != null ? _toolTxt.text : "";
        public int TotalTextRebuilds { get; private set; }

        private FPSInteractionController _fps;
        private DiegeticMainMenu _mainMenu;
        private TraficVehicleController _trafic;
        private GameObject _canvasGo;
        private RectTransform _safeAreaRt;
        private GameObject _panelGo;
        private RectTransform _panelRt;
        private Image _accentBarImg;
        private Text _headerTxt;
        private Text _actionTxt;
        private Text _toolTxt;
        private Font _font;

        private Rect _lastSafeArea;
        private int _lastScreenW;
        private int _lastScreenH;
        private bool _isPortrait;

        // Signature d'etat zero-GC (entiers uniquement) pour ne jamais reconstruire de string inutilement!
        private int _lastStateHash = int.MinValue;
        private bool _lastVisible = true;

        private void Awake()
        {
            Instance = this;
            _fps = GetComponent<FPSInteractionController>() ?? FindAnyObjectByType<FPSInteractionController>();
            _mainMenu = FindAnyObjectByType<DiegeticMainMenu>();
            _trafic = FindAnyObjectByType<TraficVehicleController>();
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildSafeAreaPanel();
            RefreshNow(force: true);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (_canvasGo != null) Destroy(_canvasGo);
        }

        private void Update()
        {
            ApplySafeAreaAndOrientationIfChanged();
            RefreshNow(force: false);
        }

        /// <summary>
        /// Evalue la signature d'etat courante (0 allocation) et ne met a jour l'encart
        /// que si l'etape, la phase, l'outil tenu ou l'etat d'une piece a change!
        /// </summary>
        public void RefreshNow(bool force = false)
        {
            if (_panelGo == null) return;
            if (_fps == null) _fps = FindAnyObjectByType<FPSInteractionController>();

            // Masque proprement pendant le menu principal, le Quest Book, le zoom machine ou la conduite camion
            bool menuOpen = _mainMenu != null && _mainMenu.gameObject.activeInHierarchy;
            bool bookOpen = DiegeticQuestBook.Instance != null && DiegeticQuestBook.Instance.IsOpen;
            bool zoomOpen = WorkstationCameraFocus.Instance != null && WorkstationCameraFocus.Instance.IsFocused;
            bool driving = _trafic != null && _trafic.IsDriving;
            bool shouldShow = !menuOpen && !bookOpen && !zoomOpen && !driving;

            if (force || shouldShow != _lastVisible)
            {
                _lastVisible = shouldShow;
                _panelGo.SetActive(shouldShow);
            }
            if (!shouldShow) return;

            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            bool isGuided = prog != null && prog.IsGuidedActive && prog.ActiveBlueprint != null && prog.CurrentStepRequirement.HasValue;
            int bpIdx = isGuided ? prog.ActiveBlueprint.Index : -1;
            int stepIdx = isGuided ? prog.CurrentStepIndex : -1;
            int stepState = isGuided ? (int)prog.CurrentState : 0;
            int craftMethod = isGuided ? (int)prog.CurrentCraftMethod : 0;

            WorkshopToolType heldTool = (_fps != null && _fps.EquippedTool != null)
                ? _fps.EquippedTool.toolType
                : WorkshopToolType.None;

            WoodCraftPiece heldWood = (_fps != null && _fps.HeldObject != null)
                ? _fps.HeldObject.GetComponent<WoodCraftPiece>()
                : null;
            bool holdingCrafted = heldWood != null && heldWood.isCraftedPiece && !heldWood.isWoodScrap;
            bool holdingRawWood = heldWood != null && !heldWood.isCraftedPiece && !heldWood.isWoodScrap;

            ManualCraftingBench bench = ManualCraftingBench.Instance;
            WoodCraftPiece benchWood = bench != null ? bench.GetActiveWoodOnBench() : null;
            WoodCraftPiece readyOnBench = bench != null ? bench.FindExtractedReadyPieceOnBench() : null;
            bool hasReadyOnBench = readyOnBench != null;
            bool hasUncraftedOnBench = benchWood != null && !benchWood.isCraftedPiece;

            VoxelWoodBlock benchVwb = hasUncraftedOnBench ? benchWood.GetComponent<VoxelWoodBlock>() : null;
            int guidePhase = benchVwb != null ? (int)benchVwb.ActiveGuidePhase : 0;
            int greenCount = benchVwb != null ? benchVwb.RemainingPlannedPieceCount : 0;

            // Calcul de la signature entiere (ZERO allocation memoire!)
            int hash = 17;
            hash = hash * 31 + (isGuided ? 1 : 0);
            hash = hash * 31 + bpIdx;
            hash = hash * 31 + stepIdx;
            hash = hash * 31 + stepState;
            hash = hash * 31 + craftMethod;
            hash = hash * 31 + (int)heldTool;
            hash = hash * 31 + (holdingCrafted ? 1 : 0);
            hash = hash * 31 + (holdingRawWood ? 1 : 0);
            hash = hash * 31 + (hasReadyOnBench ? 1 : 0);
            hash = hash * 31 + (hasUncraftedOnBench ? 1 : 0);
            hash = hash * 31 + guidePhase;
            hash = hash * 31 + greenCount;
            hash = hash * 31 + (_isPortrait ? 1 : 0);

            if (!force && hash == _lastStateHash)
                return;

            _lastStateHash = hash;
            TotalTextRebuilds++;

            if (!isGuided)
            {
                ActivePhaseNumber = 0;
                ApplyCompactHeight(isNoPlan: true);
                _accentBarImg.color = new Color(0.76f, 0.64f, 0.42f, 0.90f);
                _headerTxt.color = new Color(0.96f, 0.88f, 0.70f, 0.96f);
                _headerTxt.text = "SUIVI MEUBLE — AUCUN PLAN ACTIF";
                _actionTxt.color = new Color(0.88f, 0.90f, 0.94f, 0.95f);
                _actionTxt.text = "Aucun plan actif — Imprimez un plan et posez-le sur le pupitre";
                _toolTxt.text = "";
                return;
            }

            ApplyCompactHeight(isNoPlan: false);

            FurnitureBlueprintDef bp = prog.ActiveBlueprint;
            FurniturePartRequirement step = prog.CurrentStepRequirement.Value;
            string spName = WoodData.GetDisplayName(step.RequiredSpecies);
            string heldName = GetFrenchToolLabel(heldTool);

            _headerTxt.color = new Color(1.00f, 0.86f, 0.40f, 1f);
            _headerTxt.text = $"Meuble : {bp.DisplayName} — Étape {stepIdx + 1}/{prog.TotalSteps}\n{step.Label} ({spName})";

            // Determine la phase active (1 = Decoupe, 2 = Taillage/Affinage, 3 = Collage & Assemblage)
            if (prog.CurrentState == ProgressiveStepState.AwaitingFastening)
            {
                // Phase 3b : piece deja posee sur la Table de Montage -> Coller / Visser!
                ActivePhaseNumber = 3;
                bool rightTool = heldTool == WorkshopToolType.Colle || heldTool == WorkshopToolType.Visseuse || heldTool == WorkshopToolType.Marteau;
                _accentBarImg.color = new Color(0.18f, 0.92f, 0.42f, 1f);
                _actionTxt.color = new Color(0.45f, 1.00f, 0.62f, 1f);
                _actionTxt.text = "3. Mettre la colle & Assembler — Appliquer Colle à bois ou Visseuse [F / TRAVAILLER] sur la Table de Montage";
                _toolTxt.color = rightTool ? new Color(0.32f, 1.00f, 0.52f, 1f) : new Color(1.00f, 0.82f, 0.45f, 1f);
                _toolTxt.text = rightTool
                    ? $"Outil : Colle à bois / Visseuse  |  En main : {heldName} ✓"
                    : $"Outil : Colle à bois ou Visseuse  |  En main : {heldName}";
            }
            else if (step.Category == CraftPartCategory.PlaqueDeVerre || holdingCrafted || hasReadyOnBench)
            {
                // Phase 3a : piece prete (extraite ou en main) -> Apporter et poser sur le fantome vert de la Table de Montage!
                ActivePhaseNumber = 3;
                _accentBarImg.color = new Color(0.20f, 0.94f, 0.48f, 1f);
                _actionTxt.color = new Color(0.48f, 1.00f, 0.66f, 1f);
                _actionTxt.text = holdingCrafted
                    ? "3. Mettre la colle & Assembler — Poser la pièce [E] sur le fantôme vert (Table de Montage), puis Colle / Visseuse [F]"
                    : "3. Mettre la colle & Assembler — Prendre la pièce verte [E], poser sur la Table de Montage, puis Colle / Visseuse [F]";
                _toolTxt.color = new Color(0.86f, 0.94f, 1.00f, 0.96f);
                _toolTxt.text = "Outil assemblage : Colle à bois ou Visseuse  |  [E] Poser puis [F] Fixer";
            }
            else if (guidePhase == (int)VoxelGuidePhase.PhaseB_RefineThickness
                  || guidePhase == (int)VoxelGuidePhase.PhaseB_TurnCylinder
                  || (!hasUncraftedOnBench && (step.RecommendedMachine == "Raboteuse" || step.RecommendedMachine == "TourABois" || step.RecommendedMachine == "FraiseuseCNC")))
            {
                // Phase 2 : Taillage / Affinage (Rabot / Ciseau / Tour / Ponceuse)
                ActivePhaseNumber = 2;
                bool rightTool = heldTool == WorkshopToolType.RabotBois || heldTool == WorkshopToolType.CiseauBois || heldTool == WorkshopToolType.ScieAMain;
                _accentBarImg.color = new Color(0.24f, 0.84f, 1.00f, 1f);
                _actionTxt.color = new Color(0.56f, 0.94f, 1.00f, 1f);
                string altMachine = step.RecommendedMachine == "TourABois" ? "Tour à bois"
                                  : (step.RecommendedMachine == "FraiseuseCNC" ? "Fraiseuse CNC" : "Ponceuse / Raboteuse");
                _actionTxt.text = hasUncraftedOnBench
                    ? $"2. Tailler / Affiner la pièce — Retirer le rouge sur l'établi [F / TRAVAILLER]"
                    : $"2. Tailler / Affiner la pièce — Poser bois {spName} [E] sur l'établi ou {altMachine}";
                _toolTxt.color = rightTool ? new Color(0.32f, 1.00f, 0.52f, 1f) : new Color(1.00f, 0.86f, 0.48f, 1f);
                _toolTxt.text = rightTool
                    ? $"Outil : Rabot à main / Ciseau (ou {altMachine})  |  En main : {heldName} ✓"
                    : $"Outil : Rabot à main / Ciseau (ou {altMachine})  |  En main : {heldName}";
            }
            else
            {
                // Phase 1 : Decoupe de la planche (Scie egoine ou Scie sur table)
                ActivePhaseNumber = 1;
                bool rightTool = heldTool == WorkshopToolType.ScieAMain || heldTool == WorkshopToolType.RabotBois || heldTool == WorkshopToolType.CiseauBois;
                _accentBarImg.color = new Color(1.00f, 0.56f, 0.16f, 1f);
                _actionTxt.color = new Color(1.00f, 0.92f, 0.72f, 1f);
                string multiHint = greenCount >= 2 ? $" ({greenCount} pièces vertes)" : "";
                _actionTxt.text = hasUncraftedOnBench
                    ? $"1. Couper la planche{multiHint} — Scier chutes & traits rouges sur l'établi [F / TRAVAILLER]"
                    : $"1. Couper la planche — Poser bois {spName} [E] sur l'établi de façonnage (ou Scie sur table)";
                _toolTxt.color = rightTool ? new Color(0.32f, 1.00f, 0.52f, 1f) : new Color(1.00f, 0.84f, 0.45f, 1f);
                _toolTxt.text = rightTool
                    ? $"Outil : Scie égoïne (ou Scie sur table)  |  En main : {heldName} ✓"
                    : $"Outil : Scie égoïne (ou Scie sur table)  |  En main : {heldName}";
            }
        }

        private void BuildSafeAreaPanel()
        {
            _canvasGo = new GameObject("TopRightStepTracker_Canvas");
            DontDestroyOnLoad(_canvasGo);
            Canvas c = _canvasGo.AddComponent<Canvas>();
            c.renderMode = RenderMode.ScreenSpaceOverlay;
            c.sortingOrder = 105; // Sous WorkstationFocus (140) et QuestBook, au-dessus du gameplay

            CanvasScaler cs = _canvasGo.AddComponent<CanvasScaler>();
            cs.uiScaleMode = CanvasScaler.ScaleMode.ScaleWithScreenSize;
            cs.referenceResolution = new Vector2(1280f, 720f);
            cs.matchWidthOrHeight = 0.5f;

            // Aucun GraphicRaycaster necessaire -> panneau purement informatif, 0 interception tactile!
            GameObject safeGo = new GameObject("SafeArea");
            safeGo.transform.SetParent(_canvasGo.transform, false);
            _safeAreaRt = safeGo.AddComponent<RectTransform>();
            _safeAreaRt.anchorMin = Vector2.zero;
            _safeAreaRt.anchorMax = Vector2.one;
            _safeAreaRt.offsetMin = Vector2.zero;
            _safeAreaRt.offsetMax = Vector2.zero;

            _panelGo = new GameObject("StepTrackerPanel");
            _panelGo.transform.SetParent(safeGo.transform, false);
            _panelRt = _panelGo.AddComponent<RectTransform>();
            _panelRt.anchorMin = new Vector2(1f, 1f);
            _panelRt.anchorMax = new Vector2(1f, 1f);
            _panelRt.pivot = new Vector2(1f, 1f);
            _panelRt.anchoredPosition = new Vector2(-14f, -66f); // Juste sous LIVRE (-38 +/-19) et OPTIONS!
            _panelRt.sizeDelta = new Vector2(368f, 146f);

            Image bg = _panelGo.AddComponent<Image>();
            bg.color = new Color(0.06f, 0.08f, 0.12f, 0.88f);
            bg.raycastTarget = false;

            // Barre verticale d'accentuation a gauche du panneau (change de couleur selon la phase 1/2/3)
            GameObject accentGo = new GameObject("PhaseAccentBar");
            accentGo.transform.SetParent(_panelGo.transform, false);
            RectTransform aRt = accentGo.AddComponent<RectTransform>();
            aRt.anchorMin = new Vector2(0f, 0f);
            aRt.anchorMax = new Vector2(0f, 1f);
            aRt.pivot = new Vector2(0f, 0.5f);
            aRt.anchoredPosition = Vector2.zero;
            aRt.sizeDelta = new Vector2(6f, 0f);
            _accentBarImg = accentGo.AddComponent<Image>();
            _accentBarImg.color = new Color(1.00f, 0.56f, 0.16f, 1f);
            _accentBarImg.raycastTarget = false;

            // Fine ligne de bordure doree en haut du panneau (zéro teinte parasite sur le fond sombre!)
            GameObject topLine = new GameObject("TopBorderLine");
            topLine.transform.SetParent(_panelGo.transform, false);
            RectTransform tlRt = topLine.AddComponent<RectTransform>();
            tlRt.anchorMin = new Vector2(0f, 1f);
            tlRt.anchorMax = new Vector2(1f, 1f);
            tlRt.pivot = new Vector2(0.5f, 1f);
            tlRt.anchoredPosition = Vector2.zero;
            tlRt.sizeDelta = new Vector2(0f, 2f);
            Image tlImg = topLine.AddComponent<Image>();
            tlImg.color = new Color(0.95f, 0.78f, 0.34f, 0.90f);
            tlImg.raycastTarget = false;

            _headerTxt = CreateText(_panelGo.transform, "HeaderText", new Vector2(14f, -8f),  new Vector2(-10f, 42f), 15, FontStyle.Bold, new Color(1.00f, 0.88f, 0.42f, 1f));
            _actionTxt = CreateText(_panelGo.transform, "ActionText", new Vector2(14f, -52f), new Vector2(-10f, 52f), 14, FontStyle.Bold, Color.white);
            _toolTxt   = CreateText(_panelGo.transform, "ToolText",   new Vector2(14f, -108f), new Vector2(-10f, 34f), 13, FontStyle.Bold, new Color(0.90f, 0.96f, 1.00f, 1f));

            ApplySafeAreaAndOrientationIfChanged(force: true);
        }

        private Text CreateText(Transform parent, string name, Vector2 offsetTopLeft, Vector2 sizeAndRightMargin, int fontSize, FontStyle style, Color col)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchorMin = new Vector2(0f, 1f);
            rt.anchorMax = new Vector2(1f, 1f);
            rt.pivot = new Vector2(0.5f, 1f);
            rt.offsetMin = new Vector2(offsetTopLeft.x, offsetTopLeft.y - sizeAndRightMargin.y);
            rt.offsetMax = new Vector2(sizeAndRightMargin.x, offsetTopLeft.y);

            Text t = go.AddComponent<Text>();
            t.font = _font;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.color = col;
            t.alignment = TextAnchor.UpperLeft;
            t.horizontalOverflow = HorizontalWrapMode.Wrap;
            t.verticalOverflow = VerticalWrapMode.Truncate;
            t.raycastTarget = false;
            return t;
        }

        private void ApplyCompactHeight(bool isNoPlan)
        {
            if (_panelRt == null) return;
            float w = _isPortrait ? 290f : 368f;
            float h = isNoPlan ? 84f : (_isPortrait ? 156f : 146f);
            _panelRt.sizeDelta = new Vector2(w, h);

            if (_actionTxt != null)
            {
                RectTransform aRt = _actionTxt.rectTransform;
                float topY = isNoPlan ? -32f : -52f;
                float boxH = isNoPlan ? 46f : 54f;
                aRt.offsetMin = new Vector2(14f, topY - boxH);
                aRt.offsetMax = new Vector2(-10f, topY);
            }
            if (_toolTxt != null)
            {
                _toolTxt.gameObject.SetActive(!isNoPlan);
                RectTransform tRt = _toolTxt.rectTransform;
                tRt.offsetMin = new Vector2(14f, -142f);
                tRt.offsetMax = new Vector2(-10f, -108f);
            }
        }

        private void ApplySafeAreaAndOrientationIfChanged(bool force = false)
        {
            if (_safeAreaRt == null || Screen.width <= 0 || Screen.height <= 0) return;
            Rect sa = Screen.safeArea;
            if (!force && sa == _lastSafeArea && Screen.width == _lastScreenW && Screen.height == _lastScreenH)
                return;

            _lastSafeArea = sa;
            _lastScreenW = Screen.width;
            _lastScreenH = Screen.height;
            _isPortrait = Screen.height > Screen.width;

            _safeAreaRt.anchorMin = new Vector2(sa.x / Screen.width, sa.y / Screen.height);
            _safeAreaRt.anchorMax = new Vector2((sa.x + sa.width) / Screen.width, (sa.y + sa.height) / Screen.height);

            if (_panelRt != null)
            {
                _panelRt.anchoredPosition = _isPortrait
                    ? new Vector2(-10f, -64f)
                    : new Vector2(-14f, -66f);
                ApplyCompactHeight(ActivePhaseNumber == 0);
            }
        }

        private static string GetFrenchToolLabel(WorkshopToolType tool)
        {
            switch (tool)
            {
                case WorkshopToolType.ScieAMain:  return "Scie égoïne";
                case WorkshopToolType.RabotBois:  return "Rabot à main";
                case WorkshopToolType.CiseauBois: return "Ciseau à bois";
                case WorkshopToolType.Marteau:    return "Maillet / Marteau";
                case WorkshopToolType.Colle:      return "Colle à bois";
                case WorkshopToolType.Visseuse:   return "Visseuse";
                case WorkshopToolType.Perceuse:   return "Perceuse";
                case WorkshopToolType.Tournevis:  return "Tournevis";
                case WorkshopToolType.Pinceau:    return "Pinceau";
                case WorkshopToolType.Tracage:    return "Crayon / Équerre";
                case WorkshopToolType.SerreJoint: return "Serre-joint";
                default:                          return "Aucun";
            }
        }
    }
}

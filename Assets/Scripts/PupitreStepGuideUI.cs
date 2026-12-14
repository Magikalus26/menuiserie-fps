using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Afficheur diegetique dynamique sur Atelier_Pupitre_Plan (PupitreStepGuideUI) :
    /// - Affiche clairement pour l'etape en cours :
    ///   1) Etape X / Y — Nom exact de la piece
    ///   2) Bois a prendre (Essence + Format — avec rack dore)
    ///   3) Machine / Outil a utiliser : en VERT si installe dans l'atelier, OU BANDEAU D'ALERTE ROUGE
    ///      bien visible si la machine/outil n'est pas encore achete/installe dans l'atelier!
    ///   4) Instruction d'assemblage sur la Table de Montage.
    /// - Optimisation 60 FPS iPhone 16e : 100 % evenementiel (ZERO Update(), ne rafraichit le texte qu'au changement d'etape!).
    /// </summary>
    public class PupitreStepGuideUI : MonoBehaviour
    {
        public static PupitreStepGuideUI Instance { get; private set; }

        public bool IsShowingRedMissingAlert { get; private set; }
        public string LastMissingAlertText { get; private set; } = "";
        public string CurrentStepHeaderText { get; private set; } = "";

        private Font _font;
        private Image _sheetBackdrop;
        private Text _titleText;
        private Text _woodLineText;
        private Text _machineLineText;
        private Text _assemblyLineText;
        private Text _checklistText;
        private GameObject _redAlertBox;
        private Text _redAlertText;

        private void Awake()
        {
            Instance = this;
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildDiegeticSheetCanvas();
            RefreshStepGuide();
        }

        private bool _subscribedCareer;

        private void OnEnable()
        {
            TrySubscribeCareer();
        }

        private void Start()
        {
            TrySubscribeCareer();
            RefreshStepGuide();
        }

        private void TrySubscribeCareer()
        {
            if (!_subscribedCareer && CareerProgressionManager.Instance != null)
            {
                CareerProgressionManager.Instance.OnCareerChanged += RefreshStepGuide;
                _subscribedCareer = true;
            }
        }

        private void OnDisable()
        {
            if (_subscribedCareer && CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged -= RefreshStepGuide;
            _subscribedCareer = false;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Rafraichit l'affichage du pupitre UNIQUEMENT lors d'un changement d'etape, de plan ou d'equipement.
        /// </summary>
        public void RefreshStepGuide()
        {
            if (_titleText == null) return;

            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            PupitreBlueprintSlot slot = PupitreBlueprintSlot.Instance;

            bool hasPlan = (slot != null && slot.HasMountedPlan)
                        || (prog != null && prog.IsGuidedActive);

            if (!hasPlan || prog == null || !prog.IsGuidedActive || !prog.CurrentStepRequirement.HasValue)
            {
                IsShowingRedMissingAlert = false;
                LastMissingAlertText = "";
                CurrentStepHeaderText = "PUPITRE A PLAN — MODE LIBRE TOTAL";

                if (_sheetBackdrop != null) _sheetBackdrop.color = new Color(0.08f, 0.11f, 0.16f, 0.56f);
                if (_redAlertBox != null) _redAlertBox.SetActive(false);

                _titleText.text = CurrentStepHeaderText;
                _woodLineText.text = "Aucun plan pose sur le pupitre.";
                _machineLineText.color = new Color(0.75f, 0.90f, 1.0f);
                _machineLineText.text = "- Imprimez un plan sur le Traceur et posez-le ici [E] pour le guidage etape par etape.";
                _assemblyLineText.text = "- Sans plan, la Table de Montage reste 100 % vide et libre !";
                _checklistText.text = "10 MEUBLES ARTISANAUX DISPONIBLES";
                return;
            }

            FurnitureBlueprintDef def = prog.ActiveBlueprint;
            FurniturePartRequirement step = prog.CurrentStepRequirement.Value;
            CraftMethodMode method = PupitreMethodSelector.Instance != null
                ? PupitreMethodSelector.Instance.CurrentMode
                : CraftMethodMode.MachineAtelier;
            EquipmentCheckResult eqCheck = AtelierEquipmentChecker.CheckStepEquipment(step, prog.CurrentState, method);
            string methodTag = method == CraftMethodMode.OutilsManuels ? "OUTILS MANUELS" : "MACHINE ATELIER";

            string speciesName = WoodData.GetDisplayName(step.RequiredSpecies);
            string formatLabel = GetRecommendedFormatName(step.Category, speciesName);

            if (_sheetBackdrop != null) _sheetBackdrop.color = new Color(0.05f, 0.18f, 0.36f, 0.48f);

            // 1. Etape X / Y — Nom exact de la piece + Methode choisie
            CurrentStepHeaderText = $"ETAPE {prog.CurrentStepIndex + 1}/{prog.TotalSteps} — {step.Label.ToUpperInvariant()} [{methodTag}]";
            _titleText.text = CurrentStepHeaderText;

            // 2. Bois a prendre (essence + format + rappel rack dore)
            _woodLineText.text = $"1) PRENDRE : {formatLabel}  (Rack dore dans l'atelier)";

            // 3. Machine ou Outil a utiliser + Controle de presence (VERT si present, ALERTE ROUGE si manquant!)
            if (prog.CurrentState == ProgressiveStepState.AwaitingFastening)
            {
                IsShowingRedMissingAlert = !eqCheck.IsAvailable;
                LastMissingAlertText = eqCheck.RedAlertMessage;
                if (eqCheck.IsAvailable)
                {
                    if (_redAlertBox != null) _redAlertBox.SetActive(false);
                    _machineLineText.color = new Color(0.28f, 1.0f, 0.52f);
                    _machineLineText.text = $"2) ASSEMBLER AVEC : Colle a bois ou Visseuse (sur l'etabli)";
                }
                else
                {
                    ShowRedAlert(eqCheck.RedAlertMessage);
                }
                _assemblyLineText.text = $"3) FIXATION : Visez la piece posee sur la Table de Montage et appuyez [E] pour visser/coller !";
            }
            else
            {
                if (eqCheck.IsAvailable)
                {
                    IsShowingRedMissingAlert = false;
                    LastMissingAlertText = "";
                    if (_redAlertBox != null) _redAlertBox.SetActive(false);
                    _machineLineText.color = new Color(0.28f, 1.0f, 0.52f);
                    string actionPrefix = method == CraftMethodMode.OutilsManuels
                        ? $"2) OUTIL MANUEL ({eqCheck.DisplayName}) — Suivez les pointilles ROUGES sur le bois !"
                        : $"2) FACONNER SUR : {eqCheck.DisplayName} (halo vert) — Suivez les pointilles ROUGES !";
                    _machineLineText.text = actionPrefix;
                }
                else
                {
                    IsShowingRedMissingAlert = true;
                    LastMissingAlertText = eqCheck.RedAlertMessage;
                    ShowRedAlert(eqCheck.RedAlertMessage);
                }

                _assemblyLineText.text = $"3) ASSEMBLAGE : Posez la piece taillee sur le fantome 3D de la Table [E], puis fixez (Colle/Visseuse [E]).";
            }

            // 4. Checklist compacte des etapes
            var sb = new StringBuilder();
            for (int i = 0; i < def.Parts.Length; i++)
            {
                string mark = i < prog.CurrentStepIndex ? "[OK]" : (i == prog.CurrentStepIndex ? ">>>" : "[  ]");
                sb.Append($"{mark} {i + 1}.{def.Parts[i].Label} ({WoodData.GetDisplayName(def.Parts[i].RequiredSpecies)})");
                if (i < def.Parts.Length - 1) sb.Append(i % 2 == 1 ? "\n" : "   |   ");
            }
            _checklistText.text = sb.ToString();
        }

        /// <summary>
        /// Infobulle diegetique concise affichee quand le joueur regarde le pupitre ou la table de montage.
        /// </summary>
        public string GetDiegeticTooltipSummary()
        {
            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            if (prog == null || !prog.IsGuidedActive || !prog.CurrentStepRequirement.HasValue)
                return "PUPITRE A PLAN (MODE LIBRE — POSEZ UN PLAN [E])";

            FurniturePartRequirement step = prog.CurrentStepRequirement.Value;
            EquipmentCheckResult eq = AtelierEquipmentChecker.CheckStepEquipment(step, prog.CurrentState);
            string sp = WoodData.GetDisplayName(step.RequiredSpecies);

            if (!eq.IsAvailable)
                return $"ALERTE : {eq.DisplayName.ToUpperInvariant()} MANQUANT (ACHETER AU MAGASIN BRICO OU OUTILS A MAIN) | RETIRER PLAN [E]";

            if (prog.CurrentState == ProgressiveStepState.AwaitingFastening)
                return $"ETAPE {prog.CurrentStepIndex + 1}/{prog.TotalSteps} : FIXER {step.Label.ToUpperInvariant()} (COLLE/VISSEUSE) | RETIRER PLAN [E]";

            return $"ETAPE {prog.CurrentStepIndex + 1}/{prog.TotalSteps} : {step.Label.ToUpperInvariant()} ({sp}) -> {eq.DisplayName.ToUpperInvariant()} | RETIRER PLAN [E]";
        }

        private void ShowRedAlert(string message)
        {
            _machineLineText.color = new Color(1.0f, 0.34f, 0.30f);
            _machineLineText.text = "2) EQUIPEMENT MANQUANT DANS L'ATELIER (VOIR ALERTE ROUGE CI-DESSOUS) :";
            if (_redAlertBox != null) _redAlertBox.SetActive(true);
            if (_redAlertText != null) _redAlertText.text = message;
        }

        private static string GetRecommendedFormatName(CraftPartCategory cat, string speciesName)
        {
            switch (cat)
            {
                case CraftPartCategory.PlaqueDeVerre:    return "Plaque de Verre";
                case CraftPartCategory.PoutreOuPied:     return $"Poutre / Tasseau de {speciesName}";
                case CraftPartCategory.PanneauLargeOuCP: return $"Panneau Large de {speciesName}";
                case CraftPartCategory.TraverseOuLatte:  return $"Planche / Traverse de {speciesName}";
                default:                                 return $"Planche de {speciesName}";
            }
        }

        private void BuildDiegeticSheetCanvas()
        {
            // Supprime l'ancien canvas statique de BlueprintGuidanceSystem s'il existe pour eviter tout doublon!
            Transform oldCanvas = transform.Find("Pupitre_Guidage_Canvas");
            if (oldCanvas != null) oldCanvas.gameObject.SetActive(false);

            GameObject canvasGo = new GameObject("Pupitre_Consignes_Canvas");
            canvasGo.transform.SetParent(transform, false);
            canvasGo.transform.localPosition = new Vector3(0f, 1.074f, 0.020f);
            canvasGo.transform.localRotation = Quaternion.Euler(68f, 180f, 0f);

            Canvas c = canvasGo.AddComponent<Canvas>();
            c.renderMode = RenderMode.WorldSpace;
            RectTransform rt = canvasGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(720f, 470f);
            rt.localScale = Vector3.one * 0.00095f;

            _sheetBackdrop = canvasGo.AddComponent<Image>();
            _sheetBackdrop.color = new Color(0.06f, 0.16f, 0.32f, 0.52f);

            _titleText        = CreateText(canvasGo.transform, "StepTitle",    new Vector2(0, 192), new Vector2(680, 56), 26, FontStyle.Bold,   new Color(0.38f, 0.94f, 1.0f));
            _woodLineText     = CreateText(canvasGo.transform, "WoodLine",     new Vector2(0, 134), new Vector2(680, 44), 21, FontStyle.Bold,   new Color(1.0f, 0.88f, 0.42f));
            _machineLineText  = CreateText(canvasGo.transform, "MachineLine",  new Vector2(0,  82), new Vector2(680, 52), 20, FontStyle.Bold,   new Color(0.28f, 1.0f, 0.52f));

            // Bandeau d'alerte ROUGE bien visible lorsqu'une machine ou un outil manque dans l'atelier!
            _redAlertBox = new GameObject("RedMissingAlertBanner");
            _redAlertBox.transform.SetParent(canvasGo.transform, false);
            RectTransform alertRt = _redAlertBox.AddComponent<RectTransform>();
            alertRt.anchoredPosition = new Vector2(0f, 12f);
            alertRt.sizeDelta = new Vector2(684f, 88f);
            Image alertBg = _redAlertBox.AddComponent<Image>();
            alertBg.color = new Color(0.76f, 0.08f, 0.08f, 0.94f);
            _redAlertText = CreateText(_redAlertBox.transform, "AlertText", Vector2.zero, new Vector2(656f, 80f), 19, FontStyle.Bold, Color.white);
            _redAlertBox.SetActive(false);

            _assemblyLineText = CreateText(canvasGo.transform, "AssemblyLine", new Vector2(0, -68), new Vector2(680, 56), 19, FontStyle.Normal, Color.white);
            _checklistText    = CreateText(canvasGo.transform, "Checklist",    new Vector2(0,-164), new Vector2(680, 118),17, FontStyle.Normal, new Color(0.86f, 0.94f, 1.0f));
        }

        private Text CreateText(Transform parent, string name, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color col)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Text txt = go.AddComponent<Text>();
            txt.font = _font;
            txt.fontSize = fontSize;
            txt.fontStyle = style;
            txt.color = col;
            txt.alignment = TextAnchor.MiddleCenter;
            txt.horizontalOverflow = HorizontalWrapMode.Wrap;
            txt.verticalOverflow = VerticalWrapMode.Truncate;
            return txt;
        }
    }
}

using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Pupitre de lecture de plan eclaire (Atelier_Pupitre_Plan) & Systeme de Guidage en Surbrillance :
    /// - Pose un Plan_Meuble_Physique tenu en main sur le pupitre [E] -> active le guidage visuel complet :
    ///   1) Surbrillance douce GPU-instanced (zero surcout mobile) des bois/panneaux/verre requis dans l'atelier
    ///      (et indique clairement ce qu'il manque en stock si besoin).
    ///   2) Active le repere visuel lumineux directement sur la machine recommandee (ligne de coupe sur scie,
    ///      gabarit sur tour/CNC, et silhouette fantome piece par piece sur l'etabli).
    /// - Retirer le plan [E] mains vides repasse instantanement en Mode Libre Sans Plan.
    /// Optimisation 60 FPS iPhone 16e : rafraichissement leger a 2 Hz UNIQUEMENT lorsqu'un plan est actif!
    /// </summary>
    public class BlueprintGuidanceSystem : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static BlueprintGuidanceSystem Instance { get; private set; }

        [Header("References 3D du Pupitre")]
        public Transform planSlotTransform;
        public Renderer lampGlowRenderer;
        public Vector3 workshopCenter = new Vector3(0f, 0.5f, 0.5f);
        public float workshopScanRadius = 9.5f;

        public BlueprintSheetItem MountedSheet { get; private set; }
        public FurnitureBlueprintDef ActiveBlueprint => MountedSheet != null ? MountedSheet.Definition : null;
        public bool HasActiveBlueprint => MountedSheet != null;
        public int HighlightedPieceCount { get; private set; }
        public string MissingMaterialsSummary { get; private set; } = "";

        private Text _lecternHeader;
        private Text _lecternBody;
        private Text _lecternFooter;
        private Font _font;
        private float _scanTimer;
        private MaterialPropertyBlock _lampMpb;
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private readonly HashSet<WoodCraftPiece> _currentlyGlowing = new HashSet<WoodCraftPiece>();
        private WoodCraftPiece _guidedHeldWood;

        private void Awake()
        {
            Instance = this;
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _lampMpb = new MaterialPropertyBlock();

            if (planSlotTransform == null) planSlotTransform = FindDeep(transform, "Pupitre_Plan_Slot");
            if (lampGlowRenderer == null)
            {
                Transform lg = FindDeep(transform, "Pupitre_Lampe_Glow");
                if (lg != null) lampGlowRenderer = lg.GetComponent<Renderer>();
            }

            BuildLecternUI();
            SetLampGlow(false);
            RefreshLecternUI();
        }

        private void OnDestroy()
        {
            ClearAllWoodHighlights();
            if (Instance == this) Instance = null;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
            BlueprintSheetItem heldSheet = GetHeldBlueprint(fps);

            if (heldSheet != null)
                return $"POSER PLAN {heldSheet.Definition.DisplayName.ToUpperInvariant()} SUR PUPITRE [E]";

            if (MountedSheet != null)
            {
                if (PupitreStepGuideUI.Instance != null)
                    return PupitreStepGuideUI.Instance.GetDiegeticTooltipSummary();
                return $"RETIRER PLAN ({MountedSheet.Definition.DisplayName.ToUpperInvariant()}) / MODE LIBRE [E]";
            }

            return "PUPITRE DE PLAN (IMPRIMEZ UN PLAN OU MODE LIBRE)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null) return false;

            BlueprintSheetItem heldSheet = GetHeldBlueprint(player);
            if (heldSheet != null)
            {
                MountPlan(heldSheet, player);
                return true;
            }

            if (MountedSheet != null)
            {
                return RemovePlanToPlayer(player);
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.5f);
            return true;
        }

        public void MountPlan(BlueprintSheetItem sheet, FPSInteractionController player = null)
        {
            if (sheet == null) return;

            // Delegue a PupitreBlueprintSlot (pose physique 3D a plat sous les pinces + fantome sur Atelier_Table_Montage_Etabli)
            PupitreBlueprintSlot slot = GetComponent<PupitreBlueprintSlot>();
            if (slot != null)
            {
                slot.PlacePlanOnLectern(sheet, player);
                return;
            }

            SyncMountedPlanFromSlot(sheet);
        }

        public bool RemovePlanToPlayer(FPSInteractionController player)
        {
            PupitreBlueprintSlot slot = GetComponent<PupitreBlueprintSlot>();
            if (slot != null && slot.HasMountedPlan)
                return slot.TakePlanFromLectern(player);

            if (MountedSheet == null) return false;

            BlueprintSheetItem sheet = MountedSheet;
            SyncMountedPlanFromSlot(null);
            sheet.isMountedOnLectern = false;
            sheet.SetMountedVisualMode(false);
            sheet.transform.SetParent(null, true);

            if (player != null && !player.HasAnythingInHand && sheet.Rb != null)
                player.PublicGrabRigidbody(sheet.Rb, null);
            return true;
        }

        /// <summary>
        /// Synchronise la surbrillance des materiaux, les guides machines et le panneau du pupitre
        /// a partir de l'etat reel de PupitreBlueprintSlot.
        /// </summary>
        public void SyncMountedPlanFromSlot(BlueprintSheetItem sheet)
        {
            MountedSheet = sheet;

            if (sheet == null)
            {
                ClearAllWoodHighlights();
                ClearMachineGuides();
                ClearHeldWoodCarvingGuide();
                SetLampGlow(false);
                WorkbenchAssemblyStation.Instance?.OnActiveBlueprintChanged(null);
                WorkshopAssemblyZone.Instance?.SetHologramForBlueprint(null);
                RefreshLecternUI();
                return;
            }

            SetLampGlow(true);
            ApplyMachineGuides(sheet.Definition);
            RefreshMaterialHighlightsAndStock();
            WorkbenchAssemblyStation.Instance?.OnActiveBlueprintChanged(sheet.Definition);
            WorkshopAssemblyZone.Instance?.SetHologramForBlueprint(sheet.Definition);
            UpdateHeldWoodCarvingGuide();
            RefreshLecternUI();
        }

        private void ReleaseMountedSheetToWorld()
        {
            if (MountedSheet == null) return;
            BlueprintSheetItem old = MountedSheet;
            MountedSheet = null;
            old.isMountedOnLectern = false;
            old.SetMountedVisualMode(false);
            old.transform.SetParent(transform, false);
            old.transform.localPosition = new Vector3(0f, 0.39f, 0f);
            old.transform.localRotation = Quaternion.identity;
            old.transform.SetParent(null, true);
            if (old.Rb != null) { old.Rb.isKinematic = false; old.Rb.useGravity = true; }
        }

        public void NotifyMachineStepPerformed(string machineName, WoodPieceType producedType)
        {
            if (!HasActiveBlueprint) return;
            RefreshMaterialHighlightsAndStock();
            RefreshLecternUI();
        }

        public void RefreshNow()
        {
            RefreshMaterialHighlightsAndStock();
            RefreshLecternUI();
        }

        public void NotifyHeldWoodChanged(WoodCraftPiece heldWood)
        {
            if (_guidedHeldWood != null && _guidedHeldWood != heldWood)
            {
                WoodCarvingGuideOverlay prev = _guidedHeldWood.GetComponent<WoodCarvingGuideOverlay>();
                if (prev != null) prev.HideGuide();
            }
            _guidedHeldWood = heldWood;
            UpdateHeldWoodCarvingGuide();
        }

        private void ClearHeldWoodCarvingGuide()
        {
            if (_guidedHeldWood != null)
            {
                WoodCarvingGuideOverlay ov = _guidedHeldWood.GetComponent<WoodCarvingGuideOverlay>();
                if (ov != null) ov.HideGuide();
            }
            _guidedHeldWood = null;
        }

        public void UpdateHeldWoodCarvingGuide()
        {
            if (!HasActiveBlueprint)
            {
                ClearHeldWoodCarvingGuide();
                return;
            }

            if (_guidedHeldWood == null)
            {
                FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
                if (fps != null && fps.HeldObject != null)
                    _guidedHeldWood = fps.HeldObject.GetComponent<WoodCraftPiece>();
            }
            if (_guidedHeldWood == null) return;

            FurnitureBlueprintDef def = ActiveBlueprint;
            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            AssemblyTableGhost tbl = AssemblyTableGhost.Instance;
            WorkbenchAssemblyStation wb = WorkbenchAssemblyStation.Instance;
            int targetSlot = -1;
            if (prog != null && prog.IsGuidedActive && prog.CurrentStepIndex >= 0 && prog.CurrentStepIndex < def.Parts.Length)
            {
                targetSlot = prog.CurrentStepIndex;
            }
            else
            {
                for (int i = 0; i < def.Parts.Length; i++)
                {
                    if ((tbl != null && tbl.IsSlotFilled(i)) || (wb != null && wb.IsSlotFilled(i))) continue;
                    if (_guidedHeldWood.MatchesCategory(def.Parts[i].Category))
                    {
                        targetSlot = i;
                        break;
                    }
                }
                if (targetSlot < 0)
                {
                    for (int i = 0; i < def.Parts.Length; i++)
                    {
                        if ((tbl != null && tbl.IsSlotFilled(i)) || (wb != null && wb.IsSlotFilled(i))) continue;
                        if (def.Parts[i].Category != CraftPartCategory.PlaqueDeVerre)
                        {
                            targetSlot = i;
                            break;
                        }
                    }
                }
            }

            WoodCarvingGuideOverlay overlay = _guidedHeldWood.GetComponent<WoodCarvingGuideOverlay>();
            if (overlay == null) overlay = _guidedHeldWood.gameObject.AddComponent<WoodCarvingGuideOverlay>();
            if (targetSlot >= 0)
                overlay.ShowGuideForSlot(def, targetSlot);
            else
                overlay.HideGuide();
        }

        private void Update()
        {
            if (!HasActiveBlueprint) return;
            _scanTimer += Time.deltaTime;
            if (_scanTimer >= 0.5f)
            {
                _scanTimer = 0f;
                RefreshMaterialHighlightsAndStock();
                UpdateHeldWoodCarvingGuide();
                RefreshLecternUI();
            }
        }

        private void RefreshMaterialHighlightsAndStock()
        {
            ClearAllWoodHighlights();
            HighlightedPieceCount = 0;
            MissingMaterialsSummary = "";

            FurnitureBlueprintDef def = ActiveBlueprint;
            if (def == null) return;

            // Categories encore manquantes sur la table de montage
            var neededCats = new List<CraftPartCategory>();
            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            AssemblyTableGhost tbl = AssemblyTableGhost.Instance;
            WorkbenchAssemblyStation wb = WorkbenchAssemblyStation.Instance;
            if (prog != null && prog.IsGuidedActive && prog.CurrentStepRequirement.HasValue)
            {
                neededCats.Add(prog.CurrentStepRequirement.Value.Category);
            }
            else
            {
                for (int i = 0; i < def.Parts.Length; i++)
                {
                    bool filled = (tbl != null && tbl.IsSlotFilled(i)) || (wb != null && wb.IsSlotFilled(i));
                    if (!filled)
                        neededCats.Add(def.Parts[i].Category);
                }
            }

            var foundCounts = new Dictionary<CraftPartCategory, int>();
            Color glowCyan = new Color(0.08f, 0.36f, 0.48f, 1f);

            for (int i = 0; i < WoodCraftPiece.ActivePieces.Count; i++)
            {
                WoodCraftPiece p = WoodCraftPiece.ActivePieces[i];
                if (p == null || p.IsSnapped) continue;
                // Uniquement les pieces presentes dans l'atelier (pas celles du magasin Brico!)
                Vector3 delta = p.transform.position - workshopCenter;
                if (delta.x * delta.x + delta.z * delta.z > workshopScanRadius * workshopScanRadius)
                    continue;

                bool matched = false;
                for (int c = 0; c < neededCats.Count; c++)
                {
                    CraftPartCategory cat = neededCats[c];
                    if (p.MatchesCategory(cat))
                    {
                        matched = true;
                        foundCounts[cat] = foundCounts.TryGetValue(cat, out int prev) ? prev + 1 : 1;
                        break;
                    }
                }

                if (matched)
                {
                    p.SetBlueprintGlow(true, glowCyan);
                    _currentlyGlowing.Add(p);
                    HighlightedPieceCount++;
                }
            }

            // Determine les materiaux manquants en stock atelier
            var missingList = new List<string>();
            var requiredCounts = new Dictionary<CraftPartCategory, int>();
            for (int c = 0; c < neededCats.Count; c++)
            {
                CraftPartCategory cat = neededCats[c];
                requiredCounts[cat] = requiredCounts.TryGetValue(cat, out int prev) ? prev + 1 : 1;
            }
            foreach (var kvp in requiredCounts)
            {
                int have = foundCounts.TryGetValue(kvp.Key, out int h) ? h : 0;
                if (have < kvp.Value)
                    missingList.Add($"{kvp.Value - have}x {FurnitureCatalog.GetCategoryShortName(kvp.Key)}");
            }
            MissingMaterialsSummary = missingList.Count > 0
                ? "MANQUE EN STOCK : " + string.Join(", ", missingList) + " (Brico)"
                : "STOCK ATELIER COMPLET — SUIVEZ LES REPERES !";
        }

        private void ClearAllWoodHighlights()
        {
            foreach (WoodCraftPiece p in _currentlyGlowing)
            {
                if (p != null) p.SetBlueprintGlow(false, Color.black);
            }
            _currentlyGlowing.Clear();
            HighlightedPieceCount = 0;
        }

        private void ApplyMachineGuides(FurnitureBlueprintDef def)
        {
            ClearMachineGuides();
            if (def == null) return;

            if (def.PrimaryMachine == "ScieTable")
                TableSawMachine.Instance?.SetBlueprintGuidance(true, def.RecommendedSawProfile);
            else if (def.PrimaryMachine == "TourABois")
                WoodLatheMachine.Instance?.SetBlueprintGuidance(true, def.RecommendedLatheProfile);
            else if (def.PrimaryMachine == "Raboteuse")
                PlanerMachine.Instance?.SetBlueprintGuidance(true, false);
            else if (def.PrimaryMachine == "FraiseuseCNC")
                CNCMachine.Instance?.SetBlueprintGuidance(true, def.RecommendedCncMotif);
            else if (def.PrimaryMachine == "ScieRuban")
                BandSawMachine.Instance?.SetBlueprintGuidance(true, BandSawCutMode.LattesGalbeesX2);
        }

        private void ClearMachineGuides()
        {
            TableSawMachine.Instance?.SetBlueprintGuidance(false, TableSawCutProfile.Debit2Moities);
            WoodLatheMachine.Instance?.SetBlueprintGuidance(false, LatheTurnProfile.PiedTourne);
            PlanerMachine.Instance?.SetBlueprintGuidance(false, false);
            CNCMachine.Instance?.SetBlueprintGuidance(false, CNCMotif.Rainure);
            BandSawMachine.Instance?.SetBlueprintGuidance(false, BandSawCutMode.LattesGalbeesX2);
            MiterSawMachine.Instance?.SetBlueprintGuidance(false, MiterCutMode.Onglet45);
        }

        private void SetLampGlow(bool on)
        {
            if (lampGlowRenderer == null) return;
            lampGlowRenderer.GetPropertyBlock(_lampMpb);
            _lampMpb.SetColor(EmissionColorId, on ? new Color(1.0f, 0.88f, 0.45f, 1f) * 1.6f : Color.black);
            lampGlowRenderer.SetPropertyBlock(_lampMpb);
        }

        private Image _lecternBg;

        private void BuildLecternUI()
        {
            // Si PupitreStepGuideUI est present sur le pupitre, il gere l'affichage dynamique complet (zero doublon!)
            if (GetComponent<PupitreStepGuideUI>() != null) return;

            GameObject canvasGo = new GameObject("Pupitre_Guidage_Canvas");
            canvasGo.transform.SetParent(transform, false);
            // Aligne juste au-dessus de la feuille physique posee sur le pupitre incline a 22 deg
            canvasGo.transform.localPosition = new Vector3(0f, 1.070f, 0.018f);
            canvasGo.transform.localRotation = Quaternion.Euler(68f, 180f, 0f);

            Canvas c = canvasGo.AddComponent<Canvas>();
            c.renderMode = RenderMode.WorldSpace;
            RectTransform rt = canvasGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(680f, 440f);
            rt.localScale = Vector3.one * 0.00095f;

            _lecternBg = canvasGo.AddComponent<Image>();
            _lecternBg.color = new Color(0.06f, 0.14f, 0.24f, 0.36f);

            _lecternHeader = AddUiText(canvasGo.transform, "Header", new Vector2(0, 165), new Vector2(640, 82), 28, FontStyle.Bold, new Color(0.45f, 0.92f, 1.0f));
            _lecternBody   = AddUiText(canvasGo.transform, "Body",   new Vector2(0, 4),   new Vector2(640, 220), 21, FontStyle.Normal, Color.white);
            _lecternFooter = AddUiText(canvasGo.transform, "Footer", new Vector2(0, -160), new Vector2(640, 84), 20, FontStyle.Bold, new Color(0.98f, 0.86f, 0.35f));
        }

        private void RefreshLecternUI()
        {
            if (_lecternHeader == null) return;
            FurnitureBlueprintDef def = ActiveBlueprint;
            if (def == null)
            {
                if (_lecternBg != null) _lecternBg.color = new Color(0.08f, 0.10f, 0.14f, 0.42f);
                _lecternHeader.text = "PUPITRE A PLAN — MODE LIBRE";
                _lecternBody.text = "Aucun plan pose.\n\n- Posez un Plan [E] ici pour afficher\n  le fantome sur la Table de Montage.\n- Sinon la Table reste 100% libre !";
                _lecternFooter.text = "TABLE DE MONTAGE : MODE LIBRE TOTAL";
                return;
            }

            if (_lecternBg != null) _lecternBg.color = new Color(0.05f, 0.20f, 0.44f, 0.28f);
            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            AssemblyTableGhost tbl = AssemblyTableGhost.Instance;
            WorkbenchAssemblyStation wb = WorkbenchAssemblyStation.Instance;
            _lecternHeader.text = $"PLAN POSE : {def.DisplayName.ToUpperInvariant()}";

            var sb = new StringBuilder();
            if (prog != null && prog.IsGuidedActive && prog.CurrentStepRequirement.HasValue)
            {
                FurniturePartRequirement cur = prog.CurrentStepRequirement.Value;
                sb.Append($"ETAPE {prog.CurrentStepIndex + 1}/{prog.TotalSteps} ({WoodData.GetDisplayName(cur.RequiredSpecies)}) : {cur.CutHint}\n\n");
            }
            else
            {
                sb.Append($"{def.StepHint}\n\n");
            }
            for (int i = 0; i < def.Parts.Length; i++)
            {
                bool done = (prog != null && prog.IsStepCompleted(i))
                         || (tbl != null && tbl.IsSlotFilled(i))
                         || (wb != null && wb.IsSlotFilled(i));
                bool isCur = prog != null && prog.IsGuidedActive && prog.CurrentStepIndex == i;
                string prefix = done ? "  [OK] " : (isCur ? "  >>> " : "  [  ] ");
                string sp = WoodData.GetDisplayName(def.Parts[i].RequiredSpecies);
                sb.Append($"{prefix}{i + 1}. {def.Parts[i].Label} ({sp})\n");
            }
            _lecternBody.text = sb.ToString();
            _lecternFooter.text = prog != null && prog.CurrentState == ProgressiveStepState.AwaitingFastening
                ? "UTILISEZ COLLE OU VISSEUSE [E] SUR LA TABLE !"
                : MissingMaterialsSummary;
        }

        private static BlueprintSheetItem GetHeldBlueprint(FPSInteractionController fps)
        {
            if (fps == null || fps.HeldObject == null) return null;
            return fps.HeldObject.GetComponent<BlueprintSheetItem>();
        }

        private Text AddUiText(Transform parent, string name, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color col)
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

        private static Transform FindDeep(Transform parent, string name)
        {
            foreach (Transform c in parent)
            {
                if (c.name == name) return c;
                Transform f = FindDeep(c, name);
                if (f != null) return f;
            }
            return null;
        }
    }
}

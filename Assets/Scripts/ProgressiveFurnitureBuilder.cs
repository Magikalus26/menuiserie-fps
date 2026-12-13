using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    public enum ProgressiveStepState
    {
        FreeModeNoPlan = 0,     // Aucun plan sur le pupitre : plateau 100 % vide & libre!
        AwaitingPiece = 1,      // Seul le fantome 3D translucide de l'etape en cours est affiche sur la table
        AwaitingFastening = 2   // Piece posee & aimantee -> attendre action Colle a bois ou Visseuse [E]
    }

    /// <summary>
    /// Montage progressif etape par etape 100 % diegetique sur Atelier_Table_Montage_Etabli :
    /// 1) N'instancie QU'UN SEUL mesh fantome actif a la fois sur la table (zero surcharge de draw calls -> 60 FPS iPhone 16e!).
    /// 2) Le fantome de l'etape en cours reprend la teinte + veinage translucide du type de bois exact demande
    ///    (Pin, Chene, Hetre, Noyer, Bouleau, Contreplaque ou Verre) ET projette une surbrillance doree douce
    ///    sur le rack/stock correspondant dans l'atelier.
    /// 3) Affiche les lignes en pointilles exactes de coupe/rabotage/tournage directement sur le fantome
    ///    et fait clignoter doucement en vert la machine recommandee (Scie Table, Tour, CNC, Raboteuse, Ruban).
    /// 4) Boucle fluide par etape : Taille -> Pose sur le fantome [E] -> Fixation a la Colle ou Visseuse [E]
    ///    -> piece definitivement solide + apparition immediate du fantome de l'etape suivante!
    /// 5) Mode Libre Total intact quand aucun plan n'est pose sur le pupitre.
    /// </summary>
    public class ProgressiveFurnitureBuilder : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static ProgressiveFurnitureBuilder Instance { get; private set; }

        [Header("References Table de Montage")]
        public GameObject[] furniturePrefabs = new GameObject[10];
        public Transform tabletopAnchor;
        public Transform outputSpawnPoint;
        public TextMesh tableStatusLabel;

        [Header("Parametres Surbrillance Atelier")]
        public Vector3 workshopCenter = new Vector3(0f, 0.5f, 0.5f);
        public float workshopScanRadius = 9.5f;

        public ProgressiveStepState CurrentState { get; private set; } = ProgressiveStepState.FreeModeNoPlan;
        public FurnitureBlueprintDef ActiveBlueprint { get; private set; }
        public int CurrentStepIndex { get; private set; } = -1;
        public int TotalSteps => ActiveBlueprint != null && ActiveBlueprint.Parts != null ? ActiveBlueprint.Parts.Length : 0;
        public bool IsGuidedActive => ActiveBlueprint != null && CurrentState != ProgressiveStepState.FreeModeNoPlan;
        public int ActiveGhostMeshCount => _activeStepGhostMesh != null && _activeStepGhostMesh.activeSelf ? 1 : 0;
        public int SolidCompletedStepCount => _solidFixedPieces.Count;
        public int HighlightedRackStockCount { get; private set; }
        public string ActiveBlinkingMachineName { get; private set; } = "";
        public int FreePlacedPieceCount { get { PruneFreePieces(); return _freeTablePieces.Count; } }

        public FurniturePartRequirement? CurrentStepRequirement
        {
            get
            {
                if (ActiveBlueprint == null || CurrentStepIndex < 0 || CurrentStepIndex >= TotalSteps)
                    return null;
                return ActiveBlueprint.Parts[CurrentStepIndex];
            }
        }

        // Un SEUL fantome 3D actif a la fois sur la table (optimisation draw calls 60 FPS iPhone 16e)
        private GameObject _activeStepGhostMesh;
        private MeshRenderer _activeStepGhostRenderer;
        private GameObject _fastenJunctionMarker;
        private Renderer _fastenJunctionRenderer;
        private WoodCraftPiece _pendingUnfastenedPiece;
        private readonly List<WoodCraftPiece> _solidFixedPieces = new List<WoodCraftPiece>();
        private readonly List<WoodCraftPiece> _freeTablePieces = new List<WoodCraftPiece>();

        // Pool pre-alloue de 16 tirets pointilles directement sur le fantome de l'etape active (ZERO GC par frame!)
        private const int GhostDashPoolSize = 16;
        private readonly GameObject[] _ghostDashPool = new GameObject[GhostDashPoolSize];
        private Material _dashWhiteMat;
        private Material _dashGreenMat;
        private Material _fastenGoldMat;

        // Cache des materiaux translucides par essence de bois (teinte + veinage PBR reel!)
        private readonly Dictionary<WoodSpecies, Material> _speciesGhostMats = new Dictionary<WoodSpecies, Material>();
        private readonly Dictionary<WoodSpecies, Texture> _speciesWoodTextures = new Dictionary<WoodSpecies, Texture>();

        // Surbrillance doree sur les pieces/racks correspondants & clignotement vert sur la machine recommandee
        private readonly List<Renderer> _goldHighlightedRackRenderers = new List<Renderer>(16);
        private readonly List<Renderer> _greenBlinkingMachineRenderers = new List<Renderer>(12);
        private MaterialPropertyBlock _mpb;
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private float _pulseTimer;

        private void Awake()
        {
            Instance = this;
            _mpb = new MaterialPropertyBlock();

            if (tabletopAnchor == null)
            {
                Transform existing = transform.Find("TableMontage_TopAnchor");
                if (existing != null) tabletopAnchor = existing;
                else
                {
                    GameObject a = new GameObject("TableMontage_TopAnchor");
                    a.transform.SetParent(transform, false);
                    a.transform.localPosition = new Vector3(0f, 0.905f, 0f);
                    tabletopAnchor = a.transform;
                }
            }

            if (outputSpawnPoint == null)
            {
                Transform existingOut = transform.Find("TableMontage_OutputSpawn");
                if (existingOut != null) outputSpawnPoint = existingOut;
                else
                {
                    GameObject sp = new GameObject("TableMontage_OutputSpawn");
                    sp.transform.SetParent(transform, false);
                    sp.transform.localPosition = new Vector3(0f, 0.92f, 0f);
                    outputSpawnPoint = sp.transform;
                }
            }

            BuildReusableGhostAndDashPool();
            ClearToFreeMode();
        }

        private void OnDestroy()
        {
            ClearRackAndMachineHighlights();
            if (Instance == this) Instance = null;
        }

        public bool IsStepCompleted(int idx)
        {
            return IsGuidedActive && idx >= 0 && idx < CurrentStepIndex;
        }

        /// <summary>
        /// Demarre le montage progressif etape par etape quand un plan est pose sur Atelier_Pupitre_Plan.
        /// N'affiche QUE l'etape 1 en fantome translucide (jamais le meuble entier d'un coup!).
        /// </summary>
        public void StartBlueprintSequence(FurnitureBlueprintDef blueprint)
        {
            if (blueprint == null || blueprint.Parts == null || blueprint.Parts.Length == 0)
            {
                ClearToFreeMode();
                return;
            }

            if (ActiveBlueprint != null && ActiveBlueprint.Index == blueprint.Index && IsGuidedActive)
                return;

            ReturnAllGuidedPiecesToTable();
            ActiveBlueprint = blueprint;
            CurrentStepIndex = 0;
            CurrentState = ProgressiveStepState.AwaitingPiece;

            CacheWorkshopWoodTextures();
            ShowCurrentStepGhost();
            RefreshRackAndMachineGuides();
            RefreshTableLabel();
        }

        /// <summary>
        /// Efface le fantome actif et les surbrillances : retour en Mode Libre Total (plateau 100 % vide & libre).
        /// </summary>
        public void ClearToFreeMode()
        {
            ReturnAllGuidedPiecesToTable();
            ActiveBlueprint = null;
            CurrentStepIndex = -1;
            CurrentState = ProgressiveStepState.FreeModeNoPlan;
            _pendingUnfastenedPiece = null;

            HideActiveGhostAndDashes();
            if (_fastenJunctionMarker != null) _fastenJunctionMarker.SetActive(false);
            ClearRackAndMachineHighlights();
            RefreshTableLabel();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
            WorkshopToolType tool = fps != null && fps.EquippedTool != null ? fps.EquippedTool.toolType : WorkshopToolType.None;

            if (IsGuidedActive && CurrentStepRequirement.HasValue)
            {
                FurniturePartRequirement step = CurrentStepRequirement.Value;
                string spName = WoodData.GetDisplayName(step.RequiredSpecies);

                if (CurrentState == ProgressiveStepState.AwaitingFastening)
                {
                    if (IsFasteningTool(tool))
                        return $"FIXER ETAPE {CurrentStepIndex + 1}/{TotalSteps} ({step.Label.ToUpperInvariant()}) [{tool.ToString().ToUpperInvariant()} — E]";
                    return $"PRENDRE COLLE A BOIS OU VISSEUSE POUR FIXER ({step.Label.ToUpperInvariant()})";
                }

                if (heldWood != null && !heldWood.IsSnapped)
                {
                    if (DoesPieceMatchStep(heldWood, step))
                        return $"POSER {step.Label.ToUpperInvariant()} (ETAPE {CurrentStepIndex + 1}/{TotalSteps} — {spName.ToUpperInvariant()}) [E]";
                    return $"POSER BOIS SUR L'ETABLI [E] (ATTENDU : {step.Label.ToUpperInvariant()} EN {spName.ToUpperInvariant()})";
                }

                return $"ETAPE {CurrentStepIndex + 1}/{TotalSteps} : {step.Label.ToUpperInvariant()} ({spName.ToUpperInvariant()}) — {step.CutHint.ToUpperInvariant()}";
            }

            // MODE LIBRE TOTAL (aucun plan sur le pupitre)
            if (heldWood != null && !heldWood.IsSnapped)
                return $"POSER {heldWood.GetDisplayLabel().ToUpperInvariant()} SUR L'ETABLI (MODE LIBRE) [E]";

            int freeCount = FreePlacedPieceCount;
            if (freeCount >= 2)
                return $"ASSEMBLER CREATION LIBRE ({freeCount} PIECES) [E]";

            return "TABLE DE MONTAGE & ETABLI (MODE LIBRE — POSEZ BOIS OU PLAN)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            // 1. ETAPE EN ATTENTE DE FIXATION (Colle a bois ou Visseuse / Tournevis / Marteau!)
            if (IsGuidedActive && CurrentState == ProgressiveStepState.AwaitingFastening)
            {
                WorkshopToolType tool = player != null && player.EquippedTool != null ? player.EquippedTool.toolType : WorkshopToolType.None;
                if (IsFasteningTool(tool))
                {
                    return TryFastenCurrentPiece(player, tool);
                }
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.6f);
                return true;
            }

            // 2. ETAPE EN ATTENTE DE PIECE TAILLEE
            if (IsGuidedActive && CurrentState == ProgressiveStepState.AwaitingPiece && heldWood != null && !heldWood.IsSnapped)
            {
                if (TryPlacePieceIntoCurrentStep(heldWood, player))
                    return true;

                // Si la piece ne correspond pas encore (ex: verre vs bois), pose librement sur le bord de l'etabli
                PlaceWoodFreeOnTabletop(heldWood, player);
                return true;
            }

            // 3. MODE LIBRE TOTAL (aucun plan sur le pupitre)
            if (!IsGuidedActive)
            {
                if (heldWood != null && !heldWood.IsSnapped)
                {
                    PlaceWoodFreeOnTabletop(heldWood, player);
                    return true;
                }
                if (FreePlacedPieceCount >= 2)
                {
                    AssembleFreeCustomFurniture();
                    return true;
                }
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.45f);
            return true;
        }

        /// <summary>
        /// Pose et aimante la piece taillee dans le fantome de l'etape actuelle -> passe en AwaitingFastening!
        /// </summary>
        public bool TryPlacePieceIntoCurrentStep(WoodCraftPiece piece, FPSInteractionController player = null)
        {
            if (!IsGuidedActive || CurrentState != ProgressiveStepState.AwaitingPiece || piece == null || piece.IsSnapped)
                return false;
            if (!CurrentStepRequirement.HasValue) return false;

            FurniturePartRequirement step = CurrentStepRequirement.Value;
            if (!DoesPieceMatchStep(piece, step)) return false;

            DetachPieceFromPlayer(piece, player);
            _pendingUnfastenedPiece = piece;
            CurrentState = ProgressiveStepState.AwaitingFastening;

            Transform anchor = tabletopAnchor != null ? tabletopAnchor : transform;
            if (piece.Rb != null)
            {
                piece.Rb.linearVelocity = Vector3.zero;
                piece.Rb.angularVelocity = Vector3.zero;
                piece.Rb.useGravity = false;
                piece.Rb.isKinematic = true;
            }
            piece.transform.SetParent(anchor, false);
            piece.transform.localPosition = step.GhostLocalPos + new Vector3(0f, 0.015f, 0f);
            piece.transform.localRotation = Quaternion.identity;

            // Masque le fantome de cette etape et affiche le repere dore de jonction a visser/coller!
            HideActiveGhostAndDashes();
            ShowFastenJunctionMarker(step);

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, piece.transform.position, 0.82f);
            BlueprintGuidanceSystem.Instance?.RefreshNow();
            RefreshTableLabel();
            return true;
        }

        /// <summary>
        /// Fixe definitivement la piece de l'etape actuelle avec la Colle a bois ou la Visseuse [E],
        /// la rend solide sur la table et fait apparaitre aussitot le fantome de l'etape suivante!
        /// </summary>
        public bool TryFastenCurrentPiece(FPSInteractionController player, WorkshopToolType toolUsed)
        {
            if (!IsGuidedActive || CurrentState != ProgressiveStepState.AwaitingFastening || _pendingUnfastenedPiece == null)
                return false;
            if (!IsFasteningTool(toolUsed)) return false;

            // Animation d'outil dans les mains 3D + vrai son de vissage / collage!
            if (player != null)
            {
                player.handsAttachment?.TriggerToolAction(toolUsed);
                player.EquippedTool?.TriggerHammerSwing();
            }

            AudioClip clip = toolUsed == WorkshopToolType.Visseuse
                ? WorkshopAudioSynthesizer.DrillLoopClip
                : WorkshopAudioSynthesizer.WoodSnapClip;
            AudioSource.PlayClipAtPoint(clip, _pendingUnfastenedPiece.transform.position, 0.85f);

            // Verrouille definitivement la piece solide sur la table (visible pendant toutes les etapes suivantes!)
            WoodCraftPiece fixedPiece = _pendingUnfastenedPiece;
            _pendingUnfastenedPiece = null;
            _solidFixedPieces.Add(fixedPiece);

            if (_fastenJunctionMarker != null) _fastenJunctionMarker.SetActive(false);

            // Passe immediatement a l'etape suivante!
            CurrentStepIndex++;

            if (CurrentStepIndex >= TotalSteps)
            {
                // Toutes les etapes sont fixees -> finalise le vrai meuble 3D complet transportable!
                FinalizeCompletedFurniture();
            }
            else
            {
                CurrentState = ProgressiveStepState.AwaitingPiece;
                ShowCurrentStepGhost();
                RefreshRackAndMachineGuides();
                BlueprintGuidanceSystem.Instance?.RefreshNow();
                RefreshTableLabel();
            }

            return true;
        }

        public FinishedFurniture FinalizeCompletedFurniture()
        {
            if (ActiveBlueprint == null) return null;

            FurnitureBlueprintDef def = ActiveBlueprint;
            GameObject prefab = (def.Index >= 0 && def.Index < furniturePrefabs.Length) ? furniturePrefabs[def.Index] : null;

            WoodSpecies dominantSpecies = def.Parts[def.Parts.Length - 1].RequiredSpecies;
            if (dominantSpecies == WoodSpecies.Verre) dominantSpecies = def.Parts[0].RequiredSpecies;

            float avgMult = 0f;
            int woodCount = 0;
            int sandedCount = 0;
            var speciesCount = new Dictionary<WoodSpecies, int>();

            for (int i = 0; i < _solidFixedPieces.Count; i++)
            {
                WoodCraftPiece p = _solidFixedPieces[i];
                if (p == null) continue;
                WoodData wd = p.Data != null ? p.Data : p.GetComponent<WoodData>();
                if (wd != null)
                {
                    avgMult += wd.ComputeTotalMultiplier();
                    if (wd.isSanded || (int)wd.state >= (int)WoodState.Ponce) sandedCount++;
                    if (wd.species != WoodSpecies.Verre)
                        speciesCount[wd.species] = speciesCount.TryGetValue(wd.species, out int c) ? c + 1 : 1;
                    woodCount++;
                }
            }
            avgMult = woodCount > 0 ? avgMult / woodCount : 1.0f;

            int bestC = 0;
            foreach (var kv in speciesCount)
                if (kv.Value > bestC) { bestC = kv.Value; dominantSpecies = kv.Key; }

            for (int i = 0; i < _solidFixedPieces.Count; i++)
                if (_solidFixedPieces[i] != null) Destroy(_solidFixedPieces[i].gameObject);
            _solidFixedPieces.Clear();

            Vector3 spawnPos = outputSpawnPoint != null
                ? outputSpawnPoint.position
                : (tabletopAnchor != null ? tabletopAnchor.position + Vector3.up * 0.04f : transform.position + Vector3.up * 0.94f);
            Quaternion spawnRot = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);

            GameObject go = prefab != null
                ? Instantiate(prefab, spawnPos, spawnRot)
                : GameObject.CreatePrimitive(PrimitiveType.Cube);

            if (prefab == null)
            {
                go.transform.SetPositionAndRotation(spawnPos + Vector3.up * 0.35f, spawnRot);
                go.transform.localScale = new Vector3(0.6f, 0.6f, 0.6f);
            }

            string speciesName = WoodData.GetDisplayName(dominantSpecies);
            go.name = $"{def.Id}_{speciesName}";

            FinishedFurniture ff = go.GetComponent<FinishedFurniture>();
            if (ff == null) ff = go.AddComponent<FinishedFurniture>();
            ff.furnitureCatalogId = def.Id;
            ff.furnitureName = $"{def.DisplayName} ({speciesName})";
            ff.saleValue = Mathf.RoundToInt(def.BasePriceEur * avgMult / 5f) * 5;
            ff.qualityMultiplier = avgMult;
            ff.wasSandedBeforeVarnish = sandedCount > 0;
            ff.finishState = sandedCount > 0 ? WoodState.Ponce : WoodState.Usine;
            ff.ApplyCraftedWoodSpecies(dominantSpecies);

            if (go.GetComponent<DiegeticHighlight>() == null)
                go.AddComponent<DiegeticHighlight>();

            // Reinitialise sur l'Etape 1 (si le plan reste pose sur le pupitre, pret pour un autre meuble!)
            CurrentStepIndex = 0;
            CurrentState = ProgressiveStepState.AwaitingPiece;
            ShowCurrentStepGhost();
            RefreshRackAndMachineGuides();
            BlueprintGuidanceSystem.Instance?.RefreshNow();
            RefreshTableLabel();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, spawnPos, 0.92f);
            QuestProgressTracker.Instance?.NotifyStoolAssembled();
            return ff;
        }

        // =========================================================================
        // MODE LIBRE TOTAL (AUCUN PLAN SUR LE PUPITRE)
        // =========================================================================
        public void PlaceWoodFreeOnTabletop(WoodCraftPiece piece, FPSInteractionController player = null)
        {
            if (piece == null) return;
            DetachPieceFromPlayer(piece, player);
            PruneFreePieces();

            Transform anchor = tabletopAnchor != null ? tabletopAnchor : transform;
            Vector3 worldTarget = anchor.position;

            if (player != null && player.playerCamera != null)
            {
                Ray ray = new Ray(player.playerCamera.transform.position, player.playerCamera.transform.forward);
                if (Physics.Raycast(ray, out RaycastHit hit, 3.6f, ~0, QueryTriggerInteraction.Ignore) &&
                    hit.collider.transform.IsChildOf(transform))
                {
                    worldTarget = new Vector3(hit.point.x, anchor.position.y, hit.point.z);
                }
                else
                {
                    float offsetX = ((_freeTablePieces.Count % 4) - 1.5f) * 0.42f;
                    float offsetZ = (_freeTablePieces.Count / 4) * 0.34f - 0.14f;
                    worldTarget = anchor.TransformPoint(new Vector3(offsetX, 0f, offsetZ));
                }
            }

            float halfH = 0.04f;
            BoxCollider bc = piece.GetComponent<BoxCollider>();
            if (bc != null) halfH = Mathf.Max(0.015f, bc.size.y * piece.transform.lossyScale.y * 0.5f);

            piece.transform.SetParent(null, true);
            Quaternion rot = player != null ? Quaternion.Euler(0f, player.transform.eulerAngles.y, 0f) : transform.rotation;
            piece.transform.SetPositionAndRotation(worldTarget + Vector3.up * (halfH + 0.004f), rot);

            if (piece.Rb != null)
            {
                piece.Rb.isKinematic = false;
                piece.Rb.useGravity = true;
                piece.Rb.linearVelocity = Vector3.zero;
                piece.Rb.angularVelocity = Vector3.zero;
            }

            if (!_freeTablePieces.Contains(piece))
                _freeTablePieces.Add(piece);

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, piece.transform.position, 0.65f);
            RefreshTableLabel();
        }

        public FinishedFurniture AssembleFreeCustomFurniture()
        {
            PruneFreePieces();
            if (_freeTablePieces.Count < 2) return null;

            Vector3 center = Vector3.zero;
            WoodSpecies dominantSpecies = WoodSpecies.Pin;
            float avgMult = 0f;
            int validCount = 0;

            for (int i = 0; i < _freeTablePieces.Count; i++)
            {
                WoodCraftPiece p = _freeTablePieces[i];
                if (p == null) continue;
                center += p.transform.position;
                WoodData wd = p.Data != null ? p.Data : p.GetComponent<WoodData>();
                if (wd != null)
                {
                    avgMult += wd.ComputeTotalMultiplier();
                    if (wd.species != WoodSpecies.Verre) dominantSpecies = wd.species;
                }
                else avgMult += 1.0f;
                validCount++;
            }
            if (validCount < 2) return null;
            center /= validCount;
            avgMult /= validCount;

            GameObject customRoot = new GameObject($"Creation_Libre_{WoodData.GetDisplayName(dominantSpecies)}");
            customRoot.transform.position = center;
            customRoot.transform.rotation = Quaternion.identity;

            Bounds combined = new Bounds(center, Vector3.zero);
            bool hasBounds = false;

            for (int i = 0; i < _freeTablePieces.Count; i++)
            {
                WoodCraftPiece p = _freeTablePieces[i];
                if (p == null) continue;
                Renderer r = p.GetComponentInChildren<Renderer>();
                if (r != null)
                {
                    if (!hasBounds) { combined = r.bounds; hasBounds = true; }
                    else combined.Encapsulate(r.bounds);
                }
                Rigidbody childRb = p.GetComponent<Rigidbody>();
                if (childRb != null) Destroy(childRb);
                foreach (var c in p.GetComponentsInChildren<Collider>(true)) Destroy(c);
                Destroy(p);
                p.transform.SetParent(customRoot.transform, true);
            }
            _freeTablePieces.Clear();

            BoxCollider rootCol = customRoot.AddComponent<BoxCollider>();
            rootCol.center = customRoot.transform.InverseTransformPoint(combined.center);
            rootCol.size = new Vector3(
                Mathf.Max(0.18f, combined.size.x),
                Mathf.Max(0.14f, combined.size.y),
                Mathf.Max(0.18f, combined.size.z));

            Rigidbody rootRb = customRoot.AddComponent<Rigidbody>();
            rootRb.mass = Mathf.Clamp(validCount * 2.2f, 3.5f, 18f);

            FinishedFurniture ff = customRoot.AddComponent<FinishedFurniture>();
            ff.furnitureCatalogId = "Custom_FreeBuild";
            ff.furnitureName = $"Creation Libre ({WoodData.GetDisplayName(dominantSpecies)}, {validCount} pcs)";
            ff.saleValue = Mathf.RoundToInt((85f + validCount * 45f) * avgMult / 5f) * 5;
            ff.qualityMultiplier = avgMult;
            ff.finishState = WoodState.Usine;

            if (customRoot.GetComponent<DiegeticHighlight>() == null)
                customRoot.AddComponent<DiegeticHighlight>();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, center, 0.9f);
            QuestProgressTracker.Instance?.NotifyStoolAssembled();
            RefreshTableLabel();
            return ff;
        }

        // =========================================================================
        // VISUEL : 1 SEUL FANTOME D'ETAPE + POINTILLES + SURBRILLANCE RACK & MACHINE
        // =========================================================================
        private void Update()
        {
            if (!IsGuidedActive) return;

            // Animation ultra-legere (MPB uniquement, ZERO GC) : dorure douce sur le rack + clignotement vert sur la machine
            _pulseTimer += Time.deltaTime;
            float goldPulse = 0.28f + 0.22f * Mathf.Sin(_pulseTimer * 3.2f);
            Color goldCol = new Color(1.00f, 0.78f, 0.16f) * goldPulse;

            for (int i = 0; i < _goldHighlightedRackRenderers.Count; i++)
            {
                Renderer r = _goldHighlightedRackRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissionColorId, goldCol);
                r.SetPropertyBlock(_mpb);
            }

            float greenPulse = 0.18f + 0.34f * (0.5f + 0.5f * Mathf.Sin(_pulseTimer * 4.5f));
            Color greenCol = new Color(0.14f, 0.96f, 0.36f) * greenPulse;

            for (int i = 0; i < _greenBlinkingMachineRenderers.Count; i++)
            {
                Renderer r = _greenBlinkingMachineRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissionColorId, greenCol);
                r.SetPropertyBlock(_mpb);
            }
        }

        private void BuildReusableGhostAndDashPool()
        {
            Transform anchor = tabletopAnchor != null ? tabletopAnchor : transform;
            Shader halo = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");

            // 1 seul GameObject fantome reutilise d'une etape a l'autre (ZERO surcharge draw calls!)
            _activeStepGhostMesh = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _activeStepGhostMesh.name = "ProgressiveStep_ActiveGhost";
            Destroy(_activeStepGhostMesh.GetComponent<Collider>());
            _activeStepGhostMesh.transform.SetParent(anchor, false);
            _activeStepGhostRenderer = _activeStepGhostMesh.GetComponent<MeshRenderer>();
            _activeStepGhostRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _activeStepGhostRenderer.receiveShadows = false;
            _activeStepGhostMesh.SetActive(false);

            // Repere lumineux dore de jonction pour Visseuse / Colle a bois
            _fastenJunctionMarker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _fastenJunctionMarker.name = "ProgressiveStep_FastenJunction";
            Destroy(_fastenJunctionMarker.GetComponent<Collider>());
            _fastenJunctionMarker.transform.SetParent(anchor, false);
            _fastenJunctionRenderer = _fastenJunctionMarker.GetComponent<Renderer>();
            _fastenJunctionRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _fastenJunctionRenderer.receiveShadows = false;
            if (halo != null)
            {
                _fastenGoldMat = new Material(halo) { name = "Mat_FastenGold", enableInstancing = true };
                _fastenGoldMat.SetColor("_BaseColor", new Color(1.0f, 0.76f, 0.14f, 0.78f));
                _fastenJunctionRenderer.sharedMaterial = _fastenGoldMat;

                _dashWhiteMat = new Material(halo) { name = "Mat_GhostDashWhite", enableInstancing = true };
                _dashWhiteMat.SetColor("_BaseColor", new Color(1.0f, 1.0f, 1.0f, 0.95f));

                _dashGreenMat = new Material(halo) { name = "Mat_GhostDashGreen", enableInstancing = true };
                _dashGreenMat.SetColor("_BaseColor", new Color(0.20f, 1.0f, 0.48f, 0.95f));
            }
            _fastenJunctionMarker.SetActive(false);

            // Pool pre-alloue de 16 pointilles autour du fantome d'etape
            GameObject dashRoot = new GameObject("ProgressiveStep_GhostDashes");
            dashRoot.transform.SetParent(anchor, false);
            for (int i = 0; i < GhostDashPoolSize; i++)
            {
                GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                seg.name = $"StepCutDash_{i}";
                Destroy(seg.GetComponent<Collider>());
                seg.transform.SetParent(dashRoot.transform, false);
                Renderer r = seg.GetComponent<Renderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.sharedMaterial = (i % 2 == 0) ? _dashGreenMat : _dashWhiteMat;
                seg.SetActive(false);
                _ghostDashPool[i] = seg;
            }
        }

        private void ShowCurrentStepGhost()
        {
            if (!CurrentStepRequirement.HasValue || _activeStepGhostMesh == null)
            {
                HideActiveGhostAndDashes();
                return;
            }

            FurniturePartRequirement step = CurrentStepRequirement.Value;
            _activeStepGhostMesh.SetActive(true);
            _activeStepGhostMesh.transform.localPosition = step.GhostLocalPos + new Vector3(0f, 0.015f, 0f);
            _activeStepGhostMesh.transform.localRotation = Quaternion.identity;
            _activeStepGhostMesh.transform.localScale = step.GhostLocalSize;

            // Applique la teinte + texture veinage translucide de l'essence exacte requise (Pin, Chene, Hetre, Noyer, Bouleau, Verre...)
            _activeStepGhostRenderer.sharedMaterial = GetOrCreateSpeciesGhostMaterial(step.RequiredSpecies);

            // Affiche les lignes en pointilles de coupe/taille directement sur les aretes du fantome!
            RenderStepCutDashesOnGhost(step);
        }

        private void RenderStepCutDashesOnGhost(FurniturePartRequirement step)
        {
            Vector3 c = step.GhostLocalPos + new Vector3(0f, 0.015f, 0f);
            Vector3 half = step.GhostLocalSize * 0.5f + new Vector3(0.006f, 0.006f, 0.006f);
            int idx = 0;

            // Trace 4 segments en pointilles lumineux sur le contour de coupe superieur & frontal du fantome
            Vector3[] corners = new Vector3[]
            {
                c + new Vector3(-half.x,  half.y, -half.z),
                c + new Vector3( half.x,  half.y, -half.z),
                c + new Vector3( half.x,  half.y,  half.z),
                c + new Vector3(-half.x,  half.y,  half.z)
            };

            for (int e = 0; e < 4 && idx < GhostDashPoolSize; e++)
            {
                Vector3 a = corners[e];
                Vector3 b = corners[(e + 1) % 4];
                Vector3 dir = b - a;
                float len = dir.magnitude;
                if (len < 0.01f) continue;

                int dashesOnEdge = Mathf.Clamp(Mathf.RoundToInt(len / 0.14f), 2, 4);
                float slot = len / dashesOnEdge;
                Quaternion rot = Quaternion.LookRotation(dir.normalized);

                for (int d = 0; d < dashesOnEdge && idx < GhostDashPoolSize; d++)
                {
                    float tMid = (d + 0.5f) * slot;
                    float segLen = Mathf.Max(0.022f, slot * 0.56f);
                    GameObject seg = _ghostDashPool[idx];
                    seg.SetActive(true);
                    seg.transform.localPosition = a + dir.normalized * tMid;
                    seg.transform.localRotation = rot;
                    seg.transform.localScale = new Vector3(0.0085f, 0.0085f, segLen);
                    idx++;
                }
            }

            for (int i = idx; i < GhostDashPoolSize; i++)
                if (_ghostDashPool[i] != null) _ghostDashPool[i].SetActive(false);
        }

        private void ShowFastenJunctionMarker(FurniturePartRequirement step)
        {
            if (_fastenJunctionMarker == null) return;
            _fastenJunctionMarker.SetActive(true);
            _fastenJunctionMarker.transform.localPosition = step.GhostLocalPos + new Vector3(0f, step.GhostLocalSize.y * 0.5f + 0.06f, 0f);
            _fastenJunctionMarker.transform.localScale = Vector3.one * 0.10f;
        }

        private void HideActiveGhostAndDashes()
        {
            if (_activeStepGhostMesh != null) _activeStepGhostMesh.SetActive(false);
            for (int i = 0; i < GhostDashPoolSize; i++)
                if (_ghostDashPool[i] != null) _ghostDashPool[i].SetActive(false);
        }

        private void RefreshRackAndMachineGuides()
        {
            ClearRackAndMachineHighlights();
            if (!CurrentStepRequirement.HasValue) return;

            FurniturePartRequirement step = CurrentStepRequirement.Value;

            // 1. Surbrillance doree douce sur le rack de stockage correspondant & les bois de cette essence dans l'atelier!
            WoodCraftPiece[] allWood = FindObjectsByType<WoodCraftPiece>(FindObjectsInactive.Exclude);
            bool hitRack1 = false;
            bool hitRack2 = false;
            for (int i = 0; i < allWood.Length; i++)
            {
                WoodCraftPiece w = allWood[i];
                if (w == null || w.IsSnapped || _solidFixedPieces.Contains(w) || w == _pendingUnfastenedPiece) continue;
                if (Vector3.Distance(w.transform.position, workshopCenter) > workshopScanRadius) continue;

                WoodData wd = w.Data != null ? w.Data : w.GetComponent<WoodData>();
                if (wd != null && wd.species == step.RequiredSpecies)
                {
                    Renderer r = w.GetComponentInChildren<Renderer>();
                    if (r != null) _goldHighlightedRackRenderers.Add(r);
                    if (w.transform.position.x > -3.4f) hitRack1 = true;
                    else hitRack2 = true;
                }
            }

            // Met aussi en surbrillance doree le plateau du ratelier correspondant (Ratelier_Bois ou Ratelier_Essences_Nobles)
            GameObject r1 = GameObject.Find("Ratelier_Bois");
            GameObject r2 = GameObject.Find("Ratelier_Essences_Nobles");
            if (hitRack1 && r1 != null) AddRackRenderers(r1);
            if (hitRack2 && r2 != null) AddRackRenderers(r2);
            if (!hitRack1 && !hitRack2 && r1 != null) AddRackRenderers(r1);
            HighlightedRackStockCount = _goldHighlightedRackRenderers.Count;

            // 2. Fait clignoter doucement en vert la machine recommandee pour l'etape en cours!
            ActiveBlinkingMachineName = step.RecommendedMachine ?? "ScieTable";
            MonoBehaviour machineComp = null;
            switch (ActiveBlinkingMachineName)
            {
                case "ScieTable":    machineComp = TableSawMachine.Instance; break;
                case "TourABois":    machineComp = WoodLatheMachine.Instance; break;
                case "FraiseuseCNC": machineComp = CNCMachine.Instance; break;
                case "Raboteuse":    machineComp = PlanerMachine.Instance; break;
                case "ScieRuban":    machineComp = BandSawMachine.Instance; break;
                default:             machineComp = this; break;
            }

            if (machineComp != null)
            {
                Renderer[] mRends = machineComp.GetComponentsInChildren<Renderer>(false);
                int maxCount = Mathf.Min(mRends.Length, 8);
                for (int i = 0; i < maxCount; i++)
                    if (mRends[i] != null && mRends[i].gameObject != _activeStepGhostMesh && mRends[i] != _fastenJunctionRenderer)
                        _greenBlinkingMachineRenderers.Add(mRends[i]);
            }
        }

        private void AddRackRenderers(GameObject rackGo)
        {
            Renderer[] rends = rackGo.GetComponentsInChildren<Renderer>(false);
            for (int i = 0; i < rends.Length; i++)
                if (rends[i] != null) _goldHighlightedRackRenderers.Add(rends[i]);
        }

        private void ClearRackAndMachineHighlights()
        {
            for (int i = 0; i < _goldHighlightedRackRenderers.Count; i++)
            {
                Renderer r = _goldHighlightedRackRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissionColorId, Color.black);
                r.SetPropertyBlock(_mpb);
            }
            _goldHighlightedRackRenderers.Clear();

            for (int i = 0; i < _greenBlinkingMachineRenderers.Count; i++)
            {
                Renderer r = _greenBlinkingMachineRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_mpb);
                _mpb.SetColor(EmissionColorId, Color.black);
                r.SetPropertyBlock(_mpb);
            }
            _greenBlinkingMachineRenderers.Clear();
            HighlightedRackStockCount = 0;
            ActiveBlinkingMachineName = "";
        }

        private void CacheWorkshopWoodTextures()
        {
            if (_speciesWoodTextures.Count > 0) return;
            WoodCraftPiece[] all = FindObjectsByType<WoodCraftPiece>(FindObjectsInactive.Exclude);
            for (int i = 0; i < all.Length; i++)
            {
                WoodData wd = all[i].Data != null ? all[i].Data : all[i].GetComponent<WoodData>();
                if (wd == null || _speciesWoodTextures.ContainsKey(wd.species)) continue;
                Renderer r = all[i].GetComponentInChildren<Renderer>();
                if (r != null && r.sharedMaterial != null && r.sharedMaterial.HasProperty("_BaseMap"))
                {
                    Texture tex = r.sharedMaterial.GetTexture("_BaseMap");
                    if (tex != null) _speciesWoodTextures[wd.species] = tex;
                }
            }
        }

        private Material GetOrCreateSpeciesGhostMaterial(WoodSpecies species)
        {
            if (_speciesGhostMats.TryGetValue(species, out Material cached) && cached != null)
                return cached;

            Shader sh = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
            Material m = new Material(sh) { name = $"Mat_StepGhost_{species}", enableInstancing = true };

            Color tint = GetSpeciesTranslucentTint(species);
            m.SetColor("_BaseColor", tint);
            if (_speciesWoodTextures.TryGetValue(species, out Texture grainTex) && grainTex != null && m.HasProperty("_BaseMap"))
                m.SetTexture("_BaseMap", grainTex);

            _speciesGhostMats[species] = m;
            return m;
        }

        public static Color GetSpeciesTranslucentTint(WoodSpecies species)
        {
            switch (species)
            {
                case WoodSpecies.Pin:          return new Color(1.00f, 0.86f, 0.52f, 0.72f); // Pin clair dore
                case WoodSpecies.Chene:        return new Color(0.84f, 0.58f, 0.28f, 0.74f); // Chene moyen chaud
                case WoodSpecies.Hetre:        return new Color(0.94f, 0.68f, 0.44f, 0.72f); // Hetre rose-blond
                case WoodSpecies.Noyer:        return new Color(0.54f, 0.32f, 0.18f, 0.78f); // Noyer fonce noble
                case WoodSpecies.Bouleau:      return new Color(0.96f, 0.90f, 0.72f, 0.72f); // Bouleau creme clair
                case WoodSpecies.Contreplaque: return new Color(0.88f, 0.74f, 0.50f, 0.72f); // Contreplaque
                case WoodSpecies.BoisExotique: return new Color(0.84f, 0.36f, 0.20f, 0.76f); // Bois exotique rouge
                case WoodSpecies.Verre:        return new Color(0.36f, 0.92f, 1.00f, 0.58f); // Verre translucide cyan
                default:                       return new Color(0.90f, 0.72f, 0.44f, 0.72f);
            }
        }

        private static bool IsFasteningTool(WorkshopToolType tool)
        {
            return tool == WorkshopToolType.Colle
                || tool == WorkshopToolType.Visseuse
                || tool == WorkshopToolType.Tournevis
                || tool == WorkshopToolType.Marteau;
        }

        private static bool DoesPieceMatchStep(WoodCraftPiece piece, FurniturePartRequirement step)
        {
            if (piece == null) return false;
            bool isGlassPiece = piece.Data != null && piece.Data.species == WoodSpecies.Verre;
            if (step.Category == CraftPartCategory.PlaqueDeVerre) return isGlassPiece;
            if (isGlassPiece) return false;
            // Accepte toute piece bois decoupee/faconnee pour l'etape bois en cours (recompense la bonne essence en bonus prix!)
            return true;
        }

        private void ReturnAllGuidedPiecesToTable()
        {
            Transform anchor = tabletopAnchor != null ? tabletopAnchor : transform;
            if (_pendingUnfastenedPiece != null)
            {
                _solidFixedPieces.Add(_pendingUnfastenedPiece);
                _pendingUnfastenedPiece = null;
            }
            for (int i = 0; i < _solidFixedPieces.Count; i++)
            {
                WoodCraftPiece p = _solidFixedPieces[i];
                if (p == null) continue;
                p.transform.SetParent(null, true);
                p.transform.position = anchor.TransformPoint(new Vector3((i - 1.5f) * 0.34f, 0.08f, -0.35f));
                if (p.Rb != null) { p.Rb.isKinematic = false; p.Rb.useGravity = true; }
                if (!_freeTablePieces.Contains(p)) _freeTablePieces.Add(p);
            }
            _solidFixedPieces.Clear();
        }

        private void DetachPieceFromPlayer(WoodCraftPiece piece, FPSInteractionController player)
        {
            if (player != null)
            {
                FPSHandGripController grip = player.GetComponent<FPSHandGripController>();
                if (grip != null) grip.DetachForPlacement(piece.gameObject);
                player.ClearHeldReferenceOnly(piece.gameObject);
            }
        }

        private void PruneFreePieces()
        {
            Transform anchor = tabletopAnchor != null ? tabletopAnchor : transform;
            for (int i = _freeTablePieces.Count - 1; i >= 0; i--)
            {
                WoodCraftPiece p = _freeTablePieces[i];
                if (p == null || p.IsSnapped) { _freeTablePieces.RemoveAt(i); continue; }
                Vector3 local = anchor.InverseTransformPoint(p.transform.position);
                if (Mathf.Abs(local.x) > 1.45f || Mathf.Abs(local.z) > 0.85f || local.y < -0.25f || local.y > 0.90f)
                    _freeTablePieces.RemoveAt(i);
            }
        }

        private void RefreshTableLabel()
        {
            if (tableStatusLabel == null) return;
            if (IsGuidedActive && CurrentStepRequirement.HasValue)
            {
                FurniturePartRequirement step = CurrentStepRequirement.Value;
                string sp = WoodData.GetDisplayName(step.RequiredSpecies);
                string line3 = CurrentState == ProgressiveStepState.AwaitingFastening
                    ? "FIXER AVEC COLLE OU VISSEUSE [E]"
                    : $"BOIS : {sp.ToUpperInvariant()} | {step.CutHint}";
                tableStatusLabel.text = $"{ActiveBlueprint.DisplayName}\nETAPE {CurrentStepIndex + 1}/{TotalSteps} : {step.Label}\n{line3}";
            }
            else
            {
                int fc = FreePlacedPieceCount;
                tableStatusLabel.text = fc >= 2
                    ? $"TABLE DE MONTAGE (MODE LIBRE)\n{fc} PIECES POSEES — [E] ASSEMBLER"
                    : "TABLE DE MONTAGE & ETABLI\nMODE LIBRE (AUCUN PLAN SUR PUPITRE)";
            }
        }
    }
}

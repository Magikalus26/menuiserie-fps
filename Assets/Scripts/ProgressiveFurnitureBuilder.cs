using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    public enum ProgressiveStepState
    {
        FreeModeNoPlan = 0,     // Aucun plan sur le pupitre : plateau 100 % vide & libre!
        AwaitingPiece = 1,      // Seule la vraie forme 3D fantome de l'etape en cours est affichee sur la table
        AwaitingFastening = 2   // Piece posee & aimantee -> attendre action Colle a bois ou Visseuse [E]
    }

    /// <summary>
    /// Montage progressif etape par etape 100 % diegetique sur Atelier_Table_Montage_Etabli :
    /// 1) VRAIE FORME 3D DU FANTOME (fini le rectangle violet generique!) :
    ///    Utilise directement les MeshFilter.sharedMesh des vraies sous-pieces Blender deja en memoire
    ///    (pieds tournes cylindriques, poutres chanfreinees, traverses, plateaux, tiroirs de commode/bureau,
    ///    portes d'armoire, vitres) avec un materiau holographique bleu-vert translucide serialise (0 % magenta WebGL!).
    /// 2) PROJECTION CIBLE SUR LE BOIS BRUT :
    ///    Lorsqu'un morceau de bois brut est approche ou pose sur la machine de faconnage, projette la
    ///    vraie forme 3D cible directement sur le bois brut avec les pointilles de taille.
    /// 3) VERIFICATION D'EQUIPEMENT (AtelierEquipmentChecker) :
    ///    - Si la machine/outil est installe dans l'atelier -> halo vert sur la vraie machine.
    ///    - Si MANQUANT -> AUCUN halo vert fantome dans le vide + alerte ROUGE sur PupitreStepGuideUI!
    /// 4) Optimisation 60 FPS iPhone 16e : reutilisation directe de sharedMesh (zero duplication),
    ///    1 a 2 draw calls max pour le fantome actif, rafraichissement UI uniquement au changement d'etape!
    /// </summary>
    public class ProgressiveFurnitureBuilder : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static ProgressiveFurnitureBuilder Instance { get; private set; }

        [Header("References Table de Montage")]
        public GameObject[] furniturePrefabs = new GameObject[10];
        public Transform tabletopAnchor;
        public Transform outputSpawnPoint;
        public TextMesh tableStatusLabel;

        [Header("Materiaux Holographiques Serialises (Garanti inclus WebGL — Zero Violet!)")]
        public Material holoGhostMaterial;
        public Material dashGreenMaterial;
        public Material dashWhiteMaterial;
        public Material fastenGoldMaterial;

        [Header("Vrais Meshes 3D Blender (sharedMesh en memoire — Zero duplication!)")]
        public Mesh meshPiedTourne;
        public Mesh meshBarreauTourne;
        public Mesh meshPoutreCarree;
        public Mesh meshTraverse;
        public Mesh meshTasseau;
        public Mesh meshTablette;
        public Mesh meshPanneauLarge;
        public Mesh meshPlaqueVerre;
        public Mesh meshCommodeTiroir;
        public Mesh meshBureauTiroir;
        public Mesh meshArmoirePorteG;
        public Mesh meshArmoirePorteD;

        [Header("Parametres Surbrillance Atelier")]
        public Vector3 workshopCenter = new Vector3(0f, 0.5f, 0.5f);
        public float workshopScanRadius = 9.5f;

        public ProgressiveStepState CurrentState { get; private set; } = ProgressiveStepState.FreeModeNoPlan;
        public FurnitureBlueprintDef ActiveBlueprint { get; private set; }
        public int CurrentStepIndex { get; private set; } = -1;
        public int TotalSteps => ActiveBlueprint != null && ActiveBlueprint.Parts != null ? ActiveBlueprint.Parts.Length : 0;
        public bool IsGuidedActive => ActiveBlueprint != null && CurrentState != ProgressiveStepState.FreeModeNoPlan;
        public int ActiveGhostMeshCount { get; private set; }
        public string ActiveGhostMeshName { get; private set; } = "";
        public int SolidCompletedStepCount => _solidFixedPieces.Count;
        public int HighlightedRackStockCount { get; private set; }
        public string ActiveBlinkingMachineName { get; private set; } = "";
        public EquipmentCheckResult CurrentEquipmentCheck { get; private set; }
        public CraftMethodMode CurrentCraftMethod { get; private set; } = CraftMethodMode.MachineAtelier;
        public string LastRejectionMessage { get; private set; } = "";
        public bool IsRawWoodOverlayActive => _rawWoodOverlayNode != null && _rawWoodOverlayNode.activeSelf;
        public int FreePlacedPieceCount { get { PruneFreePieces(); return _freeTablePieces.Count; } }

        private bool[] _stepCompleted = System.Array.Empty<bool>();
        private float _rejectionDisplayTimer;

        public FurniturePartRequirement? CurrentStepRequirement
        {
            get
            {
                if (ActiveBlueprint == null || CurrentStepIndex < 0 || CurrentStepIndex >= TotalSteps)
                    return null;
                return ActiveBlueprint.Parts[CurrentStepIndex];
            }
        }

        // Pool minimal de 2 sous-meshes reels 3D reutilises (ex: 2 pieds tournes / 1 tiroir / 1 porte / 1 plateau)
        private const int MaxActiveGhostParts = 2;
        private readonly GameObject[] _ghostPartGos = new GameObject[MaxActiveGhostParts];
        private readonly MeshFilter[] _ghostPartMfs = new MeshFilter[MaxActiveGhostParts];
        private readonly MeshRenderer[] _ghostPartMrs = new MeshRenderer[MaxActiveGhostParts];

        // Fantome de la forme cible superpose sur le bois brut tenu ou pose sur machine
        private GameObject _rawWoodOverlayNode;
        private MeshFilter _rawWoodOverlayMf;
        private MeshRenderer _rawWoodOverlayMr;

        private GameObject _fastenJunctionMarker;
        private Renderer _fastenJunctionRenderer;
        private WoodCraftPiece _pendingUnfastenedPiece;
        private readonly List<WoodCraftPiece> _solidFixedPieces = new List<WoodCraftPiece>();
        private readonly List<WoodCraftPiece> _freeTablePieces = new List<WoodCraftPiece>();

        // Pool pre-alloue de 16 pointilles autour du fantome d'etape (ZERO GC par frame!)
        private const int GhostDashPoolSize = 16;
        private readonly GameObject[] _ghostDashPool = new GameObject[GhostDashPoolSize];

        private Material _runtimeHoloMat;
        private Material _runtimeDashGreenMat;
        private Material _runtimeDashWhiteMat;
        private Material _runtimeFastenGoldMat;
        private readonly Dictionary<WoodSpecies, Material> _speciesHoloMats = new Dictionary<WoodSpecies, Material>();
        private readonly Dictionary<WoodSpecies, Texture> _speciesWoodTextures = new Dictionary<WoodSpecies, Texture>();

        private readonly List<Renderer> _goldHighlightedRackRenderers = new List<Renderer>(16);
        private readonly List<Renderer> _greenBlinkingMachineRenderers = new List<Renderer>(12);
        private MaterialPropertyBlock _mpb;
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");
        private float _pulseTimer;
        private FPSInteractionController _cachedFps;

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

            EnsureSafeMaterials();
            AutoDiscoverFurnitureSubMeshesIfMissing();
            BuildReusableGhostAndDashPool();
            if (GetComponent<UnifiedWoodworkingPipeline>() == null)
                gameObject.AddComponent<UnifiedWoodworkingPipeline>();
            ClearToFreeMode();
        }

        private bool _subscribedCareer;

        private void OnEnable()
        {
            TrySubscribeCareer();
        }

        private void Start()
        {
            TrySubscribeCareer();
        }

        private void TrySubscribeCareer()
        {
            if (!_subscribedCareer && CareerProgressionManager.Instance != null)
            {
                CareerProgressionManager.Instance.OnCareerChanged += OnEquipmentAvailabilityChanged;
                _subscribedCareer = true;
            }
        }

        private void OnDisable()
        {
            if (_subscribedCareer && CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged -= OnEquipmentAvailabilityChanged;
            _subscribedCareer = false;
        }

        private void OnDestroy()
        {
            ClearRackAndMachineHighlights();
            if (Instance == this) Instance = null;
        }

        private void OnEquipmentAvailabilityChanged()
        {
            if (!IsGuidedActive) return;
            RefreshRackAndMachineGuides();
            PupitreStepGuideUI.Instance?.RefreshStepGuide();
            RefreshTableLabel();
        }

        public bool IsStepCompleted(int idx)
        {
            return IsGuidedActive && _stepCompleted != null && idx >= 0 && idx < _stepCompleted.Length && _stepCompleted[idx];
        }

        public bool DoesPieceMatchCurrentStep(WoodCraftPiece piece)
        {
            if (!IsGuidedActive || !CurrentStepRequirement.HasValue || piece == null) return false;
            return DoesPieceMatchStepStrict(piece, CurrentStepRequirement.Value, out _);
        }

        /// <summary>
        /// Bouton physique "ANNULER LA DERNIERE PIECE" sur le pupitre :
        /// detache la derniere piece posee (en attente de fixation) ou la derniere piece fixee solide
        /// et la repose librement sur l'etabli pour permettre au joueur de corriger une erreur!
        /// </summary>
        public bool UndoLastPlacedOrFixedPiece()
        {
            if (!IsGuidedActive) return false;

            Transform anchor = tabletopAnchor != null ? tabletopAnchor : transform;
            WoodCraftPiece returnedPiece = null;

            if (_pendingUnfastenedPiece != null)
            {
                returnedPiece = _pendingUnfastenedPiece;
                _pendingUnfastenedPiece = null;
                CurrentState = ProgressiveStepState.AwaitingPiece;
                if (_fastenJunctionMarker != null) _fastenJunctionMarker.SetActive(false);
            }
            else if (_solidFixedPieces.Count > 0)
            {
                int lastIdx = _solidFixedPieces.Count - 1;
                returnedPiece = _solidFixedPieces[lastIdx];
                _solidFixedPieces.RemoveAt(lastIdx);

                CurrentStepIndex = Mathf.Max(0, CurrentStepIndex - 1);
                if (_stepCompleted != null && CurrentStepIndex < _stepCompleted.Length)
                    _stepCompleted[CurrentStepIndex] = false;
                CurrentState = ProgressiveStepState.AwaitingPiece;
                if (_fastenJunctionMarker != null) _fastenJunctionMarker.SetActive(false);
            }

            if (returnedPiece == null) return false;

            returnedPiece.transform.SetParent(null, true);
            returnedPiece.transform.position = anchor.TransformPoint(new Vector3(-0.78f, 0.08f, -0.34f));
            returnedPiece.transform.rotation = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);
            if (returnedPiece.Rb != null)
            {
                returnedPiece.Rb.isKinematic = false;
                returnedPiece.Rb.useGravity = true;
                returnedPiece.Rb.linearVelocity = Vector3.zero;
                returnedPiece.Rb.angularVelocity = Vector3.zero;
            }
            if (!_freeTablePieces.Contains(returnedPiece))
                _freeTablePieces.Add(returnedPiece);

            LastRejectionMessage = "";
            _rejectionDisplayTimer = 0f;
            ShowCurrentStepReal3DGhost();
            RefreshRackAndMachineGuides();
            PupitreStepGuideUI.Instance?.RefreshStepGuide();
            ManualWorkbenchSlot.Instance?.SyncToActiveBlueprintStep();
            ContactSurfaceAssembler.Instance?.EvaluateContactState();
            RefreshTableLabel();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, returnedPiece.transform.position, 0.72f);
            return true;
        }

        public string GetExpectedPartId(int stepIdx)
        {
            if (ActiveBlueprint == null || stepIdx < 0 || stepIdx >= TotalSteps) return "";
            return $"{ActiveBlueprint.Id}_step_{stepIdx}";
        }

        public string GetExpectedPartIdForCurrentStep() => GetExpectedPartId(CurrentStepIndex);

        public void OnCraftMethodChanged(CraftMethodMode mode)
        {
            CurrentCraftMethod = mode;
            if (!IsGuidedActive) return;
            RefreshRackAndMachineGuides();
            ManualWorkbenchSlot.Instance?.SyncToActiveBlueprintStep();
            RefreshTableLabel();
        }

        /// <summary>
        /// Partage le meme mesh 3D et le meme materiau holographique en cache avec Atelier_Etabli_Faconnage_Manuel
        /// (0 allocation memoire par frame -> 60 FPS constants iPhone 16e!).
        /// </summary>
        public void GetSharedStepDemoVisuals(
            FurniturePartRequirement step,
            out Mesh mesh, out Material holoMat, out Quaternion localRot, out Vector3 targetSize)
        {
            ResolveStepRealMesh(step, out mesh, out localRot, out _);
            holoMat = GetOrCreateSpeciesHoloMaterial(step.RequiredSpecies);
            targetSize = step.GhostLocalSize;
        }

        public WoodCraftPiece GetFirstRawWoodOnWorkbench()
        {
            PruneFreePieces();
            for (int i = 0; i < _freeTablePieces.Count; i++)
                if (_freeTablePieces[i] != null && !_freeTablePieces[i].IsSnapped)
                    return _freeTablePieces[i];
            return null;
        }

        /// <summary>
        /// Demarre le montage progressif etape par etape quand un plan est pose sur Atelier_Pupitre_Plan.
        /// N'affiche QUE la vraie forme 3D de l'etape 1 (jamais de rectangle violet generique!).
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
            _stepCompleted = new bool[blueprint.Parts.Length];
            CurrentState = ProgressiveStepState.AwaitingPiece;
            LastRejectionMessage = "";
            _rejectionDisplayTimer = 0f;
            if (PupitreMethodSelector.Instance != null)
                CurrentCraftMethod = PupitreMethodSelector.Instance.CurrentMode;

            CacheWorkshopWoodTextures();
            ShowCurrentStepReal3DGhost();
            RefreshRackAndMachineGuides();
            PupitreStepGuideUI.Instance?.RefreshStepGuide();
            ManualWorkbenchSlot.Instance?.SyncToActiveBlueprintStep();
            RefreshTableLabel();
        }

        public void ClearToFreeMode()
        {
            ReturnAllGuidedPiecesToTable();
            ActiveBlueprint = null;
            CurrentStepIndex = -1;
            _stepCompleted = System.Array.Empty<bool>();
            CurrentState = ProgressiveStepState.FreeModeNoPlan;
            _pendingUnfastenedPiece = null;
            CurrentEquipmentCheck = default;
            LastRejectionMessage = "";
            _rejectionDisplayTimer = 0f;

            HideActiveGhostAndDashes();
            if (_rawWoodOverlayNode != null) _rawWoodOverlayNode.SetActive(false);
            if (_fastenJunctionMarker != null) _fastenJunctionMarker.SetActive(false);
            ClearRackAndMachineHighlights();
            PupitreStepGuideUI.Instance?.RefreshStepGuide();
            ManualWorkbenchSlot.Instance?.SyncToActiveBlueprintStep();
            RefreshTableLabel();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (_cachedFps == null) _cachedFps = FindAnyObjectByType<FPSInteractionController>();
            WorkshopToolType tool = _cachedFps != null && _cachedFps.EquippedTool != null ? _cachedFps.EquippedTool.toolType : WorkshopToolType.None;

            if (IsGuidedActive && CurrentStepRequirement.HasValue)
            {
                FurniturePartRequirement step = CurrentStepRequirement.Value;
                string spName = WoodData.GetDisplayName(step.RequiredSpecies);

                if (CurrentState == ProgressiveStepState.AwaitingFastening)
                {
                    if (IsFasteningTool(tool))
                        return $"FIXER ETAPE {CurrentStepIndex + 1}/{TotalSteps} ({step.Label.ToUpperInvariant()}) [{tool.ToString().ToUpperInvariant()} — F / TRAVAILLER]";
                    return $"PRENDRE COLLE A BOIS OU VISSEUSE + [F] POUR FIXER ({step.Label.ToUpperInvariant()})";
                }

                if (heldWood != null && !heldWood.IsSnapped)
                {
                    if (DoesPieceMatchStepStrict(heldWood, step, out string reason))
                    {
                        if (ContactSurfaceAssembler.Instance != null && !ContactSurfaceAssembler.Instance.IsOrientationAligned)
                            return "PIVOTER LA PIECE (R / PIVOTER 90°) POUR ILLUMINER LA SURFACE VERTE";
                        return $"POSER {step.Label.ToUpperInvariant()} SUR SURFACE VERTE (ETAPE {CurrentStepIndex + 1}/{TotalSteps}) [E]";
                    }
                    if (!heldWood.isCraftedPiece)
                        return "FACONNER CE BOIS SUR L'ETABLI MANUEL AVANT DE L'ASSEMBLER !";
                    return $"{reason.ToUpperInvariant()}";
                }

                if (!CurrentEquipmentCheck.IsAvailable && CurrentEquipmentCheck.IsMachine)
                    return $"ALERTE : {CurrentEquipmentCheck.DisplayName.ToUpperInvariant()} MANQUANT (MAGASIN BRICO OU OUTILS A MAIN)";

                return $"ETAPE {CurrentStepIndex + 1}/{TotalSteps} : {step.Label.ToUpperInvariant()} ({spName.ToUpperInvariant()}) -> {CurrentEquipmentCheck.DisplayName.ToUpperInvariant()}";
            }

            if (heldWood != null && !heldWood.IsSnapped)
                return $"POSER {heldWood.GetDisplayLabel().ToUpperInvariant()} SUR L'ETABLI (MODE LIBRE) [E]";

            int freeCount = FreePlacedPieceCount;
            if (freeCount >= 2)
                return $"ASSEMBLER CREATION LIBRE ({freeCount} PIECES) [E]";

            return "TABLE DE MONTAGE & ETABLI (MODE LIBRE — POSEZ BOIS OU PLAN)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (IsGuidedActive && CurrentState == ProgressiveStepState.AwaitingFastening)
            {
                WorkshopToolType tool = player != null && player.EquippedTool != null ? player.EquippedTool.toolType : WorkshopToolType.None;
                if (IsFasteningTool(tool))
                    return TryFastenCurrentPiece(player, tool);

                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.6f);
                return true;
            }

            if (IsGuidedActive && CurrentState == ProgressiveStepState.AwaitingPiece && heldWood != null && !heldWood.IsSnapped)
            {
                // Table de Montage strictement dediee aux pieces DEJA TAILLEES (le bois brut va sur Atelier_Etabli_Faconnage_Manuel!)
                if (TryPlacePieceIntoCurrentStep(heldWood, player))
                    return true;

                LastRejectionMessage = !heldWood.isCraftedPiece
                    ? "Faconnez d'abord ce bois sur l'Etabli Manuel !"
                    : LastRejectionMessage;
                _rejectionDisplayTimer = 3.5f;
                RefreshTableLabel();
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.7f);
                return true;
            }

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

        public bool TryPlacePieceIntoCurrentStep(WoodCraftPiece piece, FPSInteractionController player = null)
        {
            // Verrou #2 : 1 seule piece par etape (refuse si deja en attente de fixation ou etape deja verrouillee!)
            if (!IsGuidedActive || CurrentState != ProgressiveStepState.AwaitingPiece || piece == null || piece.IsSnapped)
                return false;
            if (!CurrentStepRequirement.HasValue) return false;
            if (_stepCompleted != null && CurrentStepIndex < _stepCompleted.Length && _stepCompleted[CurrentStepIndex])
                return false;

            // Verrou #1 : verification stricte de conformite (bois taille selon pointilles rouges + bon piecePartId!)
            FurniturePartRequirement step = CurrentStepRequirement.Value;
            if (!DoesPieceMatchStepStrict(piece, step, out string rejectReason))
            {
                LastRejectionMessage = rejectReason;
                _rejectionDisplayTimer = 3.5f;
                RefreshTableLabel();
                return false;
            }

            LastRejectionMessage = "";
            _rejectionDisplayTimer = 0f;
            DetachPieceFromPlayer(piece, player);
            ManualWorkbenchSlot.Instance?.NotifyPiecePickedUp(piece);
            piece.isHeld = false;
            piece.AssignedSlotIndex = CurrentStepIndex;
            _pendingUnfastenedPiece = piece;
            CurrentState = ProgressiveStepState.AwaitingFastening;

            Transform anchor = tabletopAnchor != null ? tabletopAnchor : transform;
            if (piece.Rb != null)
            {
                if (!piece.Rb.isKinematic)
                {
                    piece.Rb.linearVelocity = Vector3.zero;
                    piece.Rb.angularVelocity = Vector3.zero;
                }
                piece.Rb.useGravity = false;
                piece.Rb.isKinematic = true;
            }
            // Alignement au millimetre pres sur l'emplacement exact du fantome de l'etape (jamais de travers!)
            // Si la piece a ete taillee a plat sur X mais correspond a un pied/dossier vertical, redresse-la automatiquement!
            piece.transform.SetParent(anchor, false);
            piece.transform.localPosition = step.GhostLocalPos + new Vector3(0f, 0.015f, 0f);
            Quaternion snapRot = Quaternion.identity;
            VoxelWoodBlock snappedVwb = piece.GetComponent<VoxelWoodBlock>();
            if (snappedVwb != null && snappedVwb.IsInitialized)
            {
                Vector3 curSz = snappedVwb.GetCurrentPhysicalSizeMeters();
                if (step.GhostLocalSize.y > Mathf.Max(step.GhostLocalSize.x, step.GhostLocalSize.z) * 1.35f && curSz.x > curSz.y * 1.25f)
                    snapRot = Quaternion.Euler(0f, 0f, 90f); // Redresse les pieds verticalement!
                else if (step.GhostLocalSize.y > step.GhostLocalSize.z * 1.6f && curSz.z > curSz.y * 1.25f)
                    snapRot = Quaternion.Euler(90f, 0f, 0f); // Redresse le dossier verticalement!
            }
            piece.transform.localRotation = snapRot;

            HideActiveGhostAndDashes();
            if (_rawWoodOverlayNode != null) _rawWoodOverlayNode.SetActive(false);
            ShowFastenJunctionMarker(step);

            RefreshRackAndMachineGuides();
            PupitreStepGuideUI.Instance?.RefreshStepGuide();
            ManualWorkbenchSlot.Instance?.SyncToActiveBlueprintStep();
            RefreshTableLabel();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, piece.transform.position, 0.82f);
            return true;
        }

        public bool TryFastenCurrentPiece(FPSInteractionController player, WorkshopToolType toolUsed)
        {
            if (!IsGuidedActive || CurrentState != ProgressiveStepState.AwaitingFastening || _pendingUnfastenedPiece == null)
                return false;
            if (!IsFasteningTool(toolUsed)) return false;

            if (player != null)
            {
                player.handsAttachment?.TriggerToolAction(toolUsed);
                player.EquippedTool?.TriggerHammerSwing();
            }

            AudioClip clip = toolUsed == WorkshopToolType.Visseuse
                ? WorkshopAudioSynthesizer.DrillLoopClip
                : WorkshopAudioSynthesizer.WoodSnapClip;
            AudioSource.PlayClipAtPoint(clip, _pendingUnfastenedPiece.transform.position, 0.85f);

            // Verrou #2 : marque definitivement cette etape comme verrouillee (impossible d'empiler d'autres planches!)
            if (_stepCompleted != null && CurrentStepIndex >= 0 && CurrentStepIndex < _stepCompleted.Length)
                _stepCompleted[CurrentStepIndex] = true;

            WoodCraftPiece fixedPiece = _pendingUnfastenedPiece;
            _pendingUnfastenedPiece = null;
            _solidFixedPieces.Add(fixedPiece);

            if (_fastenJunctionMarker != null) _fastenJunctionMarker.SetActive(false);

            CurrentStepIndex++;
            // Verrou #3 : finalisation automatique des que la derniere etape est fixee!
            if (CurrentStepIndex >= TotalSteps)
            {
                FinalizeCompletedFurniture();
            }
            else
            {
                CurrentState = ProgressiveStepState.AwaitingPiece;
                ShowCurrentStepReal3DGhost();
                RefreshRackAndMachineGuides();
                PupitreStepGuideUI.Instance?.RefreshStepGuide();
                ManualWorkbenchSlot.Instance?.SyncToActiveBlueprintStep();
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

            CurrentStepIndex = 0;
            _stepCompleted = new bool[def.Parts.Length];
            CurrentState = ProgressiveStepState.AwaitingPiece;
            ShowCurrentStepReal3DGhost();
            RefreshRackAndMachineGuides();
            PupitreStepGuideUI.Instance?.RefreshStepGuide();
            ManualWorkbenchSlot.Instance?.SyncToActiveBlueprintStep();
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
        // VRAIS MESHES 3D BLENDER (ZERO RECTANGLE VIOLET!) + OVERLAY BOIS BRUT
        // =========================================================================
        private void Update()
        {
            if (!IsGuidedActive) return;

            if (_rejectionDisplayTimer > 0f)
            {
                _rejectionDisplayTimer -= Time.deltaTime;
                if (_rejectionDisplayTimer <= 0f)
                {
                    LastRejectionMessage = "";
                    RefreshTableLabel();
                }
            }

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

            UpdateRawWoodTargetOverlay();
        }

        /// <summary>
        /// Si un morceau de bois brut est tenu/approche pres de la machine ou pose sur une machine active,
        /// superpose la vraie forme 3D cible directement sur ce bois brut!
        /// </summary>
        private void UpdateRawWoodTargetOverlay()
        {
            if (_rawWoodOverlayNode == null || CurrentState != ProgressiveStepState.AwaitingPiece || !CurrentStepRequirement.HasValue)
            {
                if (_rawWoodOverlayNode != null && _rawWoodOverlayNode.activeSelf)
                    _rawWoodOverlayNode.SetActive(false);
                return;
            }

            WoodCraftPiece rawWood = null;
            if (_cachedFps == null) _cachedFps = FindAnyObjectByType<FPSInteractionController>();
            if (_cachedFps != null && _cachedFps.HeldObject != null)
            {
                WoodCraftPiece held = _cachedFps.HeldObject.GetComponent<WoodCraftPiece>();
                if (held != null && !held.IsSnapped) rawWood = held;
            }
            if (rawWood == null && WoodLatheMachine.Instance != null && WoodLatheMachine.Instance.MountedBeam != null)
                rawWood = WoodLatheMachine.Instance.MountedBeam;
            if (rawWood == null && CNCMachine.Instance != null && CNCMachine.Instance.MountedPiece != null)
                rawWood = CNCMachine.Instance.MountedPiece;

            if (rawWood == null)
            {
                if (_rawWoodOverlayNode.activeSelf) _rawWoodOverlayNode.SetActive(false);
                return;
            }

            FurniturePartRequirement step = CurrentStepRequirement.Value;
            ResolveStepRealMesh(step, out Mesh realMesh, out Quaternion meshLocalRot, out bool isPairedLegs);
            if (realMesh == null)
            {
                _rawWoodOverlayNode.SetActive(false);
                return;
            }

            _rawWoodOverlayNode.SetActive(true);
            _rawWoodOverlayMf.sharedMesh = realMesh;
            _rawWoodOverlayMr.sharedMaterial = GetOrCreateSpeciesHoloMaterial(step.RequiredSpecies);

            // Aligne la forme cible directement au centre du bois brut tenu/monte
            BoxCollider bc = rawWood.GetComponent<BoxCollider>();
            Vector3 woodSize = bc != null ? Vector3.Scale(bc.size, rawWood.transform.lossyScale) : new Vector3(0.70f, 0.08f, 0.14f);
            Vector3 targetFit = new Vector3(
                Mathf.Clamp(woodSize.x * 0.78f, 0.06f, 0.90f),
                Mathf.Clamp(woodSize.y * 0.96f, 0.04f, 0.45f),
                Mathf.Clamp(woodSize.z * 0.96f, 0.04f, 0.45f));

            _rawWoodOverlayNode.transform.SetPositionAndRotation(rawWood.transform.position, rawWood.transform.rotation * meshLocalRot);
            _rawWoodOverlayNode.transform.localScale = ComputeFitScaleForMesh(realMesh, targetFit);
        }

        private void EnsureSafeMaterials()
        {
            // Utilise en priorite les materiaux serialises dans la scene (garantis inclus dans le build WebGL — ZERO VIOLET!)
            if (holoGhostMaterial != null)
            {
                _runtimeHoloMat = holoGhostMaterial;
            }
            else
            {
                Shader sh = Shader.Find("MenuiserieFPS/BlueprintHaloMobile")
                         ?? Shader.Find("Universal Render Pipeline/Unlit")
                         ?? Shader.Find("Universal Render Pipeline/Lit");
                _runtimeHoloMat = new Material(sh) { name = "Mat_StepGhost_HoloFallback", enableInstancing = true };
                _runtimeHoloMat.SetColor("_BaseColor", new Color(0.14f, 0.88f, 0.84f, 0.62f));
            }

            _runtimeDashGreenMat = dashGreenMaterial != null ? dashGreenMaterial : MakeCloneColor(_runtimeHoloMat, "Mat_DashGreen", new Color(0.18f, 1.0f, 0.48f, 0.96f));
            _runtimeDashWhiteMat = dashWhiteMaterial != null ? dashWhiteMaterial : MakeCloneColor(_runtimeHoloMat, "Mat_DashWhite", new Color(1.0f, 1.0f, 1.0f, 0.96f));
            _runtimeFastenGoldMat = fastenGoldMaterial != null ? fastenGoldMaterial : MakeCloneColor(_runtimeHoloMat, "Mat_FastenGold", new Color(1.0f, 0.78f, 0.16f, 0.86f));
        }

        private static Material MakeCloneColor(Material src, string name, Color col)
        {
            Material m = new Material(src) { name = name, enableInstancing = true };
            m.SetColor("_BaseColor", col);
            return m;
        }

        private void AutoDiscoverFurnitureSubMeshesIfMissing()
        {
            if (furniturePrefabs == null) return;
            // Extrait automatiquement les sous-meshes de tiroirs & portes des prefabs deja charges en memoire si non assignes!
            if (meshCommodeTiroir == null && furniturePrefabs.Length > 5 && furniturePrefabs[5] != null)
                meshCommodeTiroir = FindSubMeshByName(furniturePrefabs[5], "Commode_Tiroir_1");
            if (meshBureauTiroir == null && furniturePrefabs.Length > 6 && furniturePrefabs[6] != null)
                meshBureauTiroir = FindSubMeshByName(furniturePrefabs[6], "Bureau_Tiroir_1");
            if (meshArmoirePorteG == null && furniturePrefabs.Length > 8 && furniturePrefabs[8] != null)
                meshArmoirePorteG = FindSubMeshByName(furniturePrefabs[8], "Meuble_09_Porte_G");
            if (meshArmoirePorteD == null && furniturePrefabs.Length > 8 && furniturePrefabs[8] != null)
                meshArmoirePorteD = FindSubMeshByName(furniturePrefabs[8], "Meuble_09_Porte_D");
        }

        private static Mesh FindSubMeshByName(GameObject root, string childName)
        {
            if (root == null) return null;
            foreach (MeshFilter mf in root.GetComponentsInChildren<MeshFilter>(true))
                if (mf.gameObject.name == childName && mf.sharedMesh != null)
                    return mf.sharedMesh;
            return null;
        }

        private void BuildReusableGhostAndDashPool()
        {
            Transform anchor = tabletopAnchor != null ? tabletopAnchor : transform;

            for (int i = 0; i < MaxActiveGhostParts; i++)
            {
                GameObject go = new GameObject($"ProgressiveStep_Real3DGhost_{i}");
                go.transform.SetParent(anchor, false);
                MeshFilter mf = go.AddComponent<MeshFilter>();
                MeshRenderer mr = go.AddComponent<MeshRenderer>();
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                mr.sharedMaterial = _runtimeHoloMat;
                go.SetActive(false);

                _ghostPartGos[i] = go;
                _ghostPartMfs[i] = mf;
                _ghostPartMrs[i] = mr;
            }

            // Overlay de la vraie forme cible sur le bois brut tenu ou sur machine
            _rawWoodOverlayNode = new GameObject("ProgressiveStep_RawWoodTargetGhost");
            _rawWoodOverlayNode.transform.SetParent(transform, false);
            _rawWoodOverlayMf = _rawWoodOverlayNode.AddComponent<MeshFilter>();
            _rawWoodOverlayMr = _rawWoodOverlayNode.AddComponent<MeshRenderer>();
            _rawWoodOverlayMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _rawWoodOverlayMr.receiveShadows = false;
            _rawWoodOverlayMr.sharedMaterial = _runtimeHoloMat;
            _rawWoodOverlayNode.SetActive(false);

            // Repere lumineux dore de jonction pour Visseuse / Colle a bois
            _fastenJunctionMarker = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            _fastenJunctionMarker.name = "ProgressiveStep_FastenJunction";
            Destroy(_fastenJunctionMarker.GetComponent<Collider>());
            _fastenJunctionMarker.transform.SetParent(anchor, false);
            _fastenJunctionRenderer = _fastenJunctionMarker.GetComponent<Renderer>();
            _fastenJunctionRenderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _fastenJunctionRenderer.receiveShadows = false;
            _fastenJunctionRenderer.sharedMaterial = _runtimeFastenGoldMat;
            _fastenJunctionMarker.SetActive(false);

            // Pool pre-alloue de 16 pointilles autour du fantome 3D actif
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
                r.sharedMaterial = (i % 2 == 0) ? _runtimeDashGreenMat : _runtimeDashWhiteMat;
                seg.SetActive(false);
                _ghostDashPool[i] = seg;
            }
        }

        private void ShowCurrentStepReal3DGhost()
        {
            if (!CurrentStepRequirement.HasValue)
            {
                HideActiveGhostAndDashes();
                return;
            }

            FurniturePartRequirement step = CurrentStepRequirement.Value;
            ResolveStepRealMesh(step, out Mesh realMesh, out Quaternion meshLocalRot, out bool isPairedLegs);
            Material ghostMat = GetOrCreateSpeciesHoloMaterial(step.RequiredSpecies);

            Vector3 baseCenter = step.GhostLocalPos + new Vector3(0f, 0.015f, 0f);
            ActiveGhostMeshName = realMesh != null ? realMesh.name : "FallbackPart";

            if (isPairedLegs && realMesh != null)
            {
                // Affiche 2 VRAIS pieds 3D (tournes cylindriques ou poutres chanfreinees) a gauche & droite (JAMAIS un gros pave!)
                bool spreadAlongX = step.GhostLocalSize.x >= step.GhostLocalSize.z;
                float halfSpan = Mathf.Max(0.10f, (spreadAlongX ? step.GhostLocalSize.x : step.GhostLocalSize.z) * 0.44f);
                float legThick = Mathf.Clamp(Mathf.Min(step.GhostLocalSize.x, step.GhostLocalSize.z), 0.045f, 0.085f);
                Vector3 singleLegSize = new Vector3(legThick, step.GhostLocalSize.y, legThick);
                Vector3 meshAxisTarget = AbsVec(Quaternion.Inverse(meshLocalRot) * singleLegSize);
                Vector3 fitScale = ComputeFitScaleForMesh(realMesh, meshAxisTarget);

                for (int i = 0; i < 2; i++)
                {
                    float sign = i == 0 ? -1f : 1f;
                    Vector3 offset = spreadAlongX ? new Vector3(sign * halfSpan, 0f, 0f) : new Vector3(0f, 0f, sign * halfSpan);
                    _ghostPartGos[i].SetActive(true);
                    _ghostPartMfs[i].sharedMesh = realMesh;
                    _ghostPartMrs[i].sharedMaterial = ghostMat;
                    _ghostPartGos[i].transform.localRotation = meshLocalRot;
                    _ghostPartGos[i].transform.localScale = fitScale;
                    Vector3 centerComp = meshLocalRot * Vector3.Scale(realMesh.bounds.center, fitScale);
                    _ghostPartGos[i].transform.localPosition = baseCenter + offset - centerComp;
                }
                ActiveGhostMeshCount = 2;
            }
            else if (realMesh != null)
            {
                Vector3 meshAxisTarget = AbsVec(Quaternion.Inverse(meshLocalRot) * step.GhostLocalSize);
                Vector3 fitScale = ComputeFitScaleForMesh(realMesh, meshAxisTarget);
                _ghostPartGos[0].SetActive(true);
                _ghostPartMfs[0].sharedMesh = realMesh;
                _ghostPartMrs[0].sharedMaterial = ghostMat;
                _ghostPartGos[0].transform.localRotation = meshLocalRot;
                _ghostPartGos[0].transform.localScale = fitScale;
                Vector3 centerComp = meshLocalRot * Vector3.Scale(realMesh.bounds.center, fitScale);
                _ghostPartGos[0].transform.localPosition = baseCenter - centerComp;

                _ghostPartGos[1].SetActive(false);
                ActiveGhostMeshCount = 1;
            }
            else
            {
                HideActiveGhostAndDashes();
                return;
            }

            RenderStepCutDashesOnGhost(step);
        }

        private void ResolveStepRealMesh(FurniturePartRequirement step, out Mesh mesh, out Quaternion localRot, out bool isPairedLegs)
        {
            mesh = null;
            localRot = Quaternion.identity;
            isPairedLegs = false;
            string lbl = step.Label ?? "";

            // 1. Vrais sous-meshes de tiroirs & portes issus directement des meubles Blender!
            if (lbl.Contains("Tiroir"))
            {
                mesh = ActiveBlueprint != null && ActiveBlueprint.Index == 6 && meshBureauTiroir != null
                    ? meshBureauTiroir
                    : (meshCommodeTiroir != null ? meshCommodeTiroir : meshPanneauLarge);
                return;
            }
            if (lbl.Contains("Porte Gauche") && meshArmoirePorteG != null) { mesh = meshArmoirePorteG; return; }
            if (lbl.Contains("Porte Droite") && meshArmoirePorteD != null) { mesh = meshArmoirePorteD; return; }

            // 2. Plaque de verre reelle
            if (step.Category == CraftPartCategory.PlaqueDeVerre || step.RequiredSpecies == WoodSpecies.Verre)
            {
                mesh = meshPlaqueVerre != null ? meshPlaqueVerre : meshPanneauLarge;
                return;
            }

            // 3. Pieds / Poteaux / Pietements -> VRAIS pieds tournes cylindriques (Tour) ou poutres chanfreinees
            if (step.Category == CraftPartCategory.PoutreOuPied && (lbl.Contains("Pied") || lbl.Contains("Poteau") || lbl.Contains("Pietement")))
            {
                bool turned = step.TurnedCylinder || step.RecommendedMachine == "TourABois" || lbl.Contains("Tourne") || lbl.Contains("Poteau");
                mesh = (turned && meshPiedTourne != null) ? meshPiedTourne : (meshPoutreCarree != null ? meshPoutreCarree : meshPiedTourne);
                isPairedLegs = !step.SingleMeshPart;
                // Aligne l'axe le plus long du mesh sur Y (vertical) si le FBX de poutre/pied est couche sur X ou Z
                if (mesh != null) localRot = ComputeAlignLongestAxisTo(mesh.bounds.size, Vector3.up);
                return;
            }

            // 4. Dossier / Barreaux tournes -> Vrai Barreau_Tourne ou Traverse/Tablette
            if (lbl.Contains("Barreau") || lbl.Contains("Dossier"))
            {
                if (step.SingleMeshPart)
                {
                    mesh = meshTablette != null ? meshTablette : (meshTraverse != null ? meshTraverse : meshTasseau);
                    if (mesh != null) localRot = Quaternion.Euler(90f, 0f, 0f);
                    isPairedLegs = false;
                }
                else
                {
                    mesh = meshBarreauTourne != null ? meshBarreauTourne : (meshTraverse != null ? meshTraverse : meshTasseau);
                    if (mesh != null) localRot = ComputeAlignLongestAxisTo(mesh.bounds.size, Vector3.up);
                    isPairedLegs = true;
                }
                return;
            }

            // 5. Traverses / Lattes / Ceinture / Longerons / Cadre -> Vraie Traverse_Bois ou Tasseau_Bois chanfreine
            if (step.Category == CraftPartCategory.TraverseOuLatte)
            {
                mesh = meshTraverse != null ? meshTraverse : (meshTasseau != null ? meshTasseau : meshTablette);
                if (mesh != null)
                {
                    Vector3 targetAxis = step.GhostLocalSize.x >= step.GhostLocalSize.z ? Vector3.right : Vector3.forward;
                    localRot = ComputeAlignLongestAxisTo(mesh.bounds.size, targetAxis);
                }
                return;
            }

            // 6. Panneaux / Plateaux / Assises / Tablettes / Etageres / Montants / Caissons -> Vrai Panneau_Large ou Tablette_Bois
            mesh = step.Category == CraftPartCategory.PanneauLargeOuCP
                ? (meshPanneauLarge != null ? meshPanneauLarge : meshTablette)
                : (meshTablette != null ? meshTablette : meshPanneauLarge);

            if (mesh != null && step.GhostLocalSize.y > Mathf.Max(step.GhostLocalSize.x, step.GhostLocalSize.z) * 1.15f)
            {
                // Montants verticaux (ex: Bibliotheque) : redresse le panneau verticalement!
                localRot = ComputeAlignLongestAxisTo(mesh.bounds.size, Vector3.up);
            }
        }

        private static Quaternion ComputeAlignLongestAxisTo(Vector3 meshSize, Vector3 desiredAxis)
        {
            Vector3 srcAxis = Vector3.right;
            if (meshSize.y >= meshSize.x && meshSize.y >= meshSize.z) srcAxis = Vector3.up;
            else if (meshSize.z >= meshSize.x && meshSize.z >= meshSize.y) srcAxis = Vector3.forward;
            return Quaternion.FromToRotation(srcAxis, desiredAxis.normalized);
        }

        private static Vector3 AbsVec(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        private static Vector3 ComputeFitScaleForMesh(Mesh mesh, Vector3 targetSize)
        {
            if (mesh == null) return targetSize;
            Vector3 sz = mesh.bounds.size;
            return new Vector3(
                sz.x > 0.001f ? targetSize.x / sz.x : 1f,
                sz.y > 0.001f ? targetSize.y / sz.y : 1f,
                sz.z > 0.001f ? targetSize.z / sz.z : 1f);
        }

        private void RenderStepCutDashesOnGhost(FurniturePartRequirement step)
        {
            Vector3 c = step.GhostLocalPos + new Vector3(0f, 0.015f, 0f);
            Vector3 half = step.GhostLocalSize * 0.5f + new Vector3(0.006f, 0.006f, 0.006f);
            int idx = 0;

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
            ActiveGhostMeshCount = 0;
            for (int i = 0; i < MaxActiveGhostParts; i++)
                if (_ghostPartGos[i] != null) _ghostPartGos[i].SetActive(false);
            for (int i = 0; i < GhostDashPoolSize; i++)
                if (_ghostDashPool[i] != null) _ghostDashPool[i].SetActive(false);
        }

        private void RefreshRackAndMachineGuides()
        {
            ClearRackAndMachineHighlights();
            if (!CurrentStepRequirement.HasValue) return;

            FurniturePartRequirement step = CurrentStepRequirement.Value;

            // 1. Surbrillance doree douce sur le rack / stock de l'essence requise dans l'atelier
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

            GameObject r1 = GameObject.Find("Ratelier_Bois");
            GameObject r2 = GameObject.Find("Ratelier_Essences_Nobles");
            if (hitRack1 && r1 != null) AddRackRenderers(r1);
            if (hitRack2 && r2 != null) AddRackRenderers(r2);
            if (!hitRack1 && !hitRack2 && r1 != null) AddRackRenderers(r1);
            HighlightedRackStockCount = _goldHighlightedRackRenderers.Count;

            // 2. Controle REEL de presence selon la methode choisie au pupitre (MODE MACHINE vs MODE OUTILS MANUELS)!
            CurrentCraftMethod = PupitreMethodSelector.Instance != null
                ? PupitreMethodSelector.Instance.CurrentMode
                : CraftMethodMode.MachineAtelier;
            CurrentEquipmentCheck = AtelierEquipmentChecker.CheckStepEquipment(step, CurrentState, CurrentCraftMethod);
            if (CurrentEquipmentCheck.IsAvailable && CurrentEquipmentCheck.InstalledObject != null)
            {
                ActiveBlinkingMachineName = CurrentEquipmentCheck.EquipmentKey;
                Renderer[] mRends = CurrentEquipmentCheck.InstalledObject.GetComponentsInChildren<Renderer>(false);
                int maxCount = Mathf.Min(mRends.Length, 8);
                for (int i = 0; i < maxCount; i++)
                {
                    Renderer mr = mRends[i];
                    if (mr != null && !IsGhostOrMarkerRenderer(mr))
                        _greenBlinkingMachineRenderers.Add(mr);
                }
            }
            else
            {
                ActiveBlinkingMachineName = "";
            }
        }

        private bool IsGhostOrMarkerRenderer(Renderer r)
        {
            if (r == null) return true;
            if (r == _fastenJunctionRenderer || r == _rawWoodOverlayMr) return true;
            for (int i = 0; i < MaxActiveGhostParts; i++)
                if (r == _ghostPartMrs[i]) return true;
            return false;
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

        private Material GetOrCreateSpeciesHoloMaterial(WoodSpecies species)
        {
            if (_speciesHoloMats.TryGetValue(species, out Material cached) && cached != null)
                return cached;

            // Clone a partir de _runtimeHoloMat (shader serialise garanti sur WebGL — JAMAIS de violet!)
            Material m = new Material(_runtimeHoloMat) { name = $"Mat_Real3DGhost_{species}", enableInstancing = true };
            m.SetColor("_BaseColor", GetSpeciesHologramTint(species));
            if (_speciesWoodTextures.TryGetValue(species, out Texture grainTex) && grainTex != null && m.HasProperty("_BaseMap"))
                m.SetTexture("_BaseMap", grainTex);

            _speciesHoloMats[species] = m;
            return m;
        }

        public static Color GetSpeciesHologramTint(WoodSpecies species)
        {
            // Hologramme bleu-vert translucide propre nuance selon l'essence (relief + veinage bien lisibles, ZERO violet!)
            switch (species)
            {
                case WoodSpecies.Pin:          return new Color(0.32f, 0.94f, 0.76f, 0.66f); // Turquoise clair Pin
                case WoodSpecies.Chene:        return new Color(0.20f, 0.88f, 0.82f, 0.68f); // Bleu-vert Chene
                case WoodSpecies.Hetre:        return new Color(0.26f, 0.92f, 0.78f, 0.66f); // Vert d'eau Hetre
                case WoodSpecies.Noyer:        return new Color(0.14f, 0.78f, 0.76f, 0.72f); // Sarcelle profond Noyer
                case WoodSpecies.Bouleau:      return new Color(0.36f, 0.96f, 0.86f, 0.64f); // Menthe clair Bouleau
                case WoodSpecies.Verre:        return new Color(0.38f, 0.95f, 1.00f, 0.56f); // Cyan cristal Verre
                default:                       return new Color(0.20f, 0.90f, 0.82f, 0.66f);
            }
        }

        private static bool IsFasteningTool(WorkshopToolType tool)
        {
            return tool == WorkshopToolType.Colle
                || tool == WorkshopToolType.Visseuse
                || tool == WorkshopToolType.Tournevis
                || tool == WorkshopToolType.Marteau;
        }

        private bool DoesPieceMatchStepStrict(WoodCraftPiece piece, FurniturePartRequirement step, out string rejectReason)
        {
            rejectReason = "";
            if (piece == null) { rejectReason = "Piece invalide"; return false; }

            bool isGlassPiece = piece.Data != null && piece.Data.species == WoodSpecies.Verre;
            if (step.Category == CraftPartCategory.PlaqueDeVerre)
            {
                if (isGlassPiece) return true;
                rejectReason = "Cette etape requiert une Plaque de Verre";
                return false;
            }
            if (isGlassPiece)
            {
                rejectReason = "Cette etape requiert du bois taille (pas du verre)";
                return false;
            }

            // Verrou strict #1 : une planche brute (isCraftedPiece == false) ne peut JAMAIS valider une etape!
            if (!piece.isCraftedPiece)
            {
                rejectReason = "Ce bois n'est pas encore taille selon les pointilles rouges";
                return false;
            }

            // Verifie que la piece correspond a l'etape active OU a une etape soeur identique/compatible du meme plan
            // (permet d'extraire plusieurs pieces vertes d'une meme planche et de les assembler sans blocage d'ordre!)
            string expectedId = GetExpectedPartIdForCurrentStep();
            if (!string.IsNullOrEmpty(expectedId) && !string.IsNullOrEmpty(piece.piecePartId) && piece.piecePartId != expectedId)
            {
                bool matchesSiblingStep = false;
                if (ActiveBlueprint != null && piece.piecePartId.StartsWith(ActiveBlueprint.Id + "_step_"))
                {
                    string idxStr = piece.piecePartId.Substring((ActiveBlueprint.Id + "_step_").Length);
                    if (int.TryParse(idxStr, out int pieceStepIdx) && pieceStepIdx >= 0 && pieceStepIdx < TotalSteps)
                    {
                        FurniturePartRequirement origStep = ActiveBlueprint.Parts[pieceStepIdx];
                        if (origStep.Category == step.Category && origStep.RequiredSpecies == step.RequiredSpecies)
                            matchesSiblingStep = true;
                    }
                }
                if (!matchesSiblingStep)
                {
                    rejectReason = $"Piece taillee pour une autre etape — taillez le bois selon les pointilles rouges ({step.Label})";
                    return false;
                }
            }

            // Verifie la coherence des dimensions micro-voxels avec le fantome de l'etape (refuse les blocs non tailles!)
            if (!UnifiedWoodworkingPipeline.VerifyVoxelDimensionsMatchStep(piece, step, out rejectReason))
                return false;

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
                if (!string.IsNullOrEmpty(LastRejectionMessage))
                {
                    tableStatusLabel.color = new Color(0.92f, 0.12f, 0.10f);
                    tableStatusLabel.text = $"{ActiveBlueprint.DisplayName}\nETAPE {CurrentStepIndex + 1}/{TotalSteps} : {step.Label}\n[!] {LastRejectionMessage}";
                    return;
                }

                string line3;
                if (CurrentState == ProgressiveStepState.AwaitingFastening)
                    line3 = "FIXER AVEC COLLE OU VISSEUSE [E]";
                else if (!CurrentEquipmentCheck.IsAvailable && CurrentEquipmentCheck.IsMachine)
                    line3 = $"[!] {CurrentEquipmentCheck.DisplayName.ToUpperInvariant()} MANQUANT (BRICO / MODE MANUEL)";
                else
                    line3 = $"BOIS : {sp.ToUpperInvariant()} | {CurrentEquipmentCheck.DisplayName}";

                tableStatusLabel.color = (!CurrentEquipmentCheck.IsAvailable && CurrentEquipmentCheck.IsMachine)
                    ? new Color(0.88f, 0.14f, 0.12f)
                    : new Color(0.18f, 0.11f, 0.06f);
                tableStatusLabel.text = $"{ActiveBlueprint.DisplayName}\nETAPE {CurrentStepIndex + 1}/{TotalSteps} : {step.Label}\n{line3}";
            }
            else
            {
                int fc = FreePlacedPieceCount;
                tableStatusLabel.color = new Color(0.18f, 0.11f, 0.06f);
                tableStatusLabel.text = fc >= 2
                    ? $"TABLE DE MONTAGE (MODE LIBRE)\n{fc} PIECES POSEES — [E] ASSEMBLER"
                    : "TABLE DE MONTAGE & ETABLI\nMODE LIBRE (AUCUN PLAN SUR PUPITRE)";
            }
        }
    }
}

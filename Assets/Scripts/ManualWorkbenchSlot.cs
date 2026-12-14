using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Gestionnaire d'emplacement sans blocage & fantome de demonstration synchronise sur Atelier_Etabli_Faconnage_Manuel :
    /// 1) ZERO BLOCAGE MULTI-PIECES :
    ///    - Des qu'une piece taillee est prise en main ([E] / PRENDRE ou GrabRigidbody), libere IMMEDIATEMENT
    ///      le slot (CurrentWorkpiece = null, IsOccupied = false, reset pointilles & colliders d'interaction).
    ///    - Watchdog zero-GC dans LateUpdate : libere aussi le slot si la piece est deplacee, posee sur la table
    ///      de montage, tenue en main ou detruite -> impossible de bloquer sur la 2e/3e/4e piece!
    /// 2) SYNCHRONISATION ETAPE PAR ETAPE AVEC Atelier_Table_Montage_Etabli :
    ///    - Des qu'un plan est pose sur Atelier_Pupitre_Plan, affiche un fantome translucide de demonstration
    ///      (reutilisant le MEME materiau holographique partage que la Table de Montage -> 0 allocation/frame, 60 FPS iPhone 16e!)
    ///      montrant l'essence exacte du bois a poser, les pointilles rouge vif de coupe et l'outil/machine requis.
    ///    - Lorsque la piece est fixee sur la Table de Montage, les deux etablis passent automatiquement a stepIndex + 1!
    /// </summary>
    public class ManualWorkbenchSlot : MonoBehaviour
    {
        public static ManualWorkbenchSlot Instance { get; private set; }

        [Header("References Etabli Faconnage Manuel")]
        public Transform workSurfaceAnchor;
        public Material redDashMaterial;

        public WoodCraftPiece CurrentWorkpiece { get; private set; }
        public bool IsOccupied => CurrentWorkpiece != null;
        public bool IsDemoGhostVisible => _demoGhostGo != null && _demoGhostGo.activeSelf;
        public int SyncedStepIndex { get; private set; } = -1;
        public string ActiveDemoToolHint { get; private set; } = "";
        public string LastExtractedBannerMessage { get; private set; } = "";

        private WoodCraftPiece _lastExtractedReadyPiece;
        private int _remainingGreenPiecesOnBoard;

        private GameObject _demoGhostGo;
        private MeshFilter _demoGhostMf;
        private MeshRenderer _demoGhostMr;
        private TextMesh _demoToolCueLabel;

        // Pool pre-alloue de 12 pointilles rouge vif de demonstration sur le fantome (ZERO GC par frame!)
        private const int DemoDashPoolSize = 12;
        private readonly GameObject[] _demoDashPool = new GameObject[DemoDashPoolSize];
        private Material _runtimeRedDashMat;

        private ManualCraftingBench _bench;

        private void Awake()
        {
            Instance = this;
            _bench = GetComponent<ManualCraftingBench>();
            if (workSurfaceAnchor == null && _bench != null)
                workSurfaceAnchor = _bench.workSurfaceAnchor;
            if (workSurfaceAnchor == null)
            {
                Transform ex = transform.Find("ManualBench_WorkSurface");
                if (ex != null) workSurfaceAnchor = ex;
            }
            BuildDemoGhostAndDashPool();
            HideDemoVisuals();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void LateUpdate()
        {
            // Watchdog zero-GC : garantit qu'un morceau pris en main, pose sur la Table de Montage, detruit ou deplace
            // ne laisse JAMAIS le slot verrouille!
            if (CurrentWorkpiece != null)
            {
                Vector3 anchorPos = workSurfaceAnchor != null ? workSurfaceAnchor.position : transform.position + Vector3.up * 0.905f;
                bool invalid = CurrentWorkpiece.isHeld
                            || CurrentWorkpiece.IsSnapped
                            || CurrentWorkpiece.isWoodScrap
                            || Vector3.Distance(CurrentWorkpiece.transform.position, anchorPos) > 1.35f;
                if (invalid)
                {
                    ReleaseSlot(CurrentWorkpiece);
                }
                else if (_demoGhostGo != null && _demoGhostGo.activeSelf && !CurrentWorkpiece.isCraftedPiece)
                {
                    // Superpose proprement le fantome de demonstration sur la planche brute posee pendant le faconnage
                    _demoGhostGo.transform.position = CurrentWorkpiece.transform.position + Vector3.up * 0.008f;
                }
            }
        }

        /// <summary>
        /// Enregistre une piece posee sur l'etabli de faconnage (libere d'abord toute vieille reference perimee).
        /// </summary>
        public void MountWorkpiece(WoodCraftPiece piece)
        {
            if (piece == null || piece.IsSnapped || piece.isWoodScrap) return;
            if (CurrentWorkpiece != null && CurrentWorkpiece != piece)
                ReleaseSlot(CurrentWorkpiece);

            CurrentWorkpiece = piece;
            piece.isHeld = false;
            Collider[] pieceCols = piece.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < pieceCols.Length; i++)
                if (pieceCols[i] != null) pieceCols[i].enabled = true;
            EnsureBenchCollidersEnabled();
            SyncToActiveBlueprintStep();
        }

        /// <summary>
        /// Relai automatique de l'etabli : redirige toute action [F] / Clic gauche / TRAVAILLER
        /// visant le plateau de Atelier_Etabli_Faconnage_Manuel OU le VoxelWoodBlock vers CurrentWorkpiece!
        /// </summary>
        public bool TryRelayWorkAction(FPSInteractionController player, WorkshopToolType heldTool, bool justPressed, float dt)
        {
            if (!ManualCraftingBench.IsManualCraftingTool(heldTool)) return false;
            WoodCraftPiece piece = CurrentWorkpiece;
            if (piece == null && _bench != null) piece = _bench.GetActiveWoodOnBench();
            if (piece == null || piece.IsSnapped || piece.isHeld) return false;
            return VoxelToolProcessor.ApplyTool(heldTool, piece, player, justPressed, dt);
        }

        public void NotifyPieceExtracted(WoodCraftPiece extractedPiece, int remainingGreenOnBoard)
        {
            _lastExtractedReadyPiece = extractedPiece;
            _remainingGreenPiecesOnBoard = Mathf.Max(0, remainingGreenOnBoard);
            LastExtractedBannerMessage = "PIÈCE EXTRAITE ✓ — PRENDRE [E] POUR ASSEMBLER";
            SyncToActiveBlueprintStep();
        }

        /// <summary>
        /// Appele automatiquement des que le joueur saisit n'importe quelle piece en main (E / PRENDRE ou GrabRigidbody).
        /// </summary>
        public void NotifyPiecePickedUp(WoodCraftPiece piece)
        {
            if (piece == null) return;
            if (_lastExtractedReadyPiece == piece)
            {
                _lastExtractedReadyPiece = null;
                LastExtractedBannerMessage = "";
            }
            if (CurrentWorkpiece == piece || (_bench != null && _bench.MountedWood == piece))
                ReleaseSlot(piece);
            else
                SyncToActiveBlueprintStep();
        }

        /// <summary>
        /// Libere IMMEDIATEMENT et COMPLETEMENT le slot de l'etabli de faconnage :
        /// currentWorkpiece = null, isOccupied = false, reset pointilles & colliders, pret pour la piece suivante!
        /// </summary>
        public void ReleaseSlot(WoodCraftPiece expected = null)
        {
            if (expected != null && CurrentWorkpiece != null && CurrentWorkpiece != expected)
            {
                // Verifie tout de meme si CurrentWorkpiece est devenu obsolete
                if (!CurrentWorkpiece.isHeld && !CurrentWorkpiece.IsSnapped)
                    return;
            }

            WoodCraftPiece released = CurrentWorkpiece;
            CurrentWorkpiece = null;

            if (_bench != null)
                _bench.ResetSlotStateAfterPickup();

            if (BlueprintWoodTracer.Instance != null && (released == null || BlueprintWoodTracer.Instance.TracedWood == released))
                BlueprintWoodTracer.Instance.HideTrace();

            EnsureBenchCollidersEnabled();
            SyncToActiveBlueprintStep();
        }

        /// <summary>
        /// Synchronise l'etabli de faconnage sur l'etape active (stepIndex) du plan pose sur Atelier_Pupitre_Plan.
        /// Reutilise le meme materiau holographique partage que Atelier_Table_Montage_Etabli (zero GC, 60 FPS iPhone 16e).
        /// </summary>
        public void SyncToActiveBlueprintStep()
        {
            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            if (prog == null || !prog.IsGuidedActive || !prog.CurrentStepRequirement.HasValue)
            {
                SyncedStepIndex = -1;
                ActiveDemoToolHint = "";
                HideDemoVisuals();
                return;
            }

            SyncedStepIndex = prog.CurrentStepIndex;
            FurniturePartRequirement step = prog.CurrentStepRequirement.Value;
            string spName = WoodData.GetDisplayName(step.RequiredSpecies);

            // Si une piece est deja en attente de fixation sur Atelier_Table_Montage_Etabli :
            if (prog.CurrentState == ProgressiveStepState.AwaitingFastening)
            {
                HideDemoVisuals();
                ActiveDemoToolHint = $"FIXER ETAPE {prog.CurrentStepIndex + 1}/{prog.TotalSteps} SUR TABLE DE MONTAGE [F]";
                if (_demoToolCueLabel != null)
                {
                    _demoToolCueLabel.gameObject.SetActive(true);
                    _demoToolCueLabel.color = new Color(0.95f, 0.72f, 0.14f);
                    _demoToolCueLabel.text = $"ETAPE {prog.CurrentStepIndex + 1}/{prog.TotalSteps} POSEE !\nFIXER A LA COLLE / VISSEUSE [F]\nSUR LA TABLE DE MONTAGE";
                }
                return;
            }

            // Si une piece verte vient d'etre extraite (ou est deja prete sur l'etabli), affiche le message vert!
            WoodCraftPiece readyOnBench = (_lastExtractedReadyPiece != null && !_lastExtractedReadyPiece.isHeld && !_lastExtractedReadyPiece.IsSnapped)
                ? _lastExtractedReadyPiece
                : (_bench != null ? _bench.FindExtractedReadyPieceOnBench() : null);

            if (readyOnBench != null && (CurrentWorkpiece == null || CurrentWorkpiece == readyOnBench || !string.IsNullOrEmpty(LastExtractedBannerMessage)))
            {
                if (CurrentWorkpiece == null || CurrentWorkpiece == readyOnBench)
                    HideDemoVisuals();
                else
                {
                    if (_demoGhostGo != null && _demoGhostGo.activeSelf) _demoGhostGo.SetActive(false);
                    HideDemoDashes();
                }

                VoxelWoodBlock remVwb = (CurrentWorkpiece != null && CurrentWorkpiece != readyOnBench)
                    ? CurrentWorkpiece.GetComponent<VoxelWoodBlock>()
                    : null;
                int remGreen = remVwb != null ? remVwb.RemainingPlannedPieceCount : _remainingGreenPiecesOnBoard;

                ActiveDemoToolHint = "PIÈCE EXTRAITE ✓ — PRENDRE [E] POUR ASSEMBLER";
                if (_demoToolCueLabel != null)
                {
                    _demoToolCueLabel.gameObject.SetActive(true);
                    _demoToolCueLabel.color = new Color(0.16f, 0.94f, 0.38f);
                    _demoToolCueLabel.text = remGreen > 0
                        ? $"PIÈCE EXTRAITE ✓ — PRENDRE [E] POUR ASSEMBLER\n({remGreen} PIECE(S) VERTE(S) RESTE(NT) SUR LA PLANCHE)"
                        : "PIÈCE EXTRAITE ✓ — PRENDRE [E] POUR ASSEMBLER";
                }
                return;
            }

            // Si la piece posee sur l'etabli manuel est DEJA taillee -> masque le fantome pour laisser la piece bien visible!
            if (CurrentWorkpiece != null && CurrentWorkpiece.isCraftedPiece)
            {
                HideDemoVisuals();
                ActiveDemoToolHint = "PIÈCE EXTRAITE ✓ — PRENDRE [E] POUR ASSEMBLER";
                if (_demoToolCueLabel != null)
                {
                    _demoToolCueLabel.gameObject.SetActive(true);
                    _demoToolCueLabel.color = new Color(0.16f, 0.94f, 0.38f);
                    _demoToolCueLabel.text = "PIÈCE EXTRAITE ✓ — PRENDRE [E] POUR ASSEMBLER";
                }
                return;
            }

            // Sinon (AwaitingPiece) : affiche le fantome translucide de demonstration + pointilles rouges + outil requis!
            prog.GetSharedStepDemoVisuals(step, out Mesh realMesh, out Material sharedHoloMat, out Quaternion meshLocalRot, out Vector3 targetSize);
            Transform anchor = workSurfaceAnchor != null ? workSurfaceAnchor : transform;

            // Si une planche brute est DEJA posee sur l'etabli, masque le fantome de demo pour eviter
            // tout chevauchement / Z-fighting : le gabarit rouge/vert sans Z-fighting de VoxelWoodBlock prend le relais!
            if (CurrentWorkpiece != null && !CurrentWorkpiece.isCraftedPiece)
            {
                if (_demoGhostGo != null && _demoGhostGo.activeSelf) _demoGhostGo.SetActive(false);
                HideDemoDashes();
            }
            else if (_demoGhostGo != null && realMesh != null && sharedHoloMat != null)
            {
                _demoGhostGo.SetActive(true);
                _demoGhostMf.sharedMesh = realMesh;
                _demoGhostMr.sharedMaterial = sharedHoloMat;

                // Dimensions compactes lisibles a plat sur le plateau de 2.2m x 1.0m
                Vector3 demoBox = new Vector3(
                    Mathf.Clamp(Mathf.Max(targetSize.x, targetSize.y, targetSize.z), 0.32f, 0.92f),
                    Mathf.Clamp(Mathf.Min(targetSize.x, Mathf.Min(targetSize.y, targetSize.z)), 0.04f, 0.12f),
                    Mathf.Clamp(Mathf.Max(targetSize.z, 0.14f), 0.12f, 0.36f));

                // Pose le fantome de demonstration a plat le long de l'etabli (axe X)
                Vector3 meshSz = realMesh.bounds.size;
                Quaternion flatRot = ComputeFlatAlongXRotation(meshSz);
                Vector3 meshTargetAxis = AbsVec(Quaternion.Inverse(flatRot) * demoBox);
                Vector3 fitScale = new Vector3(
                    meshSz.x > 0.001f ? meshTargetAxis.x / meshSz.x : 1f,
                    meshSz.y > 0.001f ? meshTargetAxis.y / meshSz.y : 1f,
                    meshSz.z > 0.001f ? meshTargetAxis.z / meshSz.z : 1f);

                _demoGhostGo.transform.localRotation = flatRot;
                _demoGhostGo.transform.localScale = fitScale;
                _demoGhostGo.transform.localPosition = new Vector3(0f, demoBox.y * 0.5f + 0.006f, 0f);
                RenderDemoCutDashes(demoBox);
            }

            // Etiquette diegetique dynamique selon la phase active sur le bois pose (Phase A longueur -> Phase B dessus/largeur -> Prete!)
            WorkshopToolType manualTool = PupitreMethodSelector.GetRecommendedManualToolForStep(step);
            string toolName = AtelierEquipmentChecker.GetToolDisplayName(manualTool);
            string stepHeader = $"ETAPE {prog.CurrentStepIndex + 1}/{prog.TotalSteps} : {step.Label}";

            if (CurrentWorkpiece != null)
            {
                VoxelWoodBlock vwb = CurrentWorkpiece.GetComponent<VoxelWoodBlock>();
                VoxelGuidePhase phase = vwb != null ? vwb.ActiveGuidePhase : VoxelGuidePhase.PhaseA_CutLength;
                int greenCount = vwb != null ? vwb.RemainingPlannedPieceCount : 1;
                string multiPrefix = greenCount >= 2 ? $"{greenCount} PIECES VERTES" : stepHeader;

                if (phase == VoxelGuidePhase.PhaseA_CutLength)
                {
                    ActiveDemoToolHint = $"{multiPrefix} — COUPER CHUTES & TRAITS ROUGES (SCIE + [F])";
                }
                else if (phase == VoxelGuidePhase.PhaseB_RefineWidth)
                {
                    ActiveDemoToolHint = $"{multiPrefix} — DELIGNER TRAITS / CHUTES ROUGES (SCIE + [F])";
                }
                else if (phase == VoxelGuidePhase.PhaseB_RefineThickness
                      || phase == VoxelGuidePhase.PhaseB_TurnCylinder)
                {
                    ActiveDemoToolHint = $"{multiPrefix} — AFFINER LE DESSUS ROUGE (RABOT / PONCEUSE + [F])";
                }
                else
                {
                    ActiveDemoToolHint = "PIÈCE EXTRAITE ✓ — PRENDRE [E] POUR ASSEMBLER";
                }

                if (_demoToolCueLabel != null)
                {
                    _demoToolCueLabel.gameObject.SetActive(true);
                    _demoToolCueLabel.color = phase == VoxelGuidePhase.None
                        ? new Color(0.16f, 0.94f, 0.38f)
                        : new Color(1.00f, 0.94f, 0.45f);
                    _demoToolCueLabel.text = phase == VoxelGuidePhase.None
                        ? "PIÈCE EXTRAITE ✓ — PRENDRE [E] POUR ASSEMBLER"
                        : $"{multiPrefix}\n{ActiveDemoToolHint.Substring(ActiveDemoToolHint.IndexOf('—') + 2)}";
                }
            }
            else
            {
                ActiveDemoToolHint = $"{stepHeader} ({spName}) — {toolName}";
                if (_demoToolCueLabel != null)
                {
                    _demoToolCueLabel.gameObject.SetActive(true);
                    _demoToolCueLabel.color = new Color(1.00f, 0.94f, 0.45f);
                    _demoToolCueLabel.text = $"{stepHeader} ({spName})\nPOSER BOIS {spName.ToUpperInvariant()} [E] | {toolName.ToUpperInvariant()}";
                }
            }
        }

        private void BuildDemoGhostAndDashPool()
        {
            Transform anchor = workSurfaceAnchor != null ? workSurfaceAnchor : transform;

            if (redDashMaterial != null)
            {
                _runtimeRedDashMat = redDashMaterial;
            }
            else if (BlueprintWoodTracer.Instance != null && BlueprintWoodTracer.Instance.redStencilMaterial != null)
            {
                _runtimeRedDashMat = BlueprintWoodTracer.Instance.redStencilMaterial;
            }
            else
            {
                Shader sh = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
                _runtimeRedDashMat = new Material(sh) { name = "Mat_ManualDemo_RedDash", enableInstancing = true };
                _runtimeRedDashMat.SetColor("_BaseColor", new Color(1.00f, 0.10f, 0.08f, 0.96f));
            }

            _demoGhostGo = new GameObject("ManualBench_StepDemoGhost");
            _demoGhostGo.transform.SetParent(anchor, false);
            _demoGhostMf = _demoGhostGo.AddComponent<MeshFilter>();
            _demoGhostMr = _demoGhostGo.AddComponent<MeshRenderer>();
            _demoGhostMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _demoGhostMr.receiveShadows = false;
            _demoGhostGo.SetActive(false);

            GameObject dashRoot = new GameObject("ManualBench_DemoCutDashes");
            dashRoot.transform.SetParent(anchor, false);
            for (int i = 0; i < DemoDashPoolSize; i++)
            {
                GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                seg.name = $"ManualDemoDash_{i}";
                Destroy(seg.GetComponent<Collider>());
                seg.transform.SetParent(dashRoot.transform, false);
                Renderer r = seg.GetComponent<Renderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.sharedMaterial = _runtimeRedDashMat;
                seg.SetActive(false);
                _demoDashPool[i] = seg;
            }

            GameObject lblGo = new GameObject("ManualBench_DemoToolCue");
            lblGo.transform.SetParent(anchor, false);
            lblGo.transform.localPosition = new Vector3(0f, 0.44f, -0.14f);
            lblGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            _demoToolCueLabel = lblGo.AddComponent<TextMesh>();
            _demoToolCueLabel.fontSize = 56;
            _demoToolCueLabel.characterSize = 0.0066f;
            _demoToolCueLabel.anchor = TextAnchor.MiddleCenter;
            _demoToolCueLabel.alignment = TextAlignment.Center;
            _demoToolCueLabel.fontStyle = FontStyle.Bold;
            _demoToolCueLabel.color = new Color(1.00f, 0.94f, 0.45f);
            lblGo.SetActive(false);
        }

        private void RenderDemoCutDashes(Vector3 demoBox)
        {
            float topY = demoBox.y + 0.015f;
            float cutX = demoBox.x * 0.14f;
            float halfZ = demoBox.z * 0.56f;
            int count = Mathf.Min(DemoDashPoolSize, 6);
            float step = (halfZ * 2f) / count;

            for (int i = 0; i < DemoDashPoolSize; i++)
            {
                if (_demoDashPool[i] == null) continue;
                if (i < count)
                {
                    float z = -halfZ + (i + 0.5f) * step;
                    _demoDashPool[i].SetActive(true);
                    _demoDashPool[i].transform.localPosition = new Vector3(cutX, topY, z);
                    _demoDashPool[i].transform.localRotation = Quaternion.identity;
                    _demoDashPool[i].transform.localScale = new Vector3(0.022f, 0.011f, Mathf.Max(0.024f, step * 0.62f));
                }
                else
                {
                    _demoDashPool[i].SetActive(false);
                }
            }
        }

        private void HideDemoDashes()
        {
            for (int i = 0; i < DemoDashPoolSize; i++)
                if (_demoDashPool[i] != null && _demoDashPool[i].activeSelf)
                    _demoDashPool[i].SetActive(false);
        }

        private void HideDemoVisuals()
        {
            if (_demoGhostGo != null && _demoGhostGo.activeSelf) _demoGhostGo.SetActive(false);
            HideDemoDashes();
            if (_demoToolCueLabel != null && _demoToolCueLabel.gameObject.activeSelf) _demoToolCueLabel.gameObject.SetActive(false);
        }

        private void EnsureBenchCollidersEnabled()
        {
            Collider[] cols = GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
                if (cols[i] != null) cols[i].enabled = true;
        }

        private static Quaternion ComputeFlatAlongXRotation(Vector3 meshSize)
        {
            if (meshSize.y >= meshSize.x && meshSize.y >= meshSize.z)
                return Quaternion.Euler(0f, 0f, 90f);
            if (meshSize.z >= meshSize.x && meshSize.z >= meshSize.y)
                return Quaternion.Euler(0f, 90f, 0f);
            return Quaternion.identity;
        }

        private static Vector3 AbsVec(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));
    }
}

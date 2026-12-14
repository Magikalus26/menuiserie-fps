using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Etabli de Menuisier Traditionnel dedie UNIQUEMENT au faconnage manuel (Atelier_Etabli_Faconnage_Manuel) :
    /// - Distinct de Atelier_Table_Montage_Etabli (AUCUN fantome de meuble dessus!).
    /// - [E] (PC) / PRENDRE-POSER (Mobile) : pose un morceau de bois brut a plat sur l'etabli (les pointilles
    ///   rouges s'impriment aussitot dessus si un plan est sur le pupitre, ou en trace libre sinon), ou reprend
    ///   la piece une fois taillee pour l'apporter sur Atelier_Table_Montage_Etabli.
    /// - [F] / Clic gauche (PC) / Bouton tactile TRAVAILLER (iPhone 16e) : actionne en continu l'outil manuel
    ///   tenu en main (Scie a main, Rabot, Ciseau, Ponceuse) avec animation des mains FPS, copeaux, son et
    ///   progression verte en direct jusqu'a ce que la piece soit taillee (isCraftedPiece = true)!
    /// </summary>
    public class ManualCraftingBench : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static ManualCraftingBench Instance { get; private set; }

        [Header("References Etabli Faconnage Manuel")]
        public Transform workSurfaceAnchor;
        public TextMesh benchStatusLabel;

        [Header("Parametres Faconnage Continu")]
        public float workDurationSeconds = 0.68f;
        public float tapStrokeProgressStep = 0.35f;

        public WoodCraftPiece MountedWood { get; private set; }
        public float WorkProgress { get; private set; }
        public bool IsWorking { get; private set; }
        public WoodCraftPiece LastCraftedPiece { get; private set; }
        public WoodCraftPiece LastScrapPiece { get; private set; }

        private ParticleSystem _chipsVfx;
        private float _soundCooldown;
        private float _animCooldown;
        private FPSInteractionController _cachedFps;

        private void Awake()
        {
            Instance = this;
            if (workSurfaceAnchor == null)
            {
                Transform ex = transform.Find("ManualBench_WorkSurface");
                if (ex != null) workSurfaceAnchor = ex;
                else
                {
                    GameObject a = new GameObject("ManualBench_WorkSurface");
                    a.transform.SetParent(transform, false);
                    a.transform.localPosition = new Vector3(-0.08f, 0.905f, 0.04f);
                    workSurfaceAnchor = a.transform;
                }
            }
            // Supprime l'ancien texte gris illisible incruste dans le mur de briques derriere l'etabli
            Transform oldWallLbl = transform.Find("Label_Etabli_Faconnage");
            if (oldWallLbl != null) Destroy(oldWallLbl.gameObject);
            if (benchStatusLabel != null && benchStatusLabel.gameObject.name == "Label_Etabli_Faconnage")
                benchStatusLabel = null;

            BuildWoodChipsVfx();
            RefreshBenchLabel();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public static bool IsManualCraftingTool(WorkshopToolType tool)
        {
            return tool == WorkshopToolType.ScieAMain
                || tool == WorkshopToolType.RabotBois
                || tool == WorkshopToolType.CiseauBois
                || tool == WorkshopToolType.Perceuse;
        }

        /// <summary>
        /// Reinitialise completement l'etat de l'etabli apres prise en main de la piece (appele par ManualWorkbenchSlot).
        /// </summary>
        public void ResetSlotStateAfterPickup()
        {
            MountedWood = null;
            WorkProgress = 0f;
            IsWorking = false;
            RefreshBenchLabel();
        }

        /// <summary>
        /// Retourne le morceau de bois actuellement pose sur l'etabli de faconnage (monte ou pose librement dessus).
        /// Ignore les pieces tenues en main (isHeld), aimantees (IsSnapped) ou deplacees loin du plateau!
        /// </summary>
        public WoodCraftPiece GetActiveWoodOnBench()
        {
            ManualWorkbenchSlot slot = ManualWorkbenchSlot.Instance ?? GetComponent<ManualWorkbenchSlot>();
            if (slot != null && slot.CurrentWorkpiece != null)
            {
                WoodCraftPiece cw = slot.CurrentWorkpiece;
                Vector3 anchorPos = workSurfaceAnchor != null ? workSurfaceAnchor.position : transform.position + Vector3.up * 0.90f;
                if (cw.isHeld || cw.IsSnapped || cw.isWoodScrap || Vector3.Distance(cw.transform.position, anchorPos) > 1.35f)
                {
                    slot.ReleaseSlot(cw);
                }
                else
                {
                    MountedWood = cw;
                    return cw;
                }
            }

            if (MountedWood != null)
            {
                Vector3 anchorPos = workSurfaceAnchor != null ? workSurfaceAnchor.position : transform.position + Vector3.up * 0.90f;
                if (MountedWood.isHeld || MountedWood.IsSnapped || MountedWood.isWoodScrap
                    || Vector3.Distance(MountedWood.transform.position, anchorPos) > 1.35f)
                {
                    MountedWood = null;
                }
                else
                {
                    return MountedWood;
                }
            }

            // Detecte aussi un bois brut ou une piece restante posee librement sur le plateau de l'etabli
            // (priorite aux planches multi-pieces a finir de couper, puis aux pieces pretes!)
            Vector3 refPos = workSurfaceAnchor != null ? workSurfaceAnchor.position : transform.position + Vector3.up * 0.90f;
            float bestUncrafted = 1.15f;
            float bestCrafted = 1.15f;
            WoodCraftPiece foundUncrafted = null;
            WoodCraftPiece foundCrafted = null;
            for (int i = 0; i < WoodCraftPiece.ActivePieces.Count; i++)
            {
                WoodCraftPiece w = WoodCraftPiece.ActivePieces[i];
                if (w == null || w.IsSnapped || w.isWoodScrap || w.isHeld) continue;
                float d = Vector3.Distance(w.transform.position, refPos);
                if (d < 1.15f && Mathf.Abs(w.transform.position.y - refPos.y) < 0.35f)
                {
                    if (!w.isCraftedPiece && d < bestUncrafted) { bestUncrafted = d; foundUncrafted = w; }
                    else if (w.isCraftedPiece && d < bestCrafted) { bestCrafted = d; foundCrafted = w; }
                }
            }
            WoodCraftPiece found = foundUncrafted != null ? foundUncrafted : foundCrafted;
            if (found != null)
            {
                MountedWood = found;
                if (slot != null && !slot.IsOccupied) slot.MountWorkpiece(found);
            }
            return found;
        }

        /// <summary>
        /// Recherche une piece verte deja extraite et prete (isCraftedPiece = true) posee sur l'etabli
        /// afin que [E] prenne la piece prete sans deplacer le reste de la planche multi-pieces!
        /// </summary>
        public WoodCraftPiece FindExtractedReadyPieceOnBench()
        {
            Vector3 refPos = workSurfaceAnchor != null ? workSurfaceAnchor.position : transform.position + Vector3.up * 0.90f;
            float best = 1.25f;
            WoodCraftPiece bestReady = null;
            for (int i = 0; i < WoodCraftPiece.ActivePieces.Count; i++)
            {
                WoodCraftPiece w = WoodCraftPiece.ActivePieces[i];
                if (w == null || !w.isCraftedPiece || w.IsSnapped || w.isWoodScrap || w.isHeld) continue;
                float d = Vector3.Distance(w.transform.position, refPos);
                if (d < best && Mathf.Abs(w.transform.position.y - refPos.y) < 0.38f)
                {
                    best = d;
                    bestReady = w;
                }
            }
            return bestReady;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (_cachedFps == null) _cachedFps = FindAnyObjectByType<FPSInteractionController>();
            WorkshopToolType tool = _cachedFps != null && _cachedFps.EquippedTool != null
                ? _cachedFps.EquippedTool.toolType
                : WorkshopToolType.None;

            if (heldWood != null && !heldWood.IsSnapped)
                return $"POSER BOIS SUR L'ETABLI MANUEL [E]";

            WoodCraftPiece readyOnBench = FindExtractedReadyPieceOnBench();
            WoodCraftPiece onBench = GetActiveWoodOnBench();

            if (readyOnBench != null && !IsManualCraftingTool(tool))
                return "PIECE EXTRAITE ✓ — PRENDRE [E] POUR ASSEMBLER";

            if (onBench != null)
            {
                if (onBench.isCraftedPiece)
                    return "PIECE EXTRAITE ✓ — PRENDRE [E] POUR ASSEMBLER";

                if (IsManualCraftingTool(tool))
                {
                    VoxelWoodBlock vwb = onBench.GetComponent<VoxelWoodBlock>();
                    int greenCnt = vwb != null ? vwb.RemainingPlannedPieceCount : 0;
                    if (greenCnt >= 2)
                        return $"MAINTENIR [F] (TRAVAILLER) — {greenCnt} PIECES VERTES SUR LA PLANCHE";
                    return "MAINTENIR [F] / CLIC GAUCHE (TRAVAILLER) POUR COUPER LE ROUGE";
                }

                if (tool == WorkshopToolType.Tracage)
                    return "[F] / CLIC GAUCHE POUR TRACER COUPE ROUGE";

                if (readyOnBench != null)
                    return "PIECE EXTRAITE ✓ — PRENDRE [E] POUR ASSEMBLER";

                return "PRENDRE BOIS [E] (OU PRENDRE SCIE/RABOT/CISEAU + [F] TRAVAILLER)";
            }

            return "ETABLI FACONNAGE MANUEL (POSER BOIS BRUT [E])";
        }

        /// <summary>
        /// Touche [E] / Bouton PRENDRE-POSER : pose ou reprend le bois sur l'etabli (JAMAIS d'action outil sur E!).
        /// Si une piece verte vient d'etre extraite a cote du reste de la planche, [E] prend la piece prete
        /// en priorite et laisse le reste de la planche sur l'etabli!
        /// </summary>
        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (heldWood != null && !heldWood.IsSnapped)
            {
                PlaceWoodOnBench(heldWood, player);
                return true;
            }

            WoodCraftPiece readyPiece = FindExtractedReadyPieceOnBench();
            WoodCraftPiece onBench = GetActiveWoodOnBench();
            WoodCraftPiece toGrab = readyPiece != null ? readyPiece : onBench;

            if (toGrab != null && player != null && !player.HasAnythingInHand && toGrab.Rb != null)
            {
                toGrab.Rb.isKinematic = false;
                toGrab.Rb.useGravity = true;

                // Si l'objet pris est la piece montee dans le slot, libere le slot ; sinon laisse le reste de la planche monte!
                ManualWorkbenchSlot slot = ManualWorkbenchSlot.Instance ?? GetComponent<ManualWorkbenchSlot>();
                if (toGrab == onBench)
                {
                    if (slot != null) slot.ReleaseSlot(toGrab);
                    else ResetSlotStateAfterPickup();
                }
                else
                {
                    slot?.SyncToActiveBlueprintStep();
                }

                player.PublicGrabRigidbody(toGrab.Rb, toGrab);
                RefreshBenchLabel();
                return true;
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.45f);
            return true;
        }

        public void PlaceWoodOnBench(WoodCraftPiece piece, FPSInteractionController player = null)
        {
            if (piece == null) return;

            if (player != null)
            {
                FPSHandGripController grip = player.GetComponent<FPSHandGripController>();
                if (grip != null) grip.DetachForPlacement(piece.gameObject);
                player.ClearHeldReferenceOnly(piece.gameObject);
            }

            // 1. Voxelise d'abord le bois pour connaitre la hauteur exacte de son BoxCollider micro-voxels!
            VoxelWoodBlock vwb = VoxelWoodBlock.EnsureVoxelized(piece.gameObject);

            Transform anchor = workSurfaceAnchor != null ? workSurfaceAnchor : transform;
            float halfH = 0.04f;
            BoxCollider bc = piece.GetComponent<BoxCollider>();
            if (bc != null)
            {
                bc.enabled = true;
                halfH = Mathf.Max(0.015f, bc.size.y * piece.transform.lossyScale.y * 0.5f);
            }

            // Place le VoxelWoodBlock +0.01 m au-dessus de la surface du collider du plateau (priorite raycast garantie!)
            piece.transform.SetParent(null, true);
            piece.transform.SetPositionAndRotation(anchor.position + Vector3.up * (halfH + 0.010f), transform.rotation);

            Collider[] allCols = piece.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < allCols.Length; i++)
                if (allCols[i] != null) allCols[i].enabled = true;

            if (piece.Rb != null)
            {
                if (!piece.Rb.isKinematic)
                {
                    piece.Rb.linearVelocity = Vector3.zero;
                    piece.Rb.angularVelocity = Vector3.zero;
                }
                piece.Rb.isKinematic = false;
                piece.Rb.useGravity = true;
            }

            MountedWood = piece;
            WorkProgress = 0f;
            IsWorking = false;

            ManualWorkbenchSlot slot = ManualWorkbenchSlot.Instance ?? GetComponent<ManualWorkbenchSlot>();
            if (slot != null) slot.MountWorkpiece(piece);

            // Projette le gabarit multi-axes coherent (X, Y, Z) de l'etape active puis met a jour le texte de phase!
            if (!UnifiedWoodworkingPipeline.ProjectActiveStepOntoWood(piece))
                BlueprintWoodTracer.Instance?.TransferTraceOntoWood(piece);
            if (slot != null) slot.SyncToActiveBlueprintStep();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, piece.transform.position, 0.72f);
            RefreshBenchLabel();
        }

        /// <summary>
        /// Actionne en continu OU coup par coup (justPressed = true) l'outil manuel tenu en main
        /// ([F] / Clic gauche PC ou bouton tactile TRAVAILLER) sur le bois pose sur Atelier_Etabli_Faconnage_Manuel!
        /// </summary>
        public bool WorkHeldToolContinuous(FPSInteractionController player, WorkshopToolType tool, float dt, bool justPressed = false)
        {
            if (!IsManualCraftingTool(tool)) return false;
            WoodCraftPiece target = GetActiveWoodOnBench();
            bool isGuided = ProgressiveFurnitureBuilder.Instance != null && ProgressiveFurnitureBuilder.Instance.IsGuidedActive;
            if (target == null || target.IsSnapped) return false;
            // En Mode Guide, une piece deja conforme attend d'etre prise [E] ; en Mode Libre, sculpture multi-coupes infinie!
            if (isGuided && target.isCraftedPiece) return false;

            if (BlueprintWoodTracer.Instance != null && (!BlueprintWoodTracer.Instance.HasActiveTrace || BlueprintWoodTracer.Instance.TracedWood != target))
                BlueprintWoodTracer.Instance.TransferTraceOntoWood(target);

            IsWorking = true;
            float speedMult = CareerProgressionManager.Instance != null ? CareerProgressionManager.Instance.WorkshopSpeedMultiplier : 1.0f;
            float holdDelta = (Mathf.Max(0.008f, dt) / Mathf.Max(0.25f, workDurationSeconds)) * speedMult;
            // Un appui coup par coup sur F / Clic / TRAVAILLER donne aussitot une vraie passee de scie/rabot (+35 %)
            // visible dans les micro-voxels, tandis que le maintien continu scie fluidement en ~0.68 s!
            float stepDelta = justPressed ? Mathf.Max(tapStrokeProgressStep, holdDelta) : holdDelta;
            WorkProgress = Mathf.Clamp01(WorkProgress + stepDelta);

            // Progression verte en direct + sculpture micro-voxels progressive le long des pointilles rouges!
            BlueprintWoodTracer tracer = BlueprintWoodTracer.Instance;
            tracer?.SetCutProgress(WorkProgress, true);

            VoxelWoodBlock vwb = VoxelWoodBlock.EnsureVoxelized(target.gameObject);
            if (vwb != null && tracer != null && tracer.HasActiveTrace
                && (tool == WorkshopToolType.ScieAMain || vwb.HasTargetExcessMask))
            {
                // Autorise TOUS les outils manuels (Scie, Rabot, Ciseau, Perceuse) a supprimer
                // directement les micro-voxels marques en rouge sur l'etabli mural a toutes les etapes!
                vwb.CarveSawSegmentProgressive(tracer.TraceStartWorld, tracer.TraceEndWorld, tracer.TracePlaneNormal, WorkProgress);
            }

            // Animation des mains 3D & outil + copeaux + son d'outil (declenches immediatement si justPressed!)
            _animCooldown -= dt;
            if (justPressed || _animCooldown <= 0f)
            {
                _animCooldown = 0.22f;
                if (player != null)
                {
                    player.handsAttachment?.TriggerToolAction(tool);
                    player.handViewModel?.TriggerActionPulse(tool);
                    player.EquippedTool?.TriggerHammerSwing();
                }
            }

            if (_chipsVfx != null)
            {
                _chipsVfx.transform.position = target.transform.position + Vector3.up * 0.04f;
                _chipsVfx.Emit(justPressed ? 8 : 3);
            }

            _soundCooldown -= dt;
            if (justPressed || _soundCooldown <= 0f)
            {
                _soundCooldown = 0.22f;
                AudioClip clip = tool == WorkshopToolType.ScieAMain
                    ? WorkshopAudioSynthesizer.WoodCutClip
                    : WorkshopAudioSynthesizer.WoodSnapClip;
                AudioSource.PlayClipAtPoint(clip, target.transform.position, 0.56f);
            }

            RefreshBenchLabel();

            if (WorkProgress >= 0.999f || (isGuided && WorkProgress >= 0.90f && vwb != null && vwb.MeetsBlueprintTolerance90()))
                CompleteManualCrafting(target, tool);

            return true;
        }

        public void StopWorking()
        {
            IsWorking = false;
        }

        private void CompleteManualCrafting(WoodCraftPiece target, WorkshopToolType tool)
        {
            IsWorking = false;
            WorkProgress = 0f;

            BlueprintWoodTracer tracer = BlueprintWoodTracer.Instance;
            Vector3 cutPt = tracer != null && tracer.HasActiveTrace ? tracer.TracePlanePoint : target.transform.position;
            Vector3 cutNrm = tracer != null && tracer.HasActiveTrace ? tracer.TracePlaneNormal : target.transform.right;

            VoxelWoodBlock vwb = VoxelWoodBlock.EnsureVoxelized(target.gameObject);
            bool boardCompletelyFinished = true;
            WoodCraftPiece extractedReady = null;

            if (vwb != null)
            {
                boardCompletelyFinished = VoxelToolProcessor.ApplyToolOperation(vwb, tool, cutPt, cutNrm, out GameObject splitGo);
                extractedReady = vwb.LastExtractedReadyPiece;

                if (vwb.LastSpawnedScrapPiece != null)
                {
                    LastScrapPiece = vwb.LastSpawnedScrapPiece;
                }
                else if (splitGo != null && splitGo.TryGetComponent<WoodCraftPiece>(out WoodCraftPiece sw) && !sw.isCraftedPiece)
                {
                    VoxelWoodBlock subVwb = splitGo.GetComponent<VoxelWoodBlock>();
                    if (subVwb == null || !subVwb.HasTargetExcessMask)
                    {
                        sw.isWoodScrap = true;
                        sw.isCraftedPiece = false;
                        sw.piecePartId = "";
                        sw.gameObject.name = $"Chute_Bois_{WoodData.GetDisplayName(sw.Data != null ? sw.Data.species : WoodSpecies.Pin)}";
                        LastScrapPiece = sw;
                    }
                }
            }
            else
            {
                GameObject scrapGo = WorkstationCameraFocus.SliceWoodAlongPlane(target.gameObject, cutPt, cutNrm, 0.28f, keepLargerOnSource: true);
                if (scrapGo != null && scrapGo.TryGetComponent<WoodCraftPiece>(out WoodCraftPiece sw))
                {
                    sw.isWoodScrap = true;
                    sw.isCraftedPiece = false;
                    sw.piecePartId = "";
                    LastScrapPiece = sw;
                }
            }

            CareerProgressionManager.Instance?.ConsumeWorkEnergy(1.6f);
            QuestProgressTracker.Instance?.NotifyPlankCutOnSaw();

            // Si le reste de la planche possede ENCORE des pieces vertes ou des chutes rouges a couper :
            // garde la planche posee sur l'etabli, synchronise le trace rouge suivant et annonce toute piece extraite!
            if (!boardCompletelyFinished && vwb != null && vwb.HasTargetExcessMask)
            {
                target.isCraftedPiece = false;
                MountedWood = target;
                if (tracer != null && vwb.TryGetNextExcessCutPlane(out Vector3 nextPt, out Vector3 nextNrm, out _))
                {
                    int remGreen = vwb.RemainingPlannedPieceCount;
                    string lbl = remGreen >= 2
                        ? $"{remGreen} pieces vertes restantes"
                        : (ProgressiveFurnitureBuilder.Instance != null && ProgressiveFurnitureBuilder.Instance.CurrentStepRequirement.HasValue
                            ? ProgressiveFurnitureBuilder.Instance.CurrentStepRequirement.Value.Label
                            : "Coupe Suivante");
                    tracer.SyncToExactCutPlane(target, nextPt, nextNrm, lbl);
                }

                if (extractedReady != null)
                {
                    LastCraftedPiece = extractedReady;
                    ManualWorkbenchSlot.Instance?.NotifyPieceExtracted(extractedReady, vwb.RemainingPlannedPieceCount);
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, extractedReady.transform.position, 0.85f);
                }
                else
                {
                    ManualWorkbenchSlot.Instance?.SyncToActiveBlueprintStep();
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, target.transform.position, 0.78f);
                }
                RefreshBenchLabel();
                return;
            }

            target.isWoodScrap = false;
            if (!target.isCraftedPiece)
                target.MarkAsCraftedForCurrentStep();
            LastCraftedPiece = extractedReady != null ? extractedReady : target;
            MountedWood = target;

            tracer?.HideTrace();
            ManualWorkbenchSlot.Instance?.NotifyPieceExtracted(LastCraftedPiece, 0);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, target.transform.position, 0.85f);
            RefreshBenchLabel();
        }

        private void BuildWoodChipsVfx()
        {
            GameObject go = new GameObject("ManualBench_WoodChipsVFX");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0.94f, 0f);
            _chipsVfx = go.AddComponent<ParticleSystem>();
            _chipsVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _chipsVfx.main;
            main.playOnAwake = false;
            main.loop = false;
            main.duration = 0.45f;
            main.startLifetime = 0.45f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.9f, 2.2f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.010f, 0.024f);
            main.startColor = new Color(0.88f, 0.70f, 0.44f, 1f);
            main.gravityModifier = 1.4f;
            main.maxParticles = 32;
            var em = _chipsVfx.emission;
            em.enabled = false;
            var sh = _chipsVfx.shape;
            sh.shapeType = ParticleSystemShapeType.Cone;
            sh.angle = 36f;
            sh.radius = 0.05f;
            var pr = go.GetComponent<ParticleSystemRenderer>();
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (lit != null)
            {
                Material pm = new Material(lit) { name = "Mat_ManualBenchChips", enableInstancing = true };
                pm.SetColor("_BaseColor", new Color(0.86f, 0.68f, 0.42f));
                pr.sharedMaterial = pm;
            }
        }

        private void RefreshBenchLabel()
        {
            if (benchStatusLabel == null) return;
            WoodCraftPiece w = MountedWood;
            if (w != null && !w.IsSnapped)
            {
                if (w.isCraftedPiece)
                {
                    benchStatusLabel.color = new Color(0.12f, 0.62f, 0.24f);
                    benchStatusLabel.text = "ETABLI FACONNAGE MANUEL\nPIECE TAILLEE PRETE !\n[E] PRENDRE -> TABLE DE MONTAGE";
                }
                else if (IsWorking || WorkProgress > 0.01f)
                {
                    int pct = Mathf.RoundToInt(WorkProgress * 100f);
                    benchStatusLabel.color = new Color(0.88f, 0.42f, 0.06f);
                    benchStatusLabel.text = $"ETABLI FACONNAGE MANUEL\nTAILLE EN COURS : {pct}%\nMAINTENIR [F] / TRAVAILLER";
                }
                else
                {
                    benchStatusLabel.color = new Color(0.18f, 0.11f, 0.06f);
                    benchStatusLabel.text = "ETABLI FACONNAGE MANUEL\nBOIS PRET (TRACE ROUGE)\nOUTIL EN MAIN + [F] TRAVAILLER";
                }
            }
            else
            {
                benchStatusLabel.color = new Color(0.18f, 0.11f, 0.06f);
                benchStatusLabel.text = "ETABLI FACONNAGE MANUEL\n[E] POSER BOIS BRUT\n[F] TRAVAILLER AUX OUTILS A MAIN";
            }
        }
    }
}

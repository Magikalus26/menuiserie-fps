using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Axe actif de decoupe/taille sur le bois micro-voxels :
    /// X = longueur (tronconnage), Z = largeur (delignage), Y = epaisseur (refente / rabotage).
    /// </summary>
    public enum VoxelCutAxis
    {
        AxisX_Length = 0,
        AxisZ_Width = 1,
        AxisY_Thickness = 2
    }

    /// <summary>
    /// Processeur unifie multi-axes reliant TOUS les outils manuels (Scie egoine, Rabot, Ciseau, Perceuse)
    /// et TOUTES les machines d'atelier (Scies, Raboteuse, Ponceuse, Tour a bois, Fraiseuse CNC)
    /// a la source unique de verite VoxelWoodBlock.
    /// Gere egalement la rotation 90° de la piece posee sur Atelier_Etabli_Faconnage_Manuel (R / PIVOTER).
    /// </summary>
    public static class VoxelToolProcessor
    {
        public static VoxelCutAxis ActiveFreeAxis { get; private set; } = VoxelCutAxis.AxisX_Length;

        public static string GetAxisDisplayName(VoxelCutAxis axis)
        {
            switch (axis)
            {
                case VoxelCutAxis.AxisX_Length:    return "AXE X (LONGUEUR)";
                case VoxelCutAxis.AxisZ_Width:     return "AXE Z (LARGEUR)";
                case VoxelCutAxis.AxisY_Thickness: return "AXE Y (EPAISSEUR)";
                default:                           return "AXE X";
            }
        }

        /// <summary>
        /// Fait pivoter de 90° la piece de bois posee sur Atelier_Etabli_Faconnage_Manuel (touche R / bouton PIVOTER)
        /// et bascule l'axe de taille actif (X -> Z -> Y) pour sculpter librement sur les 3 axes!
        /// </summary>
        public static bool RotateWoodOnManualBench(ManualCraftingBench bench)
        {
            if (bench == null) return false;
            WoodCraftPiece activeWood = bench.GetActiveWoodOnBench();
            if (activeWood == null || activeWood.IsSnapped || activeWood.isHeld) return false;

            ActiveFreeAxis = (VoxelCutAxis)(((int)ActiveFreeAxis + 1) % 3);

            // Pivote physiquement la piece de 90° autour de Y sur le plateau de l'etabli
            activeWood.transform.Rotate(Vector3.up, 90f, Space.World);
            if (activeWood.Rb != null && !activeWood.Rb.isKinematic)
            {
                activeWood.Rb.linearVelocity = Vector3.zero;
                activeWood.Rb.angularVelocity = Vector3.zero;
            }

            // Met a jour le trace rouge en Mode Libre sur le nouvel axe actif
            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            bool isGuided = prog != null && prog.IsGuidedActive;
            if (!isGuided && BlueprintWoodTracer.Instance != null)
            {
                Vector3 cutNrm = ResolveAxisWorldNormal(activeWood.transform, ActiveFreeAxis);
                BlueprintWoodTracer.Instance.TraceFreeCutLine(activeWood, activeWood.transform.position, cutNrm);
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, activeWood.transform.position, 0.55f);
            return true;
        }

        public static Vector3 ResolveAxisWorldNormal(Transform woodT, VoxelCutAxis axis)
        {
            if (woodT == null) return Vector3.right;
            switch (axis)
            {
                case VoxelCutAxis.AxisZ_Width:     return woodT.forward;
                case VoxelCutAxis.AxisY_Thickness: return woodT.up;
                default:                           return woodT.right;
            }
        }

        /// <summary>
        /// Point d'entree direct unifie appele par ManualWorkbenchSlot / PlayerInteractionStateMachine
        /// lors d'un appui ou maintien sur [F], Clic gauche ou bouton tactile TRAVAILLER.
        /// </summary>
        public static bool ApplyTool(WorkshopToolType heldTool, WoodCraftPiece workpiece, FPSInteractionController player = null, bool justPressed = true, float dt = 0.016f)
        {
            if (workpiece == null || workpiece.IsSnapped) return false;
            if (!ManualCraftingBench.IsManualCraftingTool(heldTool)) return false;

            if (ManualCraftingBench.Instance != null && ManualCraftingBench.Instance.GetActiveWoodOnBench() == workpiece)
                return ManualCraftingBench.Instance.WorkHeldToolContinuous(player, heldTool, dt, justPressed);

            VoxelWoodBlock vwb = VoxelWoodBlock.EnsureVoxelized(workpiece.gameObject);
            if (vwb == null) return false;

            BlueprintWoodTracer tracer = BlueprintWoodTracer.Instance;
            Vector3 cutPt = tracer != null && tracer.HasActiveTrace ? tracer.TracePlanePoint : workpiece.transform.position;
            Vector3 cutNrm = tracer != null && tracer.HasActiveTrace ? tracer.TracePlaneNormal : ResolveAxisWorldNormal(workpiece.transform, ActiveFreeAxis);
            bool done = ApplyToolOperation(vwb, heldTool, cutPt, cutNrm, out GameObject scrap);
            if (scrap != null && scrap.TryGetComponent<WoodCraftPiece>(out WoodCraftPiece sw))
            {
                sw.isWoodScrap = true;
                sw.isCraftedPiece = false;
            }
            if (done) workpiece.MarkAsCraftedForCurrentStep();
            return true;
        }

        /// <summary>
        /// Execute une operation d'outil manuel ou machine sur un VoxelWoodBlock sur l'axe concerne :
        /// - Mode Guide Multi-Pieces (plan au pupitre) : coupe UNIQUEMENT les chutes en ROUGE
        ///   (`RoleRemovableWaste`) et les traits de separation rouges de 1 voxel (`RoleKerfSeparator`)
        ///   entre pieces vertes, sans JAMAIS ronger ni detruire aucun voxel VERT (`RoleProtectedTarget`)!
        ///   Des qu'une piece verte est detachee par Flood Fill, elle devient une piece independante prete
        ///   (`vwb.LastExtractedReadyPiece != null`) pendant que le reste de la planche reste sur l'etabli!
        /// - Mode Libre : coupe/rabote/creuse librement selon ActiveFreeAxis (X, Z ou Y)!
        /// </summary>
        public static bool ApplyToolOperation(
            VoxelWoodBlock vwb,
            WorkshopToolType tool,
            Vector3 fallbackCutPt,
            Vector3 fallbackCutNrm,
            out GameObject spawnedScrap)
        {
            spawnedScrap = null;
            if (vwb == null) return false;
            if (!vwb.IsInitialized) vwb.InitializeFromExistingObject();

            WoodData wd = vwb.GetComponent<WoodData>();

            // 1. MODE GUIDE MULTI-PIECES : protection stricte des voxels VERTS, suppression des chutes/traits ROUGES!
            if (vwb.HasTargetExcessMask)
            {
                if (vwb.TryGetNextExcessCutPlane(out Vector3 planePt, out Vector3 planeNrm, out int axisIdx))
                {
                    if (axisIdx == 1)
                    {
                        // Sur-epaisseur rouge sur Y : rabote uniquement la couche rouge superieure (voxels verts proteges!)
                        int removed = vwb.PlaneSurfaceLayer(vwb.transform.up, layers: 2);
                        if (removed == 0)
                            spawnedScrap = vwb.CarveSawPlane(planePt, planeNrm, 0.22f);
                        if (wd != null) wd.AdvanceState(WoodState.Rabote);
                    }
                    else
                    {
                        // Chute rouge ou trait de scie rouge 1 voxel (X ou Z) -> separation Flood Fill propre!
                        spawnedScrap = vwb.CarveSawPlane(planePt, planeNrm, 0.24f);
                        if (wd != null) wd.AdvanceState(tool == WorkshopToolType.RabotBois ? WoodState.Rabote : WoodState.Usine);
                    }
                }
                else if (vwb.TargetTurnedCylinder && vwb.RemainingPlannedPieceCount <= 1)
                {
                    float r = Mathf.Max(0.020f, Mathf.Min(vwb.TargetPhysicalSize.y, vwb.TargetPhysicalSize.z) * 0.5f);
                    vwb.TurnOnLathe(r, decorativeProfile: true);
                    if (wd != null) { wd.isTurned = true; wd.AdvanceState(WoodState.Usine); }
                }
                else
                {
                    spawnedScrap = vwb.CarveSawPlane(fallbackCutPt, fallbackCutNrm, 0.24f);
                }

                // Retourne true uniquement si la planche elle-meme n'a plus aucune chute ni 2e piece verte attachee
                bool boardCompletelyFinished = !vwb.HasTargetExcessMask
                    || (vwb.RemainingPlannedPieceCount <= 1 && vwb.MeetsBlueprintTolerance90());
                if (boardCompletelyFinished && vwb.HasTargetExcessMask)
                    vwb.ClearTargetBlueprintMask();

                return boardCompletelyFinished;
            }

            // 2. MODE LIBRE MULTI-AXES (aucun plan au pupitre)
            Vector3 freeNrm = fallbackCutNrm.sqrMagnitude > 0.001f
                ? fallbackCutNrm
                : ResolveAxisWorldNormal(vwb.transform, ActiveFreeAxis);

            switch (tool)
            {
                case WorkshopToolType.ScieAMain:
                    spawnedScrap = vwb.CarveSawPlane(fallbackCutPt, freeNrm, 0.28f);
                    if (wd != null) wd.AdvanceState(WoodState.Usine);
                    return true;

                case WorkshopToolType.RabotBois:
                    Vector3 planeFace = ActiveFreeAxis == VoxelCutAxis.AxisZ_Width ? vwb.transform.forward : vwb.transform.up;
                    vwb.PlaneSurfaceLayer(planeFace, layers: 1);
                    if (wd != null) wd.AdvanceState(WoodState.Rabote);
                    return true;

                case WorkshopToolType.CiseauBois:
                case WorkshopToolType.Perceuse:
                    Vector3 drillDir = -ResolveAxisWorldNormal(vwb.transform, ActiveFreeAxis);
                    vwb.CarveChiselOrDrill(fallbackCutPt, drillDir, radiusMeters: 0.034f, depthMeters: 0.045f, throughHole: tool == WorkshopToolType.Perceuse);
                    if (wd != null) wd.AdvanceState(WoodState.Usine);
                    return true;

                default:
                    return false;
            }
        }

        /// <summary>
        /// Execute en sequence toutes les coupes rouges d'une planche multi-pieces sur une machine d'atelier
        /// (ex. Scie sur table), extrayant proprement toutes les pieces vertes pretes (isCraftedPiece = true)
        /// ainsi que les chutes [CHUTE] (isWoodScrap = true) sans jamais endommager un seul voxel vert!
        /// </summary>
        public static void ApplyAllMultiPieceCutsOnMachine(
            VoxelWoodBlock rootBoard,
            WorkshopToolType tool,
            System.Collections.Generic.List<WoodCraftPiece> outReadyPieces,
            System.Collections.Generic.List<WoodCraftPiece> outScraps)
        {
            if (rootBoard == null) return;

            var queue = new System.Collections.Generic.Queue<VoxelWoodBlock>();
            queue.Enqueue(rootBoard);
            int safetyGuard = 0;

            while (queue.Count > 0 && safetyGuard < 24)
            {
                VoxelWoodBlock cur = queue.Dequeue();
                if (cur == null) continue;

                int localGuard = 0;
                while (cur != null && cur.HasTargetExcessMask && localGuard < 12)
                {
                    localGuard++;
                    safetyGuard++;
                    GameObject splitObj = null;
                    bool done = ApplyToolOperation(cur, tool, cur.transform.position, cur.transform.right, out splitObj);

                    if (cur.LastExtractedReadyPiece != null && !outReadyPieces.Contains(cur.LastExtractedReadyPiece))
                        outReadyPieces.Add(cur.LastExtractedReadyPiece);
                    if (cur.LastSpawnedScrapPiece != null && !outScraps.Contains(cur.LastSpawnedScrapPiece))
                        outScraps.Add(cur.LastSpawnedScrapPiece);

                    if (splitObj != null && splitObj.TryGetComponent<VoxelWoodBlock>(out VoxelWoodBlock subBoard))
                    {
                        if (subBoard.HasTargetExcessMask)
                            queue.Enqueue(subBoard);
                        else if (splitObj.TryGetComponent<WoodCraftPiece>(out WoodCraftPiece sw))
                        {
                            if (sw.isCraftedPiece && !outReadyPieces.Contains(sw)) outReadyPieces.Add(sw);
                            else if (sw.isWoodScrap && !outScraps.Contains(sw)) outScraps.Add(sw);
                        }
                    }

                    if (done) break;
                }

                if (cur != null && cur.TryGetComponent<WoodCraftPiece>(out WoodCraftPiece curWcp))
                {
                    if (curWcp.isCraftedPiece && !outReadyPieces.Contains(curWcp))
                        outReadyPieces.Add(curWcp);
                }
            }
        }
    }
}

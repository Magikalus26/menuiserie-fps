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
        /// - Mode Guide (plan au pupitre) : suit automatiquement le prochain axe en exces (X -> Z -> Y ou cylindre tourne)
        ///   et separe la chute par Flood Fill. Retourne true si TOUS les voxels rouges de l'etape sont retires!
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

            // 1. MODE GUIDE MULTI-AXES : traite l'axe en exces actif (X longueur -> Z largeur -> Y epaisseur -> tournage)
            if (vwb.HasTargetExcessMask)
            {
                if (vwb.TryGetNextExcessCutPlane(out Vector3 planePt, out Vector3 planeNrm, out int axisIdx))
                {
                    if (axisIdx == 1)
                    {
                        // Exces sur Y (epaisseur) : rabote / affine les couches superieures jusqu'a la cote cible!
                        int removed = vwb.PlaneSurfaceLayer(vwb.transform.up, layers: 2);
                        if (removed == 0)
                            spawnedScrap = vwb.CarveSawPlane(planePt, planeNrm, 0.24f);
                        if (wd != null) wd.AdvanceState(WoodState.Rabote);
                    }
                    else
                    {
                        // Exces sur X (longueur) ou Z (largeur) : coupe tranche 1 voxel + separation Flood Fill!
                        spawnedScrap = vwb.CarveSawPlane(planePt, planeNrm, 0.28f);
                        if (wd != null) wd.AdvanceState(tool == WorkshopToolType.RabotBois ? WoodState.Rabote : WoodState.Usine);
                    }
                }
                else if (vwb.TargetTurnedCylinder)
                {
                    // Exces uniquement radial (pied tourne) -> sculpture cylindrique autour de X!
                    float r = Mathf.Max(0.020f, Mathf.Min(vwb.TargetPhysicalSize.y, vwb.TargetPhysicalSize.z) * 0.5f);
                    vwb.TurnOnLathe(r, decorativeProfile: true);
                    if (wd != null) { wd.isTurned = true; wd.AdvanceState(WoodState.Usine); }
                }
                else
                {
                    spawnedScrap = vwb.CarveSawPlane(fallbackCutPt, fallbackCutNrm, 0.28f);
                }

                // Verifie si tous les voxels rouges des 3 axes sont retires (tolerance fluide 90 %)
                bool completedAllAxes = !vwb.HasTargetExcessMask || vwb.MeetsBlueprintTolerance90();
                if (completedAllAxes)
                    vwb.ClearTargetBlueprintMask();

                return completedAllAxes;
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
    }
}

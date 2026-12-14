using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Pipeline unifie de menuiserie synchronisant en temps reel les 3 postes :
    /// 1. Pupitre a Plan (Atelier_Pupitre_Plan) : source unique de l'etape active, piece, essence et cotes.
    /// 2. Etabli de Faconnage / Machines (VoxelWoodBlock + VoxelToolProcessor) : projette le gabarit voxel
    ///    exact 3 axes (X, Y, Z) sans Z-fighting et valide automatiquement la piece des retrait des voxels rouges.
    /// 3. Table de Montage (Atelier_Table_Montage_Etabli) : verifie que les dimensions micro-voxels de la
    ///    piece taillee correspondent exactement au fantome 3D avant assemblage + collage/vissage.
    /// </summary>
    public class UnifiedWoodworkingPipeline : MonoBehaviour
    {
        public static UnifiedWoodworkingPipeline Instance { get; private set; }

        public string ActiveBlueprintId => ProgressiveFurnitureBuilder.Instance != null && ProgressiveFurnitureBuilder.Instance.ActiveBlueprint != null
            ? ProgressiveFurnitureBuilder.Instance.ActiveBlueprint.Id
            : "";

        public int ActiveStepIndex => ProgressiveFurnitureBuilder.Instance != null
            ? ProgressiveFurnitureBuilder.Instance.CurrentStepIndex
            : -1;

        public bool IsGuidedPipelineActive => ProgressiveFurnitureBuilder.Instance != null
            && ProgressiveFurnitureBuilder.Instance.IsGuidedActive;

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Calcule les dimensions cibles locales (X = longueur a plat sur l'etabli, Y = epaisseur, Z = largeur)
        /// d'une etape de plan afin que le gabarit voxel sur l'etabli corresponde exactement a la piece du fantome!
        /// </summary>
        public static Vector3 ComputeTargetVoxelBoxForStep(FurniturePartRequirement step, out bool turnedCylinder)
        {
            turnedCylinder = step.TurnedCylinder
                || step.RecommendedMachine == "TourABois"
                || step.Category == CraftPartCategory.PieceTournee;

            if (step.TargetVoxelSize.sqrMagnitude > 0.0001f)
                return step.TargetVoxelSize;

            // Deduction automatique coherente depuis GhostLocalSize (longest -> X, thinnest -> Y, middle -> Z)
            float a = Mathf.Max(0.03f, step.GhostLocalSize.x);
            float b = Mathf.Max(0.03f, step.GhostLocalSize.y);
            float c = Mathf.Max(0.03f, step.GhostLocalSize.z);

            float maxD = Mathf.Max(a, Mathf.Max(b, c));
            float minD = Mathf.Min(a, Mathf.Min(b, c));
            float midD = (a + b + c) - maxD - minD;

            return new Vector3(
                Mathf.Clamp(maxD, 0.24f, 0.78f),
                Mathf.Clamp(minD, 0.03f, 0.14f),
                Mathf.Clamp(midD, 0.045f, 0.44f));
        }

        /// <summary>
        /// Projette immediatement le gabarit micro-voxels 3 axes (vert +0.004 m, rouge alpha 0.45, anneau 0.008 m)
        /// de l'etape active sur une planche ou poutre posee sur l'etabli ou une machine.
        /// </summary>
        public static bool ProjectActiveStepOntoWood(WoodCraftPiece wood)
        {
            if (wood == null || wood.IsSnapped) return false;
            if (wood.Data != null && wood.Data.species == WoodSpecies.Verre) return false;

            VoxelWoodBlock vwb = VoxelWoodBlock.EnsureVoxelized(wood.gameObject);
            if (vwb == null) return false;

            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            if (prog == null || !prog.IsGuidedActive || !prog.CurrentStepRequirement.HasValue)
            {
                vwb.ClearTargetBlueprintMask();
                return false;
            }

            FurniturePartRequirement step = prog.CurrentStepRequirement.Value;
            Vector3 targetBox = ComputeTargetVoxelBoxForStep(step, out bool turnedCyl);
            Vector3 curSize = vwb.GetCurrentPhysicalSizeMeters();

            // Garantit qu'au moins un axe presente une coupe concrete si la planche brute etait deja proche de la cible
            if (curSize.x <= targetBox.x + vwb.VoxelSize && curSize.z <= targetBox.z + vwb.VoxelSize && curSize.y <= targetBox.y + vwb.VoxelSize)
            {
                targetBox.x = Mathf.Max(0.18f, curSize.x * 0.72f);
            }

            vwb.SetTargetDimensionsMask(targetBox, turnedCyl);

            // Synchronise les pointilles du BlueprintWoodTracer exactement avec l'anneau de coupe du prochain axe en exces!
            if (BlueprintWoodTracer.Instance != null && vwb.TryGetNextExcessCutPlane(out Vector3 wPt, out Vector3 wNrm, out _))
            {
                BlueprintWoodTracer.Instance.SyncToExactCutPlane(wood, wPt, wNrm, $"{step.Label} — {WoodData.GetDisplayName(step.RequiredSpecies)}");
            }

            return true;
        }

        /// <summary>
        /// Verifie sur Atelier_Table_Montage_Etabli que les dimensions micro-voxels de la piece taillee
        /// correspondent bien au gabarit de l'etape active (refuse tout bois non taille ou encore en exces!).
        /// </summary>
        public static bool VerifyVoxelDimensionsMatchStep(WoodCraftPiece piece, FurniturePartRequirement step, out string rejectReason)
        {
            rejectReason = "";
            if (piece == null) { rejectReason = "Piece invalide"; return false; }
            if (step.Category == CraftPartCategory.PlaqueDeVerre) return true;

            VoxelWoodBlock vwb = piece.GetComponent<VoxelWoodBlock>();
            if (vwb == null || !vwb.IsInitialized) return true; // Compatibilite pieces pre-fabriquees

            if (vwb.HasTargetExcessMask && !vwb.MeetsBlueprintTolerance90())
            {
                string axisLbl = vwb.NextExcessAxisIndex == 0 ? "longueur (X)"
                               : (vwb.NextExcessAxisIndex == 2 ? "largeur (Z)" : "epaisseur (Y)");
                rejectReason = $"Piece encore trop grande en {axisLbl} — retirez tous les voxels rouges sur l'etabli !";
                return false;
            }

            // Verification des dimensions physiques reelles (tolerance genereuse pour un gameplay fluide)
            Vector3 target = ComputeTargetVoxelBoxForStep(step, out _);
            Vector3 actual = vwb.GetCurrentPhysicalSizeMeters();
            float actualMax = Mathf.Max(actual.x, Mathf.Max(actual.y, actual.z));
            float targetMax = Mathf.Max(target.x, Mathf.Max(target.y, target.z));

            if (actualMax > targetMax * 1.45f + 0.08f)
            {
                rejectReason = $"Piece trop longue ({Mathf.RoundToInt(actualMax * 100f)} cm vs {Mathf.RoundToInt(targetMax * 100f)} cm) — recoupez sur l'etabli !";
                return false;
            }

            return true;
        }

        /// <summary>
        /// Notifie toute la chaine (etabli manuel, traceur, pupitre) lors d'un changement d'etape ou de plan.
        /// </summary>
        public static void NotifyPipelineStepChanged()
        {
            ManualWorkbenchSlot.Instance?.SyncToActiveBlueprintStep();
            PupitreStepGuideUI.Instance?.RefreshStepGuide();

            if (ManualCraftingBench.Instance != null)
            {
                WoodCraftPiece onBench = ManualCraftingBench.Instance.GetActiveWoodOnBench();
                if (onBench != null && !onBench.isCraftedPiece)
                    ProjectActiveStepOntoWood(onBench);
            }
        }
    }
}

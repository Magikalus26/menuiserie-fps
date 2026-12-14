using UnityEngine;

namespace MenuiserieFPS
{
    public struct EquipmentCheckResult
    {
        public bool IsAvailable;
        public bool IsMachine;
        public string EquipmentKey;
        public string DisplayName;
        public GameObject InstalledObject;
        public string RedAlertMessage;
    }

    /// <summary>
    /// Controle automatique de presence des machines et outils dans l'atelier du joueur :
    /// - Verifie a chaque etape du plan si la machine (Tour a bois, Fraiseuse CNC, Degauchisseuse,
    ///   Scie sur table, Scie a ruban, Ponceuse, Perceuse a colonne) ou l'outil requis est bien
    ///   achete et installe dans l'atelier.
    /// - Si absent : renvoie IsAvailable = false + InstalledObject = null (ZERO halo vert fantome dans le vide!)
    ///   et un message d'alerte ROUGE clair orientant vers le Magasin Brico-Materiaux (ou les outils a main).
    /// </summary>
    public class AtelierEquipmentChecker : MonoBehaviour
    {
        public static AtelierEquipmentChecker Instance { get; private set; }

        private void Awake()
        {
            Instance = this;
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public static EquipmentCheckResult CheckStepEquipment(FurniturePartRequirement step, ProgressiveStepState state)
        {
            CraftMethodMode method = PupitreMethodSelector.Instance != null
                ? PupitreMethodSelector.Instance.CurrentMode
                : CraftMethodMode.MachineAtelier;
            return CheckStepEquipment(step, state, method);
        }

        public static EquipmentCheckResult CheckStepEquipment(
            FurniturePartRequirement step, ProgressiveStepState state, CraftMethodMode method)
        {
            if (state == ProgressiveStepState.AwaitingFastening)
            {
                // Pour fixer la piece : Visseuse ou Colle a bois sur l'etabli
                EquipmentCheckResult vis = CheckTool(WorkshopToolType.Visseuse);
                if (vis.IsAvailable) return vis;
                EquipmentCheckResult col = CheckTool(WorkshopToolType.Colle);
                if (col.IsAvailable) return col;
                return vis;
            }

            if (method == CraftMethodMode.OutilsManuels)
            {
                if (step.Category == CraftPartCategory.PlaqueDeVerre)
                    return CheckMachine("Etabli");
                WorkshopToolType manualTool = PupitreMethodSelector.GetRecommendedManualToolForStep(step);
                EquipmentCheckResult toolRes = CheckTool(manualTool);
                GameObject manualBench = ManualCraftingBench.Instance != null
                    ? ManualCraftingBench.Instance.gameObject
                    : GameObject.Find("Atelier_Etabli_Faconnage_Manuel");
                if (toolRes.IsAvailable && manualBench != null)
                {
                    toolRes.DisplayName = $"{toolRes.DisplayName} (Etabli Faconnage Manuel)";
                    toolRes.InstalledObject = manualBench;
                }
                return toolRes;
            }

            return CheckMachine(step.RecommendedMachine);
        }

        public static EquipmentCheckResult CheckMachine(string machineKey)
        {
            if (string.IsNullOrEmpty(machineKey) || machineKey == "Etabli")
            {
                GameObject bench = ProgressiveFurnitureBuilder.Instance != null
                    ? ProgressiveFurnitureBuilder.Instance.gameObject
                    : GameObject.Find("Atelier_Table_Montage_Etabli");
                return new EquipmentCheckResult
                {
                    IsAvailable = true,
                    IsMachine = false,
                    EquipmentKey = "Etabli",
                    DisplayName = "Table de Montage / Etabli",
                    InstalledObject = bench,
                    RedAlertMessage = ""
                };
            }

            if (!TryMapMachineKey(machineKey, out WorkshopMachineId machineId, out string displayName))
            {
                return new EquipmentCheckResult
                {
                    IsAvailable = true,
                    IsMachine = false,
                    EquipmentKey = machineKey,
                    DisplayName = machineKey,
                    InstalledObject = null,
                    RedAlertMessage = ""
                };
            }

            CareerProgressionManager career = CareerProgressionManager.Instance;
            bool unlocked = career != null && career.IsMachineUnlocked(machineId);
            GameObject machineGo = null;

            if (career != null && career.machineObjects != null)
            {
                int idx = (int)machineId;
                if (idx >= 0 && idx < career.machineObjects.Length)
                    machineGo = career.machineObjects[idx];
            }

            if (machineGo == null)
                machineGo = FindActiveMachineInstance(machineKey);

            // Verifie a la fois l'achat carriere ET la presence active reelle dans la scene!
            bool physicallyInstalled = unlocked && machineGo != null && machineGo.activeInHierarchy;

            if (physicallyInstalled)
            {
                return new EquipmentCheckResult
                {
                    IsAvailable = true,
                    IsMachine = true,
                    EquipmentKey = machineKey,
                    DisplayName = displayName,
                    InstalledObject = machineGo,
                    RedAlertMessage = ""
                };
            }

            return new EquipmentCheckResult
            {
                IsAvailable = false,
                IsMachine = true,
                EquipmentKey = machineKey,
                DisplayName = displayName,
                InstalledObject = null, // JAMAIS de halo vert dans le vide !
                RedAlertMessage = $"MACHINE MANQUANTE : {displayName} non installe dans l'atelier — Rendez-vous au Magasin Brico-Materiaux pour l'acheter (ou faconnez manuellement avec vos outils a main)"
            };
        }

        public static EquipmentCheckResult CheckTool(WorkshopToolType toolType)
        {
            string displayName = GetToolDisplayName(toolType);
            CareerProgressionManager career = CareerProgressionManager.Instance;
            bool unlocked = career == null || career.IsToolUnlocked(toolType);

            GameObject foundTool = null;
            FPSInteractionController fps = Object.FindAnyObjectByType<FPSInteractionController>();
            if (fps != null && fps.workshopTools != null)
            {
                for (int i = 0; i < fps.workshopTools.Count; i++)
                {
                    PowerDrillTool t = fps.workshopTools[i];
                    if (t != null && t.toolType == toolType && t.isUnlocked)
                    {
                        foundTool = t.gameObject;
                        break;
                    }
                }
            }

            bool available = unlocked && foundTool != null;
            if (available)
            {
                return new EquipmentCheckResult
                {
                    IsAvailable = true,
                    IsMachine = false,
                    EquipmentKey = toolType.ToString(),
                    DisplayName = displayName,
                    InstalledObject = foundTool,
                    RedAlertMessage = ""
                };
            }

            return new EquipmentCheckResult
            {
                IsAvailable = false,
                IsMachine = false,
                EquipmentKey = toolType.ToString(),
                DisplayName = displayName,
                InstalledObject = null,
                RedAlertMessage = $"OUTIL MANQUANT : {displayName} absent de l'atelier — Rendez-vous au Magasin Brico-Materiaux pour l'acheter"
            };
        }

        public static bool TryMapMachineKey(string key, out WorkshopMachineId id, out string displayName)
        {
            switch (key)
            {
                case "ScieTable":
                    id = WorkshopMachineId.ScieTable;
                    displayName = "Scie sur table";
                    return true;
                case "TourABois":
                    id = WorkshopMachineId.TourABois;
                    displayName = "Tour a bois";
                    return true;
                case "FraiseuseCNC":
                    id = WorkshopMachineId.FraiseuseCNC;
                    displayName = "Fraiseuse CNC";
                    return true;
                case "Raboteuse":
                    id = WorkshopMachineId.Raboteuse;
                    displayName = "Degauchisseuse-Raboteuse";
                    return true;
                case "ScieRuban":
                    id = WorkshopMachineId.ScieRuban;
                    displayName = "Scie a ruban";
                    return true;
                case "ScieOnglet":
                    id = WorkshopMachineId.ScieOnglet;
                    displayName = "Scie a onglet";
                    return true;
                case "Ponceuse":
                    id = WorkshopMachineId.Ponceuse;
                    displayName = "Ponceuse a bande";
                    return true;
                case "PerceuseColonne":
                    id = WorkshopMachineId.PerceuseColonne;
                    displayName = "Perceuse a colonne";
                    return true;
                default:
                    id = WorkshopMachineId.ScieTable;
                    displayName = key;
                    return false;
            }
        }

        private static GameObject FindActiveMachineInstance(string machineKey)
        {
            switch (machineKey)
            {
                case "ScieTable":    return TableSawMachine.Instance != null ? TableSawMachine.Instance.gameObject : null;
                case "TourABois":    return WoodLatheMachine.Instance != null ? WoodLatheMachine.Instance.gameObject : null;
                case "FraiseuseCNC": return CNCMachine.Instance != null ? CNCMachine.Instance.gameObject : null;
                case "Raboteuse":    return PlanerMachine.Instance != null ? PlanerMachine.Instance.gameObject : null;
                case "ScieRuban":    return BandSawMachine.Instance != null ? BandSawMachine.Instance.gameObject : null;
                case "ScieOnglet":   return MiterSawMachine.Instance != null ? MiterSawMachine.Instance.gameObject : null;
                default:             return null;
            }
        }

        private static string GetToolDisplayName(WorkshopToolType t)
        {
            switch (t)
            {
                case WorkshopToolType.Visseuse:   return "Visseuse";
                case WorkshopToolType.Colle:      return "Colle a bois";
                case WorkshopToolType.ScieAMain:  return "Scie a main";
                case WorkshopToolType.RabotBois:  return "Rabot a bois";
                case WorkshopToolType.CiseauBois: return "Ciseau a bois";
                case WorkshopToolType.Tournevis:  return "Tournevis";
                case WorkshopToolType.Marteau:    return "Marteau";
                case WorkshopToolType.Perceuse:   return "Perceuse";
                default:                          return t.ToString();
            }
        }
    }
}

using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Poste d'assemblage des 2 recettes avancees (materiaux Contreplaque, Verre, Tissu, Charnieres) :
    /// 1. Armoire a portes battantes (charnieres ouvrables par le joueur : ArticulatedFurnitureDoor)
    /// 2. Table basse vitree bois-verre
    /// </summary>
    public class AdvancedRecipeCraftStation : MonoBehaviour, IWorkshopMachineInteractable
    {
        public GameObject armoirePrefab;
        public GameObject tableVitreePrefab;
        public Transform spawnPoint;
        public TextMesh stationLabelText;

        private int _selectedRecipe; // 0 = Armoire portes battantes, 1 = Table basse vitree

        private void Start()
        {
            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged += RefreshLabel;
            RefreshLabel();
        }

        private void OnDestroy()
        {
            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged -= RefreshLabel;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "cycle")
                return _selectedRecipe == 0 ? "RECETTE : ARMOIRE BATTANTE" : "RECETTE : TABLE VITREE";
            return _selectedRecipe == 0
                ? "ASSEMBLER ARMOIRE (1 CP + 1 CHARN.)"
                : "ASSEMBLER TABLE VITREE (1 CP + 1 VERRE)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "cycle")
            {
                _selectedRecipe = (_selectedRecipe + 1) % 2;
                RefreshLabel();
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.65f);
                return true;
            }

            return CraftSelectedRecipe() != null;
        }

        public FinishedFurniture CraftSelectedRecipe()
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            if (c == null) return null;

            Vector3 pos = spawnPoint != null ? spawnPoint.position : transform.position + transform.forward * 1.1f;

            if (_selectedRecipe == 0)
            {
                // Armoire a portes battantes : 1 Contreplaque + 1 Boite Charnieres
                if (c.plywoodCount < 1 || c.hingesCount < 1 || armoirePrefab == null)
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.75f);
                    return null;
                }
                c.ConsumeAdvancedMaterials(plywood: 1, glass: 0, fabric: 0, hinges: 1);
                GameObject go = Instantiate(armoirePrefab, pos, Quaternion.identity);
                go.name = "Armoire_Portes_Battantes";
                FinishedFurniture ff = go.GetComponent<FinishedFurniture>() ?? go.AddComponent<FinishedFurniture>();
                ff.furnitureName = "Armoire_Portes_Battantes";
                ff.saleValue = 320;
                ff.wasSandedBeforeVarnish = true;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, pos, 0.9f);
                RefreshLabel();
                return ff;
            }
            else
            {
                // Table basse vitree bois-verre : 1 Contreplaque + 1 Plaque de Verre
                if (c.plywoodCount < 1 || c.glassCount < 1 || tableVitreePrefab == null)
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.75f);
                    return null;
                }
                c.ConsumeAdvancedMaterials(plywood: 1, glass: 1, fabric: 0, hinges: 0);
                GameObject go = Instantiate(tableVitreePrefab, pos, Quaternion.identity);
                go.name = "Table_Basse_Vitree";
                FinishedFurniture ff = go.GetComponent<FinishedFurniture>() ?? go.AddComponent<FinishedFurniture>();
                ff.furnitureName = "Table_Basse_Vitree";
                ff.saleValue = 290;
                ff.wasSandedBeforeVarnish = true;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, pos, 0.9f);
                RefreshLabel();
                return ff;
            }
        }

        public void SelectRecipe(int idx)
        {
            _selectedRecipe = Mathf.Clamp(idx, 0, 1);
            RefreshLabel();
        }

        public void RefreshLabel()
        {
            if (stationLabelText == null) return;
            CareerProgressionManager c = CareerProgressionManager.Instance;
            int cp = c != null ? c.plywoodCount : 0;
            int vr = c != null ? c.glassCount : 0;
            int ch = c != null ? c.hingesCount : 0;
            string rec = _selectedRecipe == 0 ? "ARMOIRE BATTANTE (1CP+1CH)" : "TABLE VITREE (1CP+1VR)";
            stationLabelText.text = $"ASSEMBLAGE AVANCE\n{rec}\nSTOCK: CP:{cp} VR:{vr} CH:{ch}";
        }
    }
}

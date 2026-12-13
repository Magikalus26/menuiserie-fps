using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Feuille / Rouleau de plan physique imprime par Atelier_Imprimante_Plans (Plan_Meuble_Physique).
    /// Saisissable en main (E, regle stricte 1 seul objet en main) et posable sur Atelier_Pupitre_Plan (E)
    /// pour activer la surbrillance douce des materiaux et les guides visuels sur les machines.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class BlueprintSheetItem : MonoBehaviour, IWorkshopMachineInteractable
    {
        public int furnitureIndex;
        public bool isMountedOnLectern;

        public Rigidbody Rb { get; private set; }
        public FurnitureBlueprintDef Definition => FurnitureCatalog.GetByIndex(furnitureIndex);

        private TextMesh _sheetText;

        private void Awake()
        {
            Rb = GetComponent<Rigidbody>();
            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
            EnsureSheetLabel();
        }

        public void InitializePlan(int catalogIndex)
        {
            furnitureIndex = Mathf.Clamp(catalogIndex, 0, FurnitureCatalog.All.Length - 1);
            gameObject.name = $"Plan_{Definition.Id}";
            EnsureSheetLabel();
            RefreshLabel();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (isMountedOnLectern)
                return $"RETIRER PLAN : {Definition.DisplayName.ToUpperInvariant()} [E]";
            return $"PRENDRE PLAN : {Definition.DisplayName.ToUpperInvariant()} [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null) return false;

            // Si le plan est monte sur le pupitre, le retirer proprement et le donner en main
            if (isMountedOnLectern && BlueprintGuidanceSystem.Instance != null)
            {
                return BlueprintGuidanceSystem.Instance.RemovePlanToPlayer(player);
            }

            if (player.HasAnythingInHand)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.5f);
                return true;
            }

            if (Rb != null)
            {
                Rb.isKinematic = false;
                Rb.useGravity = true;
                player.PublicGrabRigidbody(Rb, null);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.55f);
                return true;
            }
            return false;
        }

        private void EnsureSheetLabel()
        {
            if (_sheetText != null) return;
            Transform existing = transform.Find("Label_Plan_Feuille");
            if (existing != null)
            {
                _sheetText = existing.GetComponent<TextMesh>();
                return;
            }
            GameObject go = new GameObject("Label_Plan_Feuille");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0.02f, 0.015f, 0f);
            go.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            _sheetText = go.AddComponent<TextMesh>();
            _sheetText.fontSize = 36;
            _sheetText.characterSize = 0.0052f;
            _sheetText.anchor = TextAnchor.MiddleCenter;
            _sheetText.alignment = TextAlignment.Center;
            _sheetText.fontStyle = FontStyle.Bold;
            _sheetText.color = new Color(0.94f, 0.98f, 1.0f, 1f);
        }

        public void RefreshLabel()
        {
            if (_sheetText == null) return;
            FurnitureBlueprintDef def = Definition;
            _sheetText.text = $"PLAN ARCHITECTE\n{def.DisplayName}\n{def.DimensionsLabel}\nVALEUR ~{def.BasePriceEur} EUR";
        }

        public void SetMountedVisualMode(bool mounted)
        {
            // Lorsqu'il est pose a plat sur le pupitre sous les pinces, la feuille 3D reste 100 % VISIBLE
            // et PupitreStepGuideUI affiche proprement les consignes par-dessus sans chevaucher _sheetText!
            if (_sheetText != null) _sheetText.gameObject.SetActive(!mounted);
            Renderer[] rends = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
                if (rends[i] != null && rends[i].gameObject.name != "Label_Plan_Feuille")
                    rends[i].enabled = true;
        }
    }
}

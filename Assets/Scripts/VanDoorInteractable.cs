using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Zone cliquable sur Utilitaire_Trafic :
    /// - "doors" : ouvre/ferme les portes arriere battantes (Porte_Arriere_G & Porte_Arriere_D)
    /// - "cargo" : charge / decharge du bois ou des meubles finis dans la soute arrimee
    /// - "drive" : achete le fourgon (600 EUR) ou entre au volant pour conduire
    /// </summary>
    public class VanDoorInteractable : MonoBehaviour, IWorkshopMachineInteractable
    {
        public VanController van;
        public string actionType = "doors";

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (van == null) van = GetComponentInParent<VanController>();
            return van != null ? van.GetInteractionLabel(actionType) : "UTILITAIRE";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (van == null) van = GetComponentInParent<VanController>();
            return van != null && van.HandlePlayerInteraction(player, actionType);
        }
    }
}

using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Composant interactif place sur les comptoirs, rayons, guichets, ATM, lits et portes du village.
    /// Delegue son action a VillageServices (Brico Materiaux, Mairie, Poste-Banque, Supermarche, Caravane, Garage).
    /// </summary>
    public class VillageServiceInteractable : MonoBehaviour, IWorkshopMachineInteractable
    {
        public VillageServices services;
        public string serviceActionId = "brico_wood";
        public int parameterIndex = 0;

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (services == null) services = FindAnyObjectByType<VillageServices>();
            return services != null ? services.GetServiceLabel(serviceActionId, parameterIndex) : "INTERAGIR";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (services == null) services = FindAnyObjectByType<VillageServices>();
            if (services == null) return false;
            return services.ExecuteServiceAction(player, serviceActionId, parameterIndex, transform.position);
        }
    }
}

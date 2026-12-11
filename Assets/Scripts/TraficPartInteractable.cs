using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Zone d'interaction individuelle sur une portiere, capot, siege conducteur, lecteur de carte,
    /// bouton Start/Stop ou soute du Renault Trafic 2026.
    /// Compatible touche E, clic gauche PC, tap iPhone 16e et DualSense R2.
    /// </summary>
    public class TraficPartInteractable : MonoBehaviour, IWorkshopMachineInteractable
    {
        public TraficVehicleController vehicle;
        public string partId = "door_driver";

        private void Awake()
        {
            if (vehicle == null)
                vehicle = GetComponentInParent<TraficVehicleController>();
            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (vehicle == null) vehicle = GetComponentInParent<TraficVehicleController>();
            return vehicle != null ? vehicle.GetPartActionLabel(partId) : "TRAFIC 2026";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (vehicle == null) vehicle = GetComponentInParent<TraficVehicleController>();
            return vehicle != null && vehicle.InteractWithPart(player, partId);
        }
    }
}

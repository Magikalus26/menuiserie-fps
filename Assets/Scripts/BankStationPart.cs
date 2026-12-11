using UnityEngine;

namespace MenuiserieFPS
{
    public enum BankPartKind
    {
        AtmScreen = 0,
        AtmKeypad = 1,
        AtmCardReader = 2,
        MonnayeurScreen = 3,
        MonnayeurHopper = 4,
        ChequeScreen = 5,
        ChequeSlot = 6,
        GuichetBell = 7,
        GuichetScreen = 8,
        GuichetTray = 9
    }

    /// <summary>
    /// Relais d'interaction diegetique 3D (PC clic/E + iPhone 16e tap tactile)
    /// pose sur chaque element interactif des 4 equipements de la Banque du Village.
    /// </summary>
    public class BankStationPart : MonoBehaviour, IWorkshopMachineInteractable
    {
        public BankSystemsController controller;
        public BankPartKind partKind;

        private Collider _col;

        private void Awake()
        {
            _col = GetComponent<Collider>();
            if (controller == null)
                controller = GetComponentInParent<BankSystemsController>();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (controller == null) return "BANQUE DU VILLAGE";

            FPSInteractionController fps = UnityEngine.Object.FindAnyObjectByType<FPSInteractionController>();
            Vector3 hitPoint = transform.position;
            bool hasHit = TryGetCurrentLookHitPoint(fps, out hitPoint);

            return controller.GetPartHoverLabel(partKind, fps, hasHit, hitPoint);
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (controller == null) return false;

            Vector3 hitPoint = transform.position;
            bool hasHit = TryGetCurrentLookHitPoint(player, out hitPoint);

            return controller.HandlePartInteract(partKind, player, hasHit, hitPoint);
        }

        private bool TryGetCurrentLookHitPoint(FPSInteractionController fps, out Vector3 hitPoint)
        {
            hitPoint = transform.position;
            Camera cam = fps != null && fps.playerCamera != null ? fps.playerCamera : Camera.main;
            if (cam == null) return false;

            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (_col != null && _col.Raycast(ray, out RaycastHit selfHit, 4.5f))
            {
                hitPoint = selfHit.point;
                return true;
            }
            if (Physics.Raycast(ray, out RaycastHit hit, 4.5f, ~0, QueryTriggerInteraction.Collide))
            {
                hitPoint = hit.point;
                return true;
            }
            return false;
        }
    }
}

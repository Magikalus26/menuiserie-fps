using UnityEngine;

namespace MenuiserieFPS
{
    public enum MairiePartKind
    {
        CadastreScreen = 0,
        MaquetteHouse = 1,
        NoticeBoard = 2,
        TicketDispenser = 3
    }

    /// <summary>
    /// Relais d'interaction diegetique 3D dans la Mairie (Ecran Cadastre, 5 Maisons sur Maquette 3D,
    /// Panneau d'Affichage Municipal, Distributeur de tickets).
    /// </summary>
    public class MairieInteractablePart : MonoBehaviour, IWorkshopMachineInteractable
    {
        public MairieSystemsController controller;
        public MairiePartKind partKind;
        public int houseIndex = 1; // 1..5 pour Maquette_Maison_1..5

        private Collider _col;

        private void Awake()
        {
            _col = GetComponent<Collider>();
            if (controller == null)
                controller = GetComponentInParent<MairieSystemsController>();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (controller == null) return "MAIRIE DU VILLAGE";
            FPSInteractionController fps = UnityEngine.Object.FindAnyObjectByType<FPSInteractionController>();
            bool hasHit = TryGetLookHitPoint(fps, out Vector3 hitPt);
            return controller.GetPartHoverLabel(partKind, houseIndex, hasHit, hitPt);
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (controller == null) return false;
            bool hasHit = TryGetLookHitPoint(player, out Vector3 hitPt);
            return controller.HandlePartInteract(partKind, houseIndex, player, hasHit, hitPt);
        }

        private bool TryGetLookHitPoint(FPSInteractionController fps, out Vector3 hitPt)
        {
            hitPt = transform.position;
            Camera cam = fps != null && fps.playerCamera != null ? fps.playerCamera : Camera.main;
            if (cam == null) return false;
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (_col != null && _col.Raycast(ray, out RaycastHit h, 5.0f))
            {
                hitPt = h.point;
                return true;
            }
            return false;
        }
    }
}

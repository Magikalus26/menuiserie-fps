using UnityEngine;

namespace MenuiserieFPS
{
    public enum BoutiquePartKind
    {
        Podium = 0,
        PriceTag = 1,
        RegisterScreen = 2,
        CashDrawer = 3,
        CounterBell = 4
    }

    /// <summary>
    /// Relais d'interaction diegetique 3D dans la Boutique du Joueur (PC E/clic & iPhone 16e tap) :
    /// - Podium_Vente_1..6 : exposer un meuble tenu en main (E) ou le reprendre.
    /// - Podium_Etiquette_1..6 : ajuster directement le prix (Conseille, +10%, +20%, +30%, -10%).
    /// - Boutique_Caisse_Ecran : ouvrir/fermer la boutique, voir l'historique & encaisser.
    /// - Boutique_Tiroir_Caisse : ouvrir physiquement le tiroir-caisse et recuperer l'argent.
    /// - Boutique_Sonnette : sonner la clochette de comptoir.
    /// </summary>
    public class BoutiqueInteractablePart : MonoBehaviour, IWorkshopMachineInteractable
    {
        public PlayerShopController controller;
        public BoutiquePartKind partKind;
        public int podiumIndex = 1; // 1..6

        private Collider _col;

        private void Awake()
        {
            _col = GetComponent<Collider>();
            if (controller == null)
                controller = GetComponentInParent<PlayerShopController>();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (controller == null) return "BOUTIQUE ARTISAN";
            FPSInteractionController fps = UnityEngine.Object.FindAnyObjectByType<FPSInteractionController>();
            bool hasHit = TryGetLookHitPoint(fps, out Vector3 hitPt);
            return controller.GetPartHoverLabel(partKind, podiumIndex, fps, hasHit, hitPt);
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (controller == null) return false;
            bool hasHit = TryGetLookHitPoint(player, out Vector3 hitPt);
            return controller.HandlePartInteract(partKind, podiumIndex, player, hasHit, hitPt);
        }

        private bool TryGetLookHitPoint(FPSInteractionController fps, out Vector3 hitPt)
        {
            hitPt = transform.position;
            Camera cam = fps != null && fps.playerCamera != null ? fps.playerCamera : Camera.main;
            if (cam == null) return false;
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (_col != null && _col.Raycast(ray, out RaycastHit h, 4.8f))
            {
                hitPt = h.point;
                return true;
            }
            return false;
        }
    }
}

using UnityEngine;

namespace MenuiserieFPS
{
    public enum SupermarketCategory
    {
        Primeurs = 0,
        Boulangerie = 1,
        Epicerie = 2,
        Boissons = 3,
        Frais = 4
    }

    /// <summary>
    /// Produit alimentaire physique expose en rayon dans Batiment_Supermarche_Complet.
    /// - Rigidbody.isKinematic = true tant qu'il est en rayon (60 FPS constants iPhone 16e).
    /// - Saisissable un par un avec E (ou ajoute au panier de courses tenu en main).
    /// - Reapprovisionnement automatique en rayon apres 20 secondes des qu'il est pris.
    /// - Une fois paye en caisse (isPaid = true), consommable avec E pour restaurer
    ///   l'energie/endurance et appliquer un bonus de vitesse de travail a l'atelier.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class SupermarketItem : MonoBehaviour, IWorkshopMachineInteractable
    {
        public string itemName = "Pomme Rouge";
        public SupermarketCategory category = SupermarketCategory.Primeurs;
        public int priceEur = 2;
        public float energyRestore = 20f;
        public float speedBoostSeconds = 45f;

        public bool isPaid = false;
        public bool isScanned = false;
        public bool isOnShelf = true;
        public bool isInBasket = false;
        public bool isOnBelt = false;

        [HideInInspector] public int shelfSlotIndex = -1;
        [HideInInspector] public SupermarketSystem ownerSystem;
        [HideInInspector] public SupermarketCheckout currentCheckout;

        private Rigidbody _rb;
        private Renderer[] _renderers;
        private MaterialPropertyBlock _mpb;
        private bool _isHovered;
        private bool _restockNotified;

        public Rigidbody Rb => _rb != null ? _rb : (_rb = GetComponent<Rigidbody>());

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
            _renderers = GetComponentsInChildren<Renderer>(true);
            _mpb = new MaterialPropertyBlock();
        }

        public void ConfigureOnShelf(
            SupermarketSystem sys,
            int slotIdx,
            string label,
            SupermarketCategory cat,
            int price,
            float energy,
            float boostSec)
        {
            ownerSystem = sys;
            shelfSlotIndex = slotIdx;
            itemName = label;
            category = cat;
            priceEur = price;
            energyRestore = energy;
            speedBoostSeconds = boostSec;
            isPaid = false;
            isScanned = false;
            isOnShelf = true;
            isInBasket = false;
            isOnBelt = false;
            _restockNotified = false;

            if (Rb != null)
            {
                Rb.isKinematic = true;
                Rb.useGravity = false;
            }
        }

        public void SetHovered(bool hovered)
        {
            if (_isHovered == hovered) return;
            _isHovered = hovered;
            if (_renderers == null || _mpb == null) return;

            Color emit = hovered ? new Color(0.20f, 0.30f, 0.14f, 1f) : Color.black;
            for (int i = 0; i < _renderers.Length; i++)
            {
                if (_renderers[i] == null) continue;
                _renderers[i].GetPropertyBlock(_mpb);
                _mpb.SetColor("_EmissionColor", emit);
                _renderers[i].SetPropertyBlock(_mpb);
            }
        }

        public void NotifyTakenFromShelf()
        {
            isOnShelf = false;
            if (!_restockNotified && ownerSystem != null && shelfSlotIndex >= 0)
            {
                _restockNotified = true;
                ownerSystem.ScheduleSlotRestock(shelfSlotIndex, 20f);
            }
        }

        public string GetActionLabel(WoodCraftPiece heldPiece, string actionTag)
        {
            FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
            if (fps != null && fps.HeldObject != null)
            {
                if (fps.HeldObject.GetComponent<SupermarketBasket>() != null && !isInBasket && !isOnBelt)
                    return $"PANIER + {itemName} ({priceEur} EUR)";
                return "MAINS PLEINES (A POSER)";
            }

            if (isOnBelt && !isPaid)
                return $"{itemName} ({priceEur} EUR) - PAYER SUR TPE";

            return isPaid
                ? $"PRENDRE {itemName} (PAYE | +{Mathf.RoundToInt(energyRestore)} NRJ)"
                : $"PRENDRE {itemName} ({priceEur} EUR)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldPiece, string actionTag)
        {
            if (player == null || isInBasket) return false;

            // Si le joueur tient un panier de supermarche, ajoute l'article dedans !
            if (player.HeldObject != null)
            {
                SupermarketBasket basket = player.HeldObject.GetComponent<SupermarketBasket>();
                if (basket != null && !isOnBelt)
                {
                    if (basket.TryAddItem(this))
                    {
                        NotifyTakenFromShelf();
                        return true;
                    }
                    return false;
                }
                return false;
            }

            if (player.HasAnythingInHand) return false;

            // Si l'article etait sur le tapis non paye, on peut le reprendre (retire de la caisse)
            if (isOnBelt && currentCheckout != null)
            {
                currentCheckout.RemoveItemFromBelt(this);
            }

            NotifyTakenFromShelf();
            isOnBelt = false;
            SetHovered(false);
            transform.SetParent(null, true);
            Rb.isKinematic = false;
            player.PublicGrabRigidbody(Rb, null);
            return true;
        }

        public bool ConsumeIfPaid(FPSInteractionController player)
        {
            if (!isPaid) return false;

            if (player != null && player.HeldObject == gameObject)
                player.ReleaseHeldObject();

            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.ApplyFoodBoost(energyRestore, speedBoostSeconds);

            AudioSource.PlayClipAtPoint(
                WorkshopAudioSynthesizer.DeliveryChimeClip,
                player != null ? player.transform.position : transform.position,
                0.55f);

            Destroy(gameObject);
            return true;
        }
    }
}

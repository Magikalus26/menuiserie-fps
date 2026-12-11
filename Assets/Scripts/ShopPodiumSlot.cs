using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Podium d'exposition individuel (Podium_Vente_1..6) dans Boutique_Joueur_Attenante.
    /// - Permet de poser un meuble fini (FinishedFurniture) sur le podium.
    /// - Permet de fixer le prix directement sur l'etiquette physique du podium (ou prix conseille).
    /// - Les clients PNJ de PlayerFurnitureShop examinent et achetent les meubles exposes.
    /// </summary>
    public class ShopPodiumSlot : MonoBehaviour, IWorkshopMachineInteractable
    {
        [Header("Configuration du podium")]
        public int podiumIndex = 1;
        public Transform displayAnchor;
        public TextMesh priceTagText;

        public FinishedFurniture DisplayedFurniture { get; private set; }
        public int AskingPrice { get; private set; }
        public int RecommendedPrice => DisplayedFurniture != null ? Mathf.Max(20, DisplayedFurniture.saleValue) : 0;
        public bool HasFurniture => DisplayedFurniture != null;

        private void Start()
        {
            RefreshPriceTag();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "price_up" && HasFurniture)
                return $"PRIX +10 EUR ({AskingPrice} EUR)";
            if (actionTag == "price_down" && HasFurniture)
                return $"PRIX -10 EUR ({AskingPrice} EUR)";
            if (HasFurniture)
                return $"AJUSTER PRIX ({AskingPrice} EUR)";

            FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
            if (fps != null && fps.HeldObject != null && fps.HeldObject.GetComponent<FinishedFurniture>() != null)
                return $"EXPOSER SUR PODIUM {podiumIndex}";

            return $"PODIUM {podiumIndex} (VIDE)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "price_up" && HasFurniture)
            {
                AdjustPrice(10);
                return true;
            }
            if (actionTag == "price_down" && HasFurniture)
            {
                AdjustPrice(-10);
                return true;
            }

            // Si le joueur tient un meuble fini et que le podium est vide : on l'expose !
            if (!HasFurniture && player != null && player.HeldObject != null)
            {
                FinishedFurniture furn = player.HeldObject.GetComponent<FinishedFurniture>();
                if (furn != null && !furn.isDelivered)
                {
                    PlaceFurniture(player, furn);
                    return true;
                }
            }

            // Sinon si un meuble est expose, cliquer ajuste son prix (cycle +15 EUR autour du prix conseille)
            if (HasFurniture)
            {
                int maxPrice = Mathf.RoundToInt(RecommendedPrice * 1.5f);
                int minPrice = Mathf.Max(20, Mathf.RoundToInt(RecommendedPrice * 0.7f));
                int next = AskingPrice + 15;
                if (next > maxPrice) next = minPrice;
                SetAskingPrice(next);
                return true;
            }

            return false;
        }

        public void PlaceFurniture(FPSInteractionController player, FinishedFurniture furniture)
        {
            if (furniture == null || HasFurniture) return;

            player?.ReleaseIfHolding(furniture.gameObject);
            DisplayedFurniture = furniture;

            Rigidbody rb = furniture.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            Vector3 pos = displayAnchor != null ? displayAnchor.position : transform.position + Vector3.up * 0.45f;
            furniture.transform.SetPositionAndRotation(pos, transform.rotation);
            AskingPrice = RecommendedPrice;

            RefreshPriceTag();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, pos, 0.75f);
        }

        public void AdjustPrice(int delta)
        {
            if (!HasFurniture) return;
            int minP = Mathf.Max(15, Mathf.RoundToInt(RecommendedPrice * 0.5f));
            int maxP = Mathf.RoundToInt(RecommendedPrice * 2.0f);
            SetAskingPrice(Mathf.Clamp(AskingPrice + delta, minP, maxP));
        }

        public void SetAskingPrice(int newPrice)
        {
            AskingPrice = Mathf.Max(15, newPrice);
            RefreshPriceTag();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.5f);
        }

        public int CompleteSaleAndClear()
        {
            if (!HasFurniture) return 0;
            int soldPrice = AskingPrice;
            FinishedFurniture sold = DisplayedFurniture;
            DisplayedFurniture = null;
            AskingPrice = 0;

            if (sold != null)
            {
                sold.isDelivered = true;
                Destroy(sold.gameObject);
            }

            RefreshPriceTag();
            return soldPrice;
        }

        public void RefreshPriceTag()
        {
            if (priceTagText == null) return;
            if (!HasFurniture)
            {
                priceTagText.text = $"PODIUM {podiumIndex}\nLIBRE";
            }
            else
            {
                string verni = DisplayedFurniture.isVarnished ? " (VERNI)" : "";
                priceTagText.text = $"{DisplayedFurniture.furnitureName}{verni}\nPRIX : {AskingPrice} EUR\n(CONSEILLE {RecommendedPrice})";
            }
        }
    }
}

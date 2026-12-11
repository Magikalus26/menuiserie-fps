using System;
using UnityEngine;

namespace MenuiserieFPS
{
    [Serializable]
    public class VillagerOrder
    {
        public string title;
        public string requiredFurnitureKeyword; // "Tabouret", "Table", "Commode", "Armoire"
        public bool requiresVarnish;
        public int baseValue;
        public int boostedReward; // +40% par rapport a la vente libre
        public int deadlineDay;
        public bool isAccepted;
    }

    /// <summary>
    /// Panneau physique des Commandes Villageois devant l'atelier/boutique (Panneau_Commandes_Village) :
    /// - Affiche 3 commandes aleatoires avec delai et recompense majoree (+40 %).
    /// - Cliquer sur une carte accepte la commande ; apporter un meuble fini correspondant au panneau
    ///   (ou en zone de livraison) valide la commande et verse la recompense majoree.
    /// </summary>
    public class VillageOrderBoard : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static VillageOrderBoard Instance { get; private set; }

        [Header("Affichages 3D sur Carte_Commande_1..3")]
        public TextMesh[] cardTexts = new TextMesh[3];
        public VillagerOrder[] activeOrders = new VillagerOrder[3];

        public int CompletedOrdersCount { get; private set; }

        private static readonly (string title, string keyword, bool varnish, int basePrice)[] OrderTemplates =
        {
            ("Tabouret\nPin brut",            "Tabouret", false, 120),
            ("Table basse\nNoyer verni",      "Table",    true,  260),
            ("Commode\nChene massif",         "Commode",  false, 280),
            ("Armoire\nPortes battantes",     "Armoire",  false, 320),
            ("Table basse\nVitree bois-verre","Vitree",   false, 290),
            ("Tabouret\nFinition vernie",     "Tabouret", true,  180),
        };

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            for (int i = 0; i < 3; i++)
                activeOrders[i] = GenerateOrder(i);
            RefreshCards();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
            if (fps != null && fps.HeldObject != null)
            {
                FinishedFurniture furn = fps.HeldObject.GetComponent<FinishedFurniture>();
                if (furn != null && FindMatchingOrderIndex(furn) >= 0)
                    return "LIVRER COMMANDE (+40%)";
            }

            if (actionTag == "card_0") return FormatCardAction(0);
            if (actionTag == "card_1") return FormatCardAction(1);
            if (actionTag == "card_2") return FormatCardAction(2);
            return "COMMANDES VILLAGEOIS";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player != null && player.HeldObject != null)
            {
                FinishedFurniture furn = player.HeldObject.GetComponent<FinishedFurniture>();
                if (furn != null && TryFulfillWithFurniture(furn, player))
                    return true;
            }

            int idx = actionTag == "card_0" ? 0 : (actionTag == "card_1" ? 1 : (actionTag == "card_2" ? 2 : 0));
            if (activeOrders[idx] != null)
            {
                activeOrders[idx].isAccepted = !activeOrders[idx].isAccepted;
                RefreshCards();
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.7f);
                return true;
            }
            return false;
        }

        public int FindMatchingOrderIndex(FinishedFurniture furniture)
        {
            if (furniture == null) return -1;
            string fname = furniture.furnitureName ?? "";
            for (int i = 0; i < activeOrders.Length; i++)
            {
                VillagerOrder o = activeOrders[i];
                if (o == null) continue;
                bool nameOk = fname.IndexOf(o.requiredFurnitureKeyword, StringComparison.OrdinalIgnoreCase) >= 0;
                bool varnishOk = !o.requiresVarnish || furniture.isVarnished;
                if (nameOk && varnishOk) return i;
            }
            return -1;
        }

        public bool TryFulfillWithFurniture(FinishedFurniture furniture, FPSInteractionController player = null)
        {
            int idx = FindMatchingOrderIndex(furniture);
            if (idx < 0) return false;

            VillagerOrder order = activeOrders[idx];
            furniture.isDelivered = true;
            player?.ReleaseIfHolding(furniture.gameObject);

            // Recompense majoree +40 % par rapport a la vente libre + cheque physique bonus a encaisser a la Banque !
            int reward = Mathf.Max(order.boostedReward, Mathf.RoundToInt(furniture.saleValue * 1.40f));
            CareerProgressionManager.Instance?.AddCash(reward, countAsFurnitureSale: true);
            int bonusCheque = Mathf.Max(40, Mathf.RoundToInt(reward * 0.25f));
            BankChequeItem.SpawnPhysicalCheque(
                null,
                transform.position + transform.forward * 0.45f + Vector3.up * 0.95f,
                Quaternion.identity,
                "Prime Commande",
                "Client Village",
                bonusCheque);
            CompletedOrdersCount++;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 1.0f);
            Destroy(furniture.gameObject);

            // Remplace la commande validee par une nouvelle commande villageoise
            activeOrders[idx] = GenerateOrder(idx + CompletedOrdersCount);
            RefreshCards();
            return true;
        }

        private VillagerOrder GenerateOrder(int seedOffset)
        {
            int currentDay = CareerProgressionManager.Instance != null ? CareerProgressionManager.Instance.dayNumber : 1;
            var tpl = OrderTemplates[Mathf.Abs(seedOffset) % OrderTemplates.Length];
            return new VillagerOrder
            {
                title = tpl.title,
                requiredFurnitureKeyword = tpl.keyword,
                requiresVarnish = tpl.varnish,
                baseValue = tpl.basePrice,
                boostedReward = Mathf.RoundToInt(tpl.basePrice * 1.40f),
                deadlineDay = currentDay + 2 + (Mathf.Abs(seedOffset) % 3),
                isAccepted = false
            };
        }

        private string FormatCardAction(int i)
        {
            VillagerOrder o = activeOrders[i];
            if (o == null) return "COMMANDE";
            return o.isAccepted ? $"SUIVIE ({o.boostedReward} EUR)" : $"ACCEPTER ({o.boostedReward} EUR)";
        }

        public void RefreshCards()
        {
            for (int i = 0; i < cardTexts.Length && i < activeOrders.Length; i++)
            {
                if (cardTexts[i] == null || activeOrders[i] == null) continue;
                VillagerOrder o = activeOrders[i];
                string tag = o.isAccepted ? "[EN COURS]\n" : "";
                cardTexts[i].text = $"{tag}{o.title}\n{o.boostedReward} EUR (+40%)\nDELAI : J{o.deadlineDay}";
            }
        }
    }
}

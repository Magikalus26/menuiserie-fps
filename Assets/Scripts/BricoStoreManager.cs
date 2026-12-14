using UnityEngine;

namespace MenuiserieFPS
{
    public enum BricoProductCategory
    {
        WoodPlank,
        WoodBeam,
        WoodMassif,
        WoodPanel,
        AdvancedMaterial,
        ToolPack,
        Consumable,
        MachineVoucher,
        WorkshopStorage
    }

    /// <summary>
    /// Gestionnaire central du magasin Brico Materiaux (references chariot, portique antivol et notification paiement).
    /// </summary>
    public class BricoStoreManager : MonoBehaviour
    {
        public GameObject plancheBrutePrefab;
        public GameObject poutreBrutePrefab;
        public GameObject boisMassifPrefab;
        public GameObject panneauLargePrefab;
        public GameObject contreplaquePrefab;
        public GameObject verrePrefab;
        public GameObject coussinPrefab;
        public GameObject boiteCharnieresPrefab;
        public Material fallbackCardMaterial;

        public BricoShoppingCart shoppingCart;
        public AntiTheftGate antiTheftGate;

        public void OnItemPaid(BricoMerchandiseItem item)
        {
            if (shoppingCart != null)
                shoppingCart.RefreshCounter();
            if (antiTheftGate != null)
                antiTheftGate.ReevaluateImmediate();
        }
    }
}

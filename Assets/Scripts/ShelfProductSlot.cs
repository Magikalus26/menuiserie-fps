using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Emplacement physique d'etagere (ShelfSlot) dans Magasin_Brico_Grand.
    /// Reapprovisionne de maniere centralisee par ShelfStockPopulator (zero Update par slot -> 60 FPS iPhone 16e!).
    /// </summary>
    public class ShelfProductSlot : MonoBehaviour
    {
        public GameObject productPrefab;
        public BricoStoreManager storeManager;
        public string productId;
        public string displayName = "Article";
        public int price = 25;
        public BricoProductCategory category = BricoProductCategory.WoodPlank;
        public WoodSpecies woodSpecies = WoodSpecies.Pin;
        public int subIndex;
        public Vector3 itemLocalOffset = Vector3.zero;
        public Vector3 itemLocalEuler = Vector3.zero;
        public Vector3 itemLocalScale = Vector3.one;
        public bool isSmallDetailProduct = true;
        public float restockDelaySeconds = 20f;

        [System.NonSerialized]
        public StoreProductItem currentItem;

        private float _restockTimer = -1f;

        public bool IsEmpty => currentItem == null;

        private void Start()
        {
            if (currentItem == null)
                SpawnProductOnShelf();
        }

        public void TickRestock(float dt, Transform playerTransform)
        {
            if (currentItem != null) return;

            if (_restockTimer > 0f)
            {
                _restockTimer -= dt;
                return;
            }

            bool playerFarEnough = playerTransform == null
                || Vector3.Distance(playerTransform.position, transform.position) > 2.2f;

            if (playerFarEnough)
                SpawnProductOnShelf();
        }

        public void NotifyProductTaken(StoreProductItem taken)
        {
            if (currentItem == taken)
            {
                currentItem = null;
                _restockTimer = restockDelaySeconds;
            }
        }

        public StoreProductItem SpawnProductOnShelf()
        {
            if (productPrefab == null) return null;

            GameObject go = Object.Instantiate(productPrefab, transform);
            go.name = $"Produit_{productId}";
            go.layer = 0;
            go.SetActive(true);
            go.transform.localPosition = itemLocalOffset;
            go.transform.localRotation = Quaternion.Euler(itemLocalEuler);
            go.transform.localScale = itemLocalScale;

            StoreProductItem item = ShelfProductStack.ConfigurePhysicalShelfItem(
                go, storeManager, productId, displayName, price, category, woodSpecies, subIndex,
                isSmallDetailProduct, parentStack: null, originSlot: this);

            currentItem = item;
            _restockTimer = -1f;
            return item;
        }
    }
}

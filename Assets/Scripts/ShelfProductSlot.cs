using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Emplacement physique d'etagere (ShelfSlot) dans Magasin_Brico_Grand.
    /// Instancie le VRAI prefab jouable du produit (isKinematic = true, isPaid = false) directement sur l'etagere.
    /// Lorsque le joueur prend l'objet (touche E), l'emplacement devient vide et se reapprovisionne automatiquement
    /// apres 15 secondes (ou des que le joueur s'eloigne).
    /// </summary>
    public class ShelfProductSlot : MonoBehaviour
    {
        [Header("Produit physique reel instancie sur cet emplacement")]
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
        public float restockDelaySeconds = 15f;

        [Header("Instance actuelle sur l'etagere (null si emplacement vide)")]
        public StoreProductItem currentItem;

        private float _restockTimer = -1f;
        private Transform _playerTransform;

        public bool IsEmpty => currentItem == null;

        private void Start()
        {
            if (currentItem == null)
                SpawnProductOnShelf();
        }

        private void Update()
        {
            if (currentItem != null) return;

            if (_restockTimer > 0f)
            {
                _restockTimer -= Time.deltaTime;
                return;
            }

            // Reapprovisionne des que les 15s sont ecoulees ET que le joueur ne se tient pas juste colle au slot
            if (_playerTransform == null)
            {
                FPSInteractionController p = Object.FindAnyObjectByType<FPSInteractionController>();
                if (p != null) _playerTransform = p.transform;
            }

            bool playerFarEnough = _playerTransform == null
                || Vector3.Distance(_playerTransform.position, transform.position) > 2.2f;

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

        /// <summary>
        /// Instancie le vrai prefab physique sur l'etagere (utilisable aussi bien en Edit Mode pour construire la scene qu'en Play Mode pour le restock).
        /// </summary>
        public StoreProductItem SpawnProductOnShelf()
        {
            if (productPrefab == null) return null;

            GameObject go = Object.Instantiate(productPrefab, transform);
            go.name = $"Produit_{productId}";
            go.SetActive(true);
            go.transform.localPosition = itemLocalOffset;
            go.transform.localRotation = Quaternion.Euler(itemLocalEuler);
            go.transform.localScale = itemLocalScale;

            // S'assurer que l'objet a un collider actif et un Rigidbody cinematique sur l'etagere
            if (go.GetComponentInChildren<Collider>() == null)
            {
                BoxCollider bc = go.AddComponent<BoxCollider>();
                bc.size = new Vector3(0.32f, 0.20f, 0.32f);
            }

            Rigidbody rb = go.GetComponent<Rigidbody>();
            if (rb == null) rb = go.AddComponent<Rigidbody>();
            rb.mass = 2.0f;
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            // Appliquer l'essence reelle pour les pieces de bois (Pin, Hetre, Chene, Erable, Noyer)
            WoodCraftPiece wood = go.GetComponent<WoodCraftPiece>();
            if (wood != null && wood.Data != null)
            {
                wood.Data.species = woodSpecies;
                wood.Data.ApplySpeciesMaterial();
            }

            // Si c'est un outil jouable PowerDrillTool, il reste non-equipe tant qu'il n'est pas paye
            PowerDrillTool tool = go.GetComponent<PowerDrillTool>();
            if (tool != null)
                tool.isUnlocked = false;

            StoreProductItem item = go.GetComponent<StoreProductItem>();
            if (item == null) item = go.AddComponent<StoreProductItem>();
            item.originSlot = this;
            item.isOnShelf = true;
            item.isSmallDetailProduct = isSmallDetailProduct;
            item.productId = productId;
            item.displayName = displayName;
            item.price = price;
            item.category = category;
            item.woodSpecies = woodSpecies;
            item.subIndex = subIndex;
            item.isPaid = false;

            currentItem = item;
            _restockTimer = -1f;
            return item;
        }
    }
}

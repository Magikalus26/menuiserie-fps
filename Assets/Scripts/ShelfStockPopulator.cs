using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Pile verticale reelle de planches, poutres, bois massif ou panneaux sur un bras de rack cantilever.
    /// Contient de 6 a 10 vrais produits physiques empiles : le joueur prend toujours celui du dessus avec E,
    /// et un nouvel exemplaire se reapprovisionne au sommet apres 20 secondes si le joueur s'est eloigne.
    /// </summary>
    public class ShelfProductStack : MonoBehaviour
    {
        public GameObject productPrefab;
        public BricoStoreManager storeManager;
        public string productId;
        public string displayName = "Planche";
        public int price = 25;
        public BricoProductCategory category = BricoProductCategory.WoodPlank;
        public WoodSpecies woodSpecies = WoodSpecies.Pin;
        public int subIndex;
        public int maxStackCount = 8;
        public float itemHeightStep = 0.042f;
        public Vector3 itemLocalEuler = new Vector3(0f, 90f, 0f);
        public Vector3 itemLocalScale = Vector3.one;
        public float restockIntervalSeconds = 20f;

        public List<StoreProductItem> stackedItems = new List<StoreProductItem>();

        private float _restockTimer;
        private Transform _playerTransform;

        public int CurrentCount
        {
            get
            {
                CleanupList();
                return stackedItems.Count;
            }
        }

        private void Start()
        {
            CleanupList();
            if (stackedItems.Count == 0)
                PopulateFullStack();
            else
                RebindExistingItems();
        }

        private void Update()
        {
            CleanupList();
            if (stackedItems.Count >= maxStackCount)
            {
                _restockTimer = restockIntervalSeconds;
                return;
            }

            if (_restockTimer > 0f)
            {
                _restockTimer -= Time.deltaTime;
                return;
            }

            if (_playerTransform == null)
            {
                FPSInteractionController p = Object.FindAnyObjectByType<FPSInteractionController>();
                if (p != null) _playerTransform = p.transform;
            }

            if (_playerTransform == null || Vector3.Distance(_playerTransform.position, transform.position) > 2.4f)
            {
                SpawnOneOnTop();
                _restockTimer = restockIntervalSeconds;
            }
        }

        public void PopulateFullStack()
        {
            CleanupList();
            while (stackedItems.Count < maxStackCount)
                SpawnOneOnTop();
        }

        public StoreProductItem SpawnOneOnTop()
        {
            if (productPrefab == null) return null;
            int idx = stackedItems.Count;

            GameObject go = Object.Instantiate(productPrefab, transform);
            go.name = $"Pile_{productId}_{idx + 1:00}";
            go.layer = 0; // Default interactive layer (identique aux outils de l'atelier)
            go.SetActive(true);
            go.transform.localPosition = new Vector3(0f, idx * itemHeightStep, 0f);
            go.transform.localRotation = Quaternion.Euler(itemLocalEuler);
            go.transform.localScale = itemLocalScale;

            StoreProductItem item = ConfigurePhysicalShelfItem(
                go, storeManager, productId, displayName, price, category, woodSpecies, subIndex,
                isSmallDetail: false, parentStack: this, originSlot: null);

            stackedItems.Add(item);
            return item;
        }

        public StoreProductItem GetTopItem()
        {
            CleanupList();
            if (stackedItems.Count == 0) return null;
            return stackedItems[stackedItems.Count - 1];
        }

        /// <summary>
        /// Prend toujours le produit situe tout en haut de la pile avec E (ou le place dans le chariot).
        /// </summary>
        public bool TakeTopItem(FPSInteractionController player)
        {
            StoreProductItem top = GetTopItem();
            if (top == null || player == null) return false;

            if (player.PushedCart != null)
            {
                if (player.PushedCart.IsFull)
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.7f);
                    return true;
                }
                stackedItems.Remove(top);
                top.DetachFromShelf();
                player.PushedCart.AddItem(top);
                _restockTimer = restockIntervalSeconds;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.65f);
                return true;
            }

            if (player.HasAnythingInHand)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.55f);
                return true;
            }

            stackedItems.Remove(top);
            top.DetachFromShelf();
            _restockTimer = restockIntervalSeconds;
            player.PublicGrabRigidbody(top.Rb, top.GetComponent<WoodCraftPiece>());
            return true;
        }

        private void RebindExistingItems()
        {
            for (int i = 0; i < stackedItems.Count; i++)
            {
                if (stackedItems[i] != null)
                    stackedItems[i].parentStack = this;
            }
        }

        private void CleanupList()
        {
            for (int i = stackedItems.Count - 1; i >= 0; i--)
            {
                if (stackedItems[i] == null || !stackedItems[i].isOnShelf)
                    stackedItems.RemoveAt(i);
            }
        }

        public static StoreProductItem ConfigurePhysicalShelfItem(
            GameObject go, BricoStoreManager storeMgr, string productId, string displayName, int price,
            BricoProductCategory category, WoodSpecies woodSpecies, int subIndex,
            bool isSmallDetail, ShelfProductStack parentStack, ShelfProductSlot originSlot)
        {
            go.layer = 0;
            foreach (Transform t in go.GetComponentsInChildren<Transform>(true))
                t.gameObject.layer = 0;

            BoxCollider bc = go.GetComponent<BoxCollider>();
            if (bc == null)
            {
                Collider anyCol = go.GetComponentInChildren<Collider>();
                if (anyCol == null)
                {
                    bc = go.AddComponent<BoxCollider>();
                    bc.size = new Vector3(0.28f, 0.18f, 0.28f);
                }
                else
                {
                    anyCol.isTrigger = false;
                }
            }
            else
            {
                bc.isTrigger = false;
                // Garantie une zone de visee minimale agreable meme pour les petits objets (crayons, tourillons, charnieres)
                Vector3 sz = bc.size;
                bc.size = new Vector3(Mathf.Max(sz.x, 0.12f), Mathf.Max(sz.y, 0.10f), Mathf.Max(sz.z, 0.12f));
            }

            Rigidbody rb = go.GetComponent<Rigidbody>();
            if (rb == null) rb = go.AddComponent<Rigidbody>();
            rb.mass = 1.8f;
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            // Essence reelle pour les pieces de bois + GPU Instancing sur tous les materiaux (1 draw call par produit!)
            WoodCraftPiece wood = go.GetComponent<WoodCraftPiece>();
            if (wood != null && wood.Data != null)
            {
                wood.Data.species = woodSpecies;
                wood.Data.ApplySpeciesMaterial();
            }

            PowerDrillTool tool = go.GetComponent<PowerDrillTool>();
            if (tool != null)
                tool.isUnlocked = false;

            Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < rends.Length; r++)
            {
                if (rends[r] == null) continue;
                Material[] mats = rends[r].sharedMaterials;
                for (int m = 0; m < mats.Length; m++)
                {
                    if (mats[m] != null && !mats[m].enableInstancing)
                        mats[m].enableInstancing = true;
                }
            }

            StoreProductItem item = go.GetComponent<StoreProductItem>();
            if (item == null) item = go.AddComponent<StoreProductItem>();
            item.parentStack = parentStack;
            item.originSlot = originSlot;
            item.isOnShelf = true;
            item.isSmallDetailProduct = isSmallDetail;
            item.productId = productId;
            item.displayName = displayName;
            item.price = price;
            item.category = category;
            item.woodSpecies = woodSpecies;
            item.subIndex = subIndex;
            item.isPaid = false;

            if (go.GetComponent<DiegeticHighlight>() == null)
                go.AddComponent<DiegeticHighlight>();

            return item;
        }
    }

    /// <summary>
    /// Remplit automatiquement et abondamment tous les rayons de Magasin_Brico_Grand avec de vrais produits physiques :
    /// - Piles de 6 a 10 planches/poutres/panneaux en Allee 1 (ShelfProductStack)
    /// - Alignements de 4 a 6 outils identiques cote a cote en Allee 2 (ShelfProductSlot)
    /// - Facing magasin de 8 a 12 pots de vernis, colles, boites vis/clous/quincaillerie en Allee 3
    /// - Multiples exemplaires de machines et panneaux muraux XS a XL en Allee 4
    /// Optimise 60 FPS iPhone 16e : tous isKinematic = true en rayon + GPU Instancing + SRP Batcher + restock 20s.
    /// </summary>
    public class ShelfStockPopulator : MonoBehaviour
    {
        public int totalStockedSlots;
        public int totalStockedStacks;
        public int totalPhysicalProducts;

        /// <summary>
        /// Cree une pile verticale reelle (6 a 10 pieces) sur un rack cantilever.
        /// </summary>
        public ShelfProductStack AddWoodStack(
            BricoStoreManager storeMgr, GameObject prefab, string id, string displayName, int price,
            BricoProductCategory cat, WoodSpecies species, int subIndex,
            Vector3 localPos, Vector3 localEuler, Vector3 localScale,
            int stackCount, float heightStep)
        {
            GameObject stackGo = new GameObject($"ShelfStack_{id}");
            stackGo.transform.SetParent(transform, false);
            stackGo.transform.localPosition = localPos;

            ShelfProductStack stack = stackGo.AddComponent<ShelfProductStack>();
            stack.productPrefab = prefab;
            stack.storeManager = storeMgr;
            stack.productId = id;
            stack.displayName = displayName;
            stack.price = price;
            stack.category = cat;
            stack.woodSpecies = species;
            stack.subIndex = subIndex;
            stack.maxStackCount = stackCount;
            stack.itemHeightStep = heightStep;
            stack.itemLocalEuler = localEuler;
            stack.itemLocalScale = localScale;
            stack.restockIntervalSeconds = 20f;

            stack.PopulateFullStack();

            totalStockedStacks++;
            totalPhysicalProducts += stackCount;
            return stack;
        }

        /// <summary>
        /// Genere une rangee continue de piles cote a cote sur toute la longueur d'un niveau de rayon bois/materiaux,
        /// avec un ecart realiste de 2 a 3 cm (gapMeters) entre chaque pile et option de profondeur multi-rangees.
        /// Chaque piece de chaque pile reste un vrai objet physique recuperable par le haut avec E (isKinematic = true + GPU Instancing).
        /// </summary>
        public void AddContinuousStackRow(
            BricoStoreManager storeMgr,
            float startZ, float endZ, float shelfY, float[] rowXs,
            float itemLengthAlongZ, float gapMeters,
            int stackCountPerPile, float heightStep,
            Vector3 localEuler, Vector3 localScale,
            (GameObject prefab, string idPrefix, string displayName, int price, BricoProductCategory cat, WoodSpecies species, int subIndex)[] sequence)
        {
            if (sequence == null || sequence.Length == 0 || rowXs == null || rowXs.Length == 0) return;

            float pitchZ = itemLengthAlongZ + Mathf.Max(0.02f, gapMeters);
            int totalAlongZ = Mathf.Max(1, Mathf.FloorToInt((endZ - startZ + gapMeters) / pitchZ));

            for (int iz = 0; iz < totalAlongZ; iz++)
            {
                float cz = startZ + itemLengthAlongZ * 0.5f + iz * pitchZ;
                // Repartit les essences/materiaux de maniere continue et equilibree d'un bout a l'autre du rayon
                int seqIdx = Mathf.Min(sequence.Length - 1, (iz * sequence.Length) / totalAlongZ);
                var spec = sequence[seqIdx];

                for (int ix = 0; ix < rowXs.Length; ix++)
                {
                    string pileId = $"{spec.idPrefix}_R{ix + 1}_{iz + 1:00}";
                    AddWoodStack(
                        storeMgr, spec.prefab, pileId, spec.displayName, spec.price,
                        spec.cat, spec.species, spec.subIndex,
                        new Vector3(rowXs[ix], shelfY, cz), localEuler, localScale,
                        stackCountPerPile, heightStep);
                }
            }
        }

        /// <summary>
        /// Cree un facing complet de magasin (ex: 4 a 6 outils cote a cote, ou 8 a 12 pots/boites en largeur x profondeur).
        /// Chaque exemplaire est son propre ShelfProductSlot (restock auto 20s) contenant un vrai prefab physique!
        /// </summary>
        public void AddFacingGrid(
            BricoStoreManager storeMgr, GameObject prefab, string idPrefix, string displayName, int price,
            BricoProductCategory cat, WoodSpecies species, int subIndex,
            Vector3 startLocalPos, Vector3 localEuler, Vector3 localScale,
            int countAlongZ, float stepZ, int countAlongX, float stepX, bool isSmallDetail)
        {
            int idx = 0;
            for (int iz = 0; iz < countAlongZ; iz++)
            {
                for (int ix = 0; ix < countAlongX; ix++)
                {
                    idx++;
                    Vector3 pos = startLocalPos + new Vector3(ix * stepX, 0f, iz * stepZ);
                    GameObject slotGo = new GameObject($"ShelfSlot_{idPrefix}_{idx:00}");
                    slotGo.transform.SetParent(transform, false);
                    slotGo.transform.localPosition = pos;

                    ShelfProductSlot slot = slotGo.AddComponent<ShelfProductSlot>();
                    slot.productPrefab = prefab;
                    slot.storeManager = storeMgr;
                    slot.productId = $"{idPrefix}_{idx:00}";
                    slot.displayName = displayName;
                    slot.price = price;
                    slot.category = cat;
                    slot.woodSpecies = species;
                    slot.subIndex = subIndex;
                    slot.itemLocalEuler = localEuler;
                    slot.itemLocalScale = localScale;
                    slot.isSmallDetailProduct = isSmallDetail;
                    slot.restockDelaySeconds = 20f;

                    slot.SpawnProductOnShelf();
                    totalStockedSlots++;
                    totalPhysicalProducts++;
                }
            }
        }
    }
}

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MenuiserieFPS
{
    /// <summary>
    /// Pile verticale reelle de planches, poutres, bois massif ou panneaux sur un niveau de rack Brico Depot.
    /// Contient de 6 a 10 couches empilees : le joueur prend toujours la piece du dessus avec E,
    /// et le reapprovisionnement est pilote de maniere centralisee par ShelfStockPopulator (zero Update par pile!).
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
        public bool isHighReserveOnly;

        [System.NonSerialized]
        public List<StoreProductItem> stackedItems = new List<StoreProductItem>();

        private float _restockTimer;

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

        public void TickRestock(float dt, Transform playerTransform)
        {
            if (isHighReserveOnly) return;
            CleanupList();
            if (stackedItems.Count >= maxStackCount)
            {
                _restockTimer = restockIntervalSeconds;
                return;
            }

            if (_restockTimer > 0f)
            {
                _restockTimer -= dt;
                return;
            }

            if (playerTransform == null || Vector3.Distance(playerTransform.position, transform.position) > 2.4f)
            {
                SpawnOneOnTop();
                _restockTimer = restockIntervalSeconds;
            }
        }

        public void PopulateFullStack()
        {
            if (isHighReserveOnly)
            {
                if (transform.childCount > 0) return;
                for (int i = 0; i < maxStackCount; i++)
                {
                    if (productPrefab == null) break;
                    GameObject go = Object.Instantiate(productPrefab, transform);
                    go.name = $"Reserve_{productId}_{i + 1:00}";
                    go.SetActive(true);
                    go.transform.localPosition = new Vector3(0f, i * itemHeightStep, 0f);
                    go.transform.localRotation = Quaternion.Euler(itemLocalEuler);
                    go.transform.localScale = itemLocalScale;
                    foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                    Rigidbody rb = go.GetComponent<Rigidbody>();
                    if (rb != null) { rb.isKinematic = true; rb.useGravity = false; rb.detectCollisions = false; }
                    WoodCraftPiece w = go.GetComponent<WoodCraftPiece>();
                    if (w != null && w.Data != null) { w.Data.species = woodSpecies; w.Data.ApplySpeciesMaterial(); }
                    Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
                    for (int r = 0; r < rends.Length; r++)
                    {
                        if (rends[r] == null) continue;
                        foreach (Material m in rends[r].sharedMaterials)
                            if (m != null && !m.enableInstancing) m.enableInstancing = true;
                    }
                }
                return;
            }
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
            go.layer = 0;
            go.SetActive(true);
            go.transform.localPosition = new Vector3(0f, idx * itemHeightStep, 0f);
            go.transform.localRotation = Quaternion.Euler(itemLocalEuler);
            go.transform.localScale = itemLocalScale;

            if (isHighReserveOnly)
            {
                // Niveau 4 (reserve haute d'entrepot a 4-5m) : zero collider/physics pour 60 FPS iPhone 16e, 100% GPU Instancing!
                foreach (Collider c in go.GetComponentsInChildren<Collider>(true)) c.enabled = false;
                Rigidbody rb = go.GetComponent<Rigidbody>();
                if (rb != null) { rb.isKinematic = true; rb.useGravity = false; rb.detectCollisions = false; }
                WoodCraftPiece w = go.GetComponent<WoodCraftPiece>();
                if (w != null && w.Data != null) { w.Data.species = woodSpecies; w.Data.ApplySpeciesMaterial(); }
                Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
                for (int r = 0; r < rends.Length; r++)
                {
                    if (rends[r] == null) continue;
                    foreach (Material m in rends[r].sharedMaterials)
                        if (m != null && !m.enableInstancing) m.enableInstancing = true;
                }
                return null;
            }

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
                Vector3 sz = bc.size;
                bc.size = new Vector3(Mathf.Max(sz.x, 0.12f), Mathf.Max(sz.y, 0.10f), Mathf.Max(sz.z, 0.12f));
            }

            Rigidbody rb = go.GetComponent<Rigidbody>();
            if (rb == null) rb = go.AddComponent<Rigidbody>();
            rb.mass = 1.8f;
            rb.isKinematic = true;
            rb.useGravity = false;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            WoodCraftPiece wood = go.GetComponent<WoodCraftPiece>();
            if (wood != null && wood.Data != null)
            {
                wood.Data.species = woodSpecies;
                wood.Data.ApplySpeciesMaterial();
            }

            PowerDrillTool tool = go.GetComponent<PowerDrillTool>();
            if (tool != null)
                tool.isUnlocked = false;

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

            item.InitializeShelfOptimizations();
            return item;
        }
    }

    /// <summary>
    /// Remplissage automatique integral des 4 niveaux des racks materiaux facon Brico Depot (zero vide!)
    /// + pilotage centralise du reapprovisionnement et du culling de proximite (0 Update par produit -> 60 FPS iPhone 16e!).
    /// </summary>
    public class ShelfStockPopulator : MonoBehaviour
    {
        public int totalStockedSlots;
        public int totalStockedStacks;
        public int totalPhysicalProducts;

        private ShelfProductStack[] _allStacks;
        private ShelfProductSlot[] _allSlots;
        private Transform _playerTransform;
        private Transform _camTransform;
        private float _cullTimer;
        private float _restockTickTimer;
        private const float SmallProductCullDistanceSq = 26f * 26f;

        private void Start()
        {
            // Force le SRP Batcher pour garantir un minimum de draw calls sur Safari iOS
            GraphicsSettings.useScriptableRenderPipelineBatching = true;

            _allStacks = GetComponentsInChildren<ShelfProductStack>(true);
            _allSlots = GetComponentsInChildren<ShelfProductSlot>(true);
        }

        private void Update()
        {
            // 1. Culling de proximite des petits objets (3x/sec)
            _cullTimer -= Time.deltaTime;
            if (_cullTimer <= 0f)
            {
                _cullTimer = 0.35f;
                RunCentralizedCulling();
            }

            // 2. Reapprovisionnement centralise des piles & slots vides (1x/sec -> quasi 0 ms CPU!)
            _restockTickTimer -= Time.deltaTime;
            if (_restockTickTimer <= 0f)
            {
                const float step = 1.0f;
                _restockTickTimer = step;

                if (_playerTransform == null)
                {
                    FPSInteractionController p = Object.FindAnyObjectByType<FPSInteractionController>();
                    if (p != null) _playerTransform = p.transform;
                }

                if (_allStacks != null)
                {
                    for (int i = 0; i < _allStacks.Length; i++)
                        if (_allStacks[i] != null) _allStacks[i].TickRestock(step, _playerTransform);
                }

                if (_allSlots != null)
                {
                    for (int i = 0; i < _allSlots.Length; i++)
                        if (_allSlots[i] != null) _allSlots[i].TickRestock(step, _playerTransform);
                }
            }
        }

        private void RunCentralizedCulling()
        {
            if (_camTransform == null && Camera.main != null)
                _camTransform = Camera.main.transform;
            if (_camTransform == null) return;

            Vector3 camPos = _camTransform.position;
            List<StoreProductItem> smallList = StoreProductItem.SmallShelfProducts;
            for (int i = smallList.Count - 1; i >= 0; i--)
            {
                StoreProductItem p = smallList[i];
                if (p == null)
                {
                    smallList.RemoveAt(i);
                    continue;
                }
                bool hide = p.isOnShelf && !p.IsInCart
                    && (p.transform.position - camPos).sqrMagnitude > SmallProductCullDistanceSq;
                p.SetCulledHidden(hide);
            }
        }

        /// <summary>
        /// Calcule dynamiquement pileCount = Floor(rackLength / (itemWidth + 0.02f)) et depthRows sur rackDepth
        /// pour remplir 100 % de la longueur et profondeur d'un niveau de rack sans AUCUN espace vide !
        /// </summary>
        public void FillRackLevelAutomatically(
            BricoStoreManager storeMgr,
            float rackStartZ, float rackEndZ,
            float rackBackX, float rackDepth,
            float shelfTopY,
            float itemWidthAlongZ, float itemDepthAlongX,
            int stackHeight, float heightStep,
            Vector3 localEuler, Vector3 localScale,
            (GameObject prefab, string idPrefix, string displayName, int price, BricoProductCategory cat, WoodSpecies species, int subIndex)[] sequence,
            int maxDepthRows = 3,
            bool isHighReserve = false)
        {
            if (sequence == null || sequence.Length == 0) return;

            float rackLength = Mathf.Max(itemWidthAlongZ, rackEndZ - rackStartZ);
            // Formule exacte demandee : pileCount = FloorToInt(bayLength / (itemWidth + 0.02f))
            int pileCount = Mathf.Max(1, Mathf.FloorToInt(rackLength / (itemWidthAlongZ + 0.02f)));
            float evenStepZ = rackLength / pileCount;

            int depthRows = Mathf.Clamp(Mathf.FloorToInt(rackDepth / (itemDepthAlongX + 0.025f)), 1, maxDepthRows);
            float usedDepth = depthRows * itemDepthAlongX + (depthRows - 1) * 0.025f;
            float frontBiasX = rackBackX + (rackDepth - usedDepth) * 0.5f + itemDepthAlongX * 0.5f;

            for (int iz = 0; iz < pileCount; iz++)
            {
                float cz = rackStartZ + evenStepZ * (iz + 0.5f);
                int seqIdx = Mathf.Min(sequence.Length - 1, (iz * sequence.Length) / pileCount);
                var spec = sequence[seqIdx];

                for (int ix = 0; ix < depthRows; ix++)
                {
                    float cx = frontBiasX + ix * (itemDepthAlongX + 0.025f);
                    string pileId = $"{spec.idPrefix}_L{(int)(shelfTopY * 10)}_R{ix + 1}_{iz + 1:00}";
                    AddWoodStack(
                        storeMgr, spec.prefab, pileId, spec.displayName, spec.price,
                        spec.cat, spec.species, spec.subIndex,
                        new Vector3(cx, shelfTopY, cz), localEuler, localScale,
                        stackHeight, heightStep, isHighReserve);
                }
            }
        }

        public ShelfProductStack AddWoodStack(
            BricoStoreManager storeMgr, GameObject prefab, string id, string displayName, int price,
            BricoProductCategory cat, WoodSpecies species, int subIndex,
            Vector3 localPos, Vector3 localEuler, Vector3 localScale,
            int stackCount, float heightStep, bool isHighReserve = false)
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
            stack.isHighReserveOnly = isHighReserve;

            // Instancie automatiquement dans Start() au lancement (evite de gonfler/corrompre level0 WebGL!)
            if (Application.isPlaying)
                stack.PopulateFullStack();

            totalStockedStacks++;
            totalPhysicalProducts += stackCount;
            return stack;
        }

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

                    if (Application.isPlaying)
                        slot.SpawnProductOnShelf();
                    totalStockedSlots++;
                    totalPhysicalProducts++;
                }
            }
        }
    }
}

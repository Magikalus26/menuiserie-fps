using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MenuiserieFPS
{
    /// <summary>
    /// Remplissage automatique integral des 5 niveaux x 5 travees des racks materiaux facon Brico Depot (zero vide!)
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
        private const float SmallProductCullDistanceSq = 28f * 28f;

        private void Start()
        {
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
        /// Remplit une travee de rack en alignant les pieces parallelement a la longueur du rack (axe Z) :
        /// - Espacement horizontal strict : itemLengthAlongZ + 0.03f entre piles en Z et itemWidthAlongX + 0.03f entre rangees en X.
        /// - Espacement vertical strict : itemHeight + 0.004f (zero Z-fighting!).
        /// - Pose proprement la piece du bas a shelfTopY + itemHeight * 0.5f + 0.003f (zero clipping dans les lisses metalliques!).
        /// </summary>
        public void FillRackLevelAutomatically(
            BricoStoreManager storeMgr,
            float rackStartZ, float rackEndZ,
            float rackBackX, float rackDepth,
            float shelfTopY,
            float itemLengthAlongZ, float itemWidthAlongX,
            float itemHeight,
            int stackHeight,
            Vector3 localEuler, Vector3 localScale,
            (GameObject prefab, string idPrefix, string displayName, int price, BricoProductCategory cat, WoodSpecies species, int subIndex)[] sequence,
            int maxDepthRows = 3,
            bool isHighReserve = false)
        {
            if (sequence == null || sequence.Length == 0) return;

            const float horizontalGap = 0.03f;
            const float verticalGap = 0.004f;
            float heightStep = itemHeight + verticalGap;
            float firstItemCenterY = shelfTopY + itemHeight * 0.5f + 0.003f;

            float rackLength = Mathf.Max(itemLengthAlongZ, rackEndZ - rackStartZ);
            int pileCount = Mathf.Max(1, Mathf.FloorToInt((rackLength + horizontalGap) / (itemLengthAlongZ + horizontalGap)));
            float usedLenZ = pileCount * itemLengthAlongZ + (pileCount - 1) * horizontalGap;
            float startCenterZ = rackStartZ + (rackLength - usedLenZ) * 0.5f + itemLengthAlongZ * 0.5f;

            int depthRows = Mathf.Clamp(Mathf.FloorToInt((rackDepth + horizontalGap) / (itemWidthAlongX + horizontalGap)), 1, maxDepthRows);
            float usedDepthX = depthRows * itemWidthAlongX + (depthRows - 1) * horizontalGap;
            float startCenterX = rackBackX + (rackDepth - usedDepthX) * 0.5f + itemWidthAlongX * 0.5f;

            for (int iz = 0; iz < pileCount; iz++)
            {
                float cz = startCenterZ + iz * (itemLengthAlongZ + horizontalGap);
                int seqIdx = Mathf.Min(sequence.Length - 1, (iz * sequence.Length) / pileCount);
                var spec = sequence[seqIdx];

                for (int ix = 0; ix < depthRows; ix++)
                {
                    float cx = startCenterX + ix * (itemWidthAlongX + horizontalGap);
                    string pileId = $"{spec.idPrefix}_L{(int)(shelfTopY * 10)}_R{ix + 1}_{iz + 1:00}";
                    AddWoodStack(
                        storeMgr, spec.prefab, pileId, spec.displayName, spec.price,
                        spec.cat, spec.species, spec.subIndex,
                        new Vector3(cx, firstItemCenterY, cz), localEuler, localScale,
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

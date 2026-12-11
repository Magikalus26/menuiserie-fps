using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Pile verticale reelle de planches, poutres, bois massif ou panneaux sur un niveau de rack Brico Depot.
    /// Contient plusieurs couches empilees avec espacement vertical strict (itemHeight + 0.004f) sans Z-fighting :
    /// le joueur prend toujours la piece du dessus avec E (ou bouton tactile mobile),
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
        public float itemHeightStep = 0.049f;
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
                bc.size = new Vector3(Mathf.Max(sz.x, 0.12f), Mathf.Max(sz.y, 0.03f), Mathf.Max(sz.z, 0.12f));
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
}

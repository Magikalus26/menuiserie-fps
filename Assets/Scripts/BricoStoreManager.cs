using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Gestionnaire central du magasin Brico Materiaux (fabrication des articles physiques pris en rayon + liaisons).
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

        public BricoMerchandiseItem SpawnMerchandiseItem(BricoShelfDisplay shelf, Vector3 worldPos)
        {
            GameObject go = null;
            bool addWoodComponent = false;

            switch (shelf.category)
            {
                case BricoProductCategory.WoodPlank:
                    go = InstantiatePrefabOrBox(plancheBrutePrefab, worldPos, new Vector3(1.15f, 0.04f, 0.18f), shelf.previewMaterial);
                    addWoodComponent = true;
                    break;
                case BricoProductCategory.WoodBeam:
                    go = InstantiatePrefabOrBox(poutreBrutePrefab, worldPos, new Vector3(1.15f, 0.10f, 0.10f), shelf.previewMaterial);
                    addWoodComponent = true;
                    break;
                case BricoProductCategory.WoodMassif:
                    go = InstantiatePrefabOrBox(boisMassifPrefab, worldPos, new Vector3(1.15f, 0.12f, 0.24f), shelf.previewMaterial);
                    addWoodComponent = true;
                    break;
                case BricoProductCategory.WoodPanel:
                    go = InstantiatePrefabOrBox(panneauLargePrefab, worldPos, new Vector3(0.75f, 0.035f, 0.55f), shelf.previewMaterial);
                    addWoodComponent = true;
                    break;
                case BricoProductCategory.AdvancedMaterial:
                {
                    GameObject[] prefabs = { contreplaquePrefab, verrePrefab, coussinPrefab, boiteCharnieresPrefab };
                    GameObject p = prefabs[Mathf.Clamp(shelf.subIndex, 0, prefabs.Length - 1)];
                    go = InstantiatePrefabOrBox(p, worldPos, new Vector3(0.45f, 0.12f, 0.35f), shelf.previewMaterial);
                    if (shelf.subIndex == 0 || shelf.subIndex == 1)
                        addWoodComponent = true;
                    break;
                }
                default:
                    go = InstantiatePrefabOrBox(null, worldPos, new Vector3(0.36f, 0.20f, 0.28f), shelf.previewMaterial != null ? shelf.previewMaterial : fallbackCardMaterial);
                    break;
            }

            go.name = $"Article_{shelf.productId}";
            if (go.GetComponent<Collider>() == null)
            {
                BoxCollider bc = go.AddComponent<BoxCollider>();
                bc.size = new Vector3(0.4f, 0.2f, 0.3f);
            }

            Rigidbody rb = go.GetComponent<Rigidbody>();
            if (rb == null) rb = go.AddComponent<Rigidbody>();
            rb.mass = 2.0f;
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            if (addWoodComponent)
            {
                WoodCraftPiece wc = go.GetComponent<WoodCraftPiece>() ?? go.AddComponent<WoodCraftPiece>();
                WoodData wd = go.GetComponent<WoodData>() ?? go.AddComponent<WoodData>();
                if (shelf.category == BricoProductCategory.AdvancedMaterial && shelf.subIndex == 0)
                {
                    wc.pieceType = WoodPieceType.PlaqueContreplaque;
                    wd.species = WoodSpecies.Contreplaque;
                }
                else if (shelf.category == BricoProductCategory.AdvancedMaterial && shelf.subIndex == 1)
                {
                    wc.pieceType = WoodPieceType.PlaqueVerre;
                    wd.species = WoodSpecies.Verre;
                }
                else
                {
                    wd.species = shelf.woodSpecies;
                }
                wd.ApplySpeciesMaterial();
            }

            BricoMerchandiseItem merch = go.AddComponent<BricoMerchandiseItem>();
            merch.productId = shelf.productId;
            merch.displayName = shelf.displayName;
            merch.price = shelf.price;
            merch.category = shelf.category;
            merch.woodSpecies = shelf.woodSpecies;
            merch.subIndex = shelf.subIndex;
            merch.isPaid = false;

            GameObject lblGo = new GameObject("Badge");
            lblGo.transform.SetParent(go.transform, false);
            lblGo.transform.localPosition = new Vector3(0f, 0.18f, 0f);
            TextMesh tm = lblGo.AddComponent<TextMesh>();
            tm.fontSize = 34;
            tm.characterSize = 0.008f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontStyle = FontStyle.Bold;
            merch.StatusBadgeText = tm;
            merch.RefreshBadge();

            return merch;
        }

        public void OnItemPaid(BricoMerchandiseItem item)
        {
            if (shoppingCart != null)
                shoppingCart.RefreshCounter();
            if (antiTheftGate != null)
                antiTheftGate.ReevaluateImmediate();
        }

        private static GameObject InstantiatePrefabOrBox(GameObject prefab, Vector3 pos, Vector3 fallbackSize, Material mat)
        {
            if (prefab != null)
            {
                GameObject inst = Object.Instantiate(prefab, pos, Quaternion.identity);
                inst.SetActive(true);
                return inst;
            }
            GameObject cube = GameObject.CreatePrimitive(PrimitiveType.Cube);
            cube.transform.position = pos;
            cube.transform.localScale = fallbackSize;
            if (mat != null)
                cube.GetComponent<Renderer>().sharedMaterial = mat;
            return cube;
        }
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Controleur complet du Supermarche du Village (Batiment_Supermarche_Complet) :
    /// - Portes vitrees coulissantes automatiques (ouverture douce a l'approche).
    /// - Stockage automatique des 4 zones avec de vrais produits physiques saisissables (GPU Instancing,
    ///   zero Z-fighting, Rigidbody.isKinematic = true en rayon) + reapprovisionnement apres 20 secondes.
    /// - Distributeur de paniers de courses physiques (Supermarche_Paniers_Pile).
    /// - Surveillance des 4 portiques antivol en sortie (alarme si sortie avec produit non paye).
    /// </summary>
    public class SupermarketSystem : MonoBehaviour, IWorkshopMachineInteractable
    {
        public Transform slidingDoorLeft;
        public Transform slidingDoorRight;
        public Transform basketPileTransform;
        public Transform[] securityGates;

        private Vector3 _doorLClosedLocal;
        private Vector3 _doorRClosedLocal;
        private float _doorOpenFactor;
        private bool _doorsInitialized;

        private struct ShelfSlotSpec
        {
            public Vector3 localPos;
            public Vector3 localEuler;
            public Vector3 scale;
            public PrimitiveType primitive;
            public string itemName;
            public SupermarketCategory category;
            public int priceEur;
            public float energy;
            public float boostSec;
            public int materialIndex;
            public float restockTimer;
            public bool pendingRestock;
        }

        private readonly List<ShelfSlotSpec> _slots = new List<ShelfSlotSpec>();
        private Material[] _productMaterials;
        private Transform _productsRoot;
        private Transform _playerTf;
        private FPSInteractionController _fps;

        private bool _playerWasInside;
        private float _alarmCooldown;

        private void Start()
        {
            InitDoors();
            InitBasketPileProxy();
            CreateSharedInstancedProductMaterials();
            PopulateAllFourZones();
        }

        private void InitDoors()
        {
            if (slidingDoorLeft != null) _doorLClosedLocal = slidingDoorLeft.localPosition;
            if (slidingDoorRight != null) _doorRClosedLocal = slidingDoorRight.localPosition;
            _doorsInitialized = slidingDoorLeft != null && slidingDoorRight != null;
        }

        private void InitBasketPileProxy()
        {
            if (basketPileTransform == null) return;
            BoxCollider bc = basketPileTransform.GetComponent<BoxCollider>();
            if (bc == null)
            {
                bc = basketPileTransform.gameObject.AddComponent<BoxCollider>();
                MeshFilter mf = basketPileTransform.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    bc.center = mf.sharedMesh.bounds.center;
                    bc.size = mf.sharedMesh.bounds.size + new Vector3(0.08f, 0.08f, 0.08f);
                }
                else
                {
                    bc.size = new Vector3(0.55f, 0.85f, 0.45f);
                }
            }
            MachineButtonProxy proxy = basketPileTransform.GetComponent<MachineButtonProxy>();
            if (proxy == null) proxy = basketPileTransform.gameObject.AddComponent<MachineButtonProxy>();
            proxy.targetMachine = this;
            proxy.actionTag = "take_basket";
        }

        private void Update()
        {
            if (_fps == null)
            {
                _fps = FindAnyObjectByType<FPSInteractionController>();
                if (_fps != null) _playerTf = _fps.transform;
            }

            UpdateAutomaticDoors();
            UpdateRestockTimers();
            UpdateSecurityGates();
        }

        private void UpdateAutomaticDoors()
        {
            if (!_doorsInitialized || _playerTf == null) return;

            // En local Unity, l'entree double porte est a (0, 0.12, -6.85)
            Vector3 localPlayer = transform.InverseTransformPoint(_playerTf.position);
            Vector2 deltaDoor = new Vector2(localPlayer.x, localPlayer.z - (-6.85f));
            bool shouldOpen = deltaDoor.sqrMagnitude < (3.8f * 3.8f) && Mathf.Abs(localPlayer.y) < 3.0f;

            float target = shouldOpen ? 1f : 0f;
            if (Mathf.Abs(_doorOpenFactor - target) > 0.001f)
            {
                _doorOpenFactor = Mathf.MoveTowards(_doorOpenFactor, target, Time.deltaTime * 2.4f);
                float slide = 1.12f * _doorOpenFactor;
                // Chaque vantail coulisse vers l'exterieur (loin de x = 0)
                float dirL = _doorLClosedLocal.x < 0f ? -1f : 1f;
                float dirR = _doorRClosedLocal.x < 0f ? -1f : 1f;
                slidingDoorLeft.localPosition = _doorLClosedLocal + new Vector3(dirL * slide, 0f, 0f);
                slidingDoorRight.localPosition = _doorRClosedLocal + new Vector3(dirR * slide, 0f, 0f);
            }
        }

        private void UpdateRestockTimers()
        {
            float dt = Time.deltaTime;
            for (int i = 0; i < _slots.Count; i++)
            {
                ShelfSlotSpec spec = _slots[i];
                if (!spec.pendingRestock) continue;
                spec.restockTimer -= dt;
                if (spec.restockTimer <= 0f)
                {
                    spec.pendingRestock = false;
                    spec.restockTimer = 0f;
                    _slots[i] = spec;
                    SpawnProductForSlot(i);
                }
                else
                {
                    _slots[i] = spec;
                }
            }
        }

        private void UpdateSecurityGates()
        {
            if (_playerTf == null || _fps == null) return;
            if (_alarmCooldown > 0f) _alarmCooldown -= Time.deltaTime;

            Vector3 lp = transform.InverseTransformPoint(_playerTf.position);
            bool inside = Mathf.Abs(lp.x) < 9.5f && lp.z > -6.10f && lp.z < 6.60f;
            bool crossingExit = _playerWasInside && Mathf.Abs(lp.x) < 2.2f && lp.z <= -6.10f && lp.z > -7.80f;

            if (crossingExit && _alarmCooldown <= 0f && PlayerHasUnpaidSupermarketItem())
            {
                _alarmCooldown = 3.0f;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, _playerTf.position, 0.9f);
            }

            _playerWasInside = inside;
        }

        private bool PlayerHasUnpaidSupermarketItem()
        {
            if (_fps == null || _fps.HeldObject == null) return false;
            SupermarketItem heldItem = _fps.HeldObject.GetComponent<SupermarketItem>();
            if (heldItem != null && !heldItem.isPaid) return true;
            SupermarketBasket heldBasket = _fps.HeldObject.GetComponent<SupermarketBasket>();
            if (heldBasket != null && heldBasket.HasUnpaidItems()) return true;
            return false;
        }

        public void ScheduleSlotRestock(int slotIndex, float delaySeconds = 20f)
        {
            if (slotIndex < 0 || slotIndex >= _slots.Count) return;
            ShelfSlotSpec spec = _slots[slotIndex];
            if (spec.pendingRestock) return;
            spec.pendingRestock = true;
            spec.restockTimer = delaySeconds;
            _slots[slotIndex] = spec;
        }

        public string GetActionLabel(WoodCraftPiece heldPiece, string actionTag)
        {
            if (actionTag == "take_basket")
                return "PRENDRE UN PANIER DE COURSES (E)";
            return "INTERAGIR (E)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldPiece, string actionTag)
        {
            if (actionTag == "take_basket" && player != null)
            {
                if (player.HasAnythingInHand) return false;
                SpawnAndGiveBasket(player);
                return true;
            }
            return false;
        }

        private void SpawnAndGiveBasket(FPSInteractionController player)
        {
            GameObject go = new GameObject("Panier_Supermarche_Physique");
            Vector3 spawnPos = basketPileTransform != null
                ? basketPileTransform.position + Vector3.up * 0.95f
                : player.transform.position + player.transform.forward * 0.9f + Vector3.up * 1.1f;
            go.transform.position = spawnPos;

            // Corps visuel panier rouge (GPU instanced material)
            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Cube);
            body.name = "BasketMesh";
            body.transform.SetParent(go.transform, false);
            body.transform.localScale = new Vector3(0.40f, 0.20f, 0.30f);
            Destroy(body.GetComponent<Collider>());
            Renderer r = body.GetComponent<Renderer>();
            if (r != null && _productMaterials != null && _productMaterials.Length > 0)
                r.sharedMaterial = _productMaterials[0];

            // Anse noire
            GameObject handle = GameObject.CreatePrimitive(PrimitiveType.Cube);
            handle.name = "BasketHandle";
            handle.transform.SetParent(go.transform, false);
            handle.transform.localPosition = new Vector3(0f, 0.14f, 0f);
            handle.transform.localScale = new Vector3(0.38f, 0.03f, 0.03f);
            Destroy(handle.GetComponent<Collider>());
            Renderer hr = handle.GetComponent<Renderer>();
            if (hr != null && _productMaterials != null && _productMaterials.Length > 7)
                hr.sharedMaterial = _productMaterials[7];

            BoxCollider col = go.AddComponent<BoxCollider>();
            col.size = new Vector3(0.42f, 0.24f, 0.32f);
            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.mass = 0.8f;

            go.AddComponent<SupermarketBasket>();
            player.PublicGrabRigidbody(rb, null);
        }

        private void CreateSharedInstancedProductMaterials()
        {
            Shader urpLit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Color[] palette =
            {
                new Color(0.84f, 0.16f, 0.14f), // 0: Pomme / Panier rouge
                new Color(0.95f, 0.50f, 0.06f), // 1: Orange / Jus d'orange
                new Color(0.95f, 0.84f, 0.16f), // 2: Banane / Cereales
                new Color(0.78f, 0.54f, 0.24f), // 3: Baguette / Croissant / Biscuits
                new Color(0.18f, 0.44f, 0.82f), // 4: Paquet Pates / Eau
                new Color(0.20f, 0.64f, 0.28f), // 5: Conserve Legumes / Sandwich
                new Color(0.36f, 0.20f, 0.11f), // 6: Cafe / Chocolat
                new Color(0.14f, 0.16f, 0.19f), // 7: Anse / Soda sombre
                new Color(0.94f, 0.96f, 0.98f), // 8: Lait blanc
                new Color(0.82f, 0.12f, 0.24f), // 9: Canette Soda rouge
                new Color(0.48f, 0.78f, 0.96f), // 10: Bouteille Eau bleu clair
                new Color(0.86f, 0.68f, 0.36f), // 11: Biscuits / Pain dore
            };

            _productMaterials = new Material[palette.Length];
            for (int i = 0; i < palette.Length; i++)
            {
                Material m = new Material(urpLit);
                m.name = $"SuperProdInst_{i}";
                m.SetColor("_BaseColor", palette[i]);
                m.SetFloat("_Smoothness", (i == 4 || i == 9 || i == 10) ? 0.75f : 0.35f);
                m.enableInstancing = true;
                _productMaterials[i] = m;
            }
        }

        // Convertit une coordonnee locale Blender (bX, bY, bZ) en coordonnee locale Unity (-bX, bZ, -bY)
        private static Vector3 Bl(float bx, float by, float bz) => new Vector3(-bx, bz, -by);

        private void AddSlot(Vector3 localPos, Vector3 euler, Vector3 scale, PrimitiveType prim,
            string label, SupermarketCategory cat, int price, float energy, float boostSec, int matIdx)
        {
            _slots.Add(new ShelfSlotSpec
            {
                localPos = localPos,
                localEuler = euler,
                scale = scale,
                primitive = prim,
                itemName = label,
                category = cat,
                priceEur = price,
                energy = energy,
                boostSec = boostSec,
                materialIndex = matIdx
            });
        }

        private void PopulateAllFourZones()
        {
            _productsRoot = new GameObject("Supermarche_Produits_Physiques").transform;
            _productsRoot.SetParent(transform, false);
            _slots.Clear();

            const float FZ = 0.12f;

            // =====================================================================
            // ZONE 1 : PRIMEURS (3 etals bois inclines x 3 cagettes) & BOULANGERIE
            // =====================================================================
            (float sx, float sy, string name, int price, float nrj, float boost, int mat, PrimitiveType prim, Vector3 sc)[] stalls =
            {
                (-7.50f, 4.30f, "Pomme Rouge",    2, 18f, 45f, 0, PrimitiveType.Sphere,  new Vector3(0.11f, 0.11f, 0.11f)),
                (-7.50f, 2.20f, "Orange Juteuse", 2, 20f, 50f, 1, PrimitiveType.Sphere,  new Vector3(0.115f, 0.115f, 0.115f)),
                (-7.50f, 0.10f, "Banane Fraiche", 3, 22f, 55f, 2, PrimitiveType.Capsule, new Vector3(0.065f, 0.11f, 0.065f)),
            };
            for (int s = 0; s < stalls.Length; s++)
            {
                var st = stalls[s];
                for (int c = 0; c < 3; c++)
                {
                    float cy = st.sy - 0.50f + c * 0.50f;
                    for (int row = 0; row < 2; row++)
                    {
                        for (int col = 0; col < 2; col++)
                        {
                            float bx = st.sx + (row == 0 ? -0.10f : 0.16f);
                            float by = cy + (col == 0 ? -0.11f : 0.11f);
                            float bz = FZ + 0.99f + (row == 0 ? 0.03f : -0.02f);
                            AddSlot(Bl(bx, by, bz), new Vector3(0f, 0f, 12f), st.sc, st.prim,
                                st.name, SupermarketCategory.Primeurs, st.price, st.nrj, st.boost, st.mat);
                        }
                    }
                }
            }

            // Boulangerie (X=-5.00, Y=3.60, 3 niveaux)
            float[] bakeZs = { 0.94f, 1.38f, 1.82f };
            for (int lv = 0; lv < bakeZs.Length; lv++)
            {
                bool baguette = lv != 2;
                for (int k = 0; k < 5; k++)
                {
                    float by = 2.85f + k * 0.37f;
                    float bz = FZ + bakeZs[lv] + (baguette ? 0.065f : 0.075f);
                    AddSlot(
                        Bl(-4.95f, by, bz),
                        baguette ? new Vector3(0f, 0f, 90f) : new Vector3(0f, 15f, 0f),
                        baguette ? new Vector3(0.08f, 0.24f, 0.08f) : new Vector3(0.14f, 0.08f, 0.10f),
                        baguette ? PrimitiveType.Capsule : PrimitiveType.Sphere,
                        baguette ? "Baguette Tradition" : "Croissant Beurre",
                        SupermarketCategory.Boulangerie,
                        2, baguette ? 25f : 20f, baguette ? 60f : 50f, baguette ? 3 : 11);
                }
            }

            // =====================================================================
            // ZONE 2 : 3 GONDOLES DOUBLE-FACE (4 NIVEAUX x TOUTE LA LONGUEUR 4.6m)
            // =====================================================================
            float[] gondXs = { -2.00f, 1.20f, 4.40f };
            float[] gondLvls = { 0.20f, 0.72f, 1.24f, 1.76f };
            // Rappel Unity : Cylinder/Capsule font 2.0 * scale.y de haut !
            (string lName, int lPr, float lNrj, float lBst, int lMat, Vector3 lSc, PrimitiveType lPrim,
             string rName, int rPr, float rNrj, float rBst, int rMat, Vector3 rSc, PrimitiveType rPrim)[] gondSpecs =
            {
                ("Boite Cereales", 4, 28f, 60f, 2, new Vector3(0.20f, 0.28f, 0.12f), PrimitiveType.Cube,
                 "Paquet Pates",   3, 26f, 55f, 4, new Vector3(0.16f, 0.24f, 0.11f), PrimitiveType.Cube),
                ("Conserve Legumes", 3, 24f, 50f, 5, new Vector3(0.11f, 0.085f, 0.11f), PrimitiveType.Cylinder,
                 "Pot Cafe Arabica", 6, 35f, 90f, 6, new Vector3(0.12f, 0.095f, 0.12f), PrimitiveType.Cylinder),
                ("Tablette Chocolat", 3, 22f, 65f, 6, new Vector3(0.16f, 0.20f, 0.06f), PrimitiveType.Cube,
                 "Paquet Biscuits",   4, 25f, 55f, 11,new Vector3(0.18f, 0.22f, 0.10f), PrimitiveType.Cube),
            };

            for (int g = 0; g < gondXs.Length; g++)
            {
                float gx = gondXs[g];
                var gs = gondSpecs[g];
                float lHalfH = (gs.lPrim == PrimitiveType.Cylinder || gs.lPrim == PrimitiveType.Capsule) ? gs.lSc.y : gs.lSc.y * 0.5f;
                float rHalfH = (gs.rPrim == PrimitiveType.Cylinder || gs.rPrim == PrimitiveType.Capsule) ? gs.rSc.y : gs.rSc.y * 0.5f;
                for (int lv = 0; lv < gondLvls.Length; lv++)
                {
                    float shelfTopZ = FZ + gondLvls[lv] + 0.022f;
                    // 9 produits espaces regulierement sur 4.20m (strict espacement => zero Z-fighting!)
                    for (int k = 0; k < 9; k++)
                    {
                        float by = -2.35f + k * 0.51f;
                        // Face gauche (-X en Blender)
                        AddSlot(
                            Bl(gx - 0.29f, by, shelfTopZ + lHalfH + 0.004f),
                            Vector3.zero, gs.lSc, gs.lPrim,
                            gs.lName, SupermarketCategory.Epicerie, gs.lPr, gs.lNrj, gs.lBst, gs.lMat);
                        // Face droite (+X en Blender)
                        AddSlot(
                            Bl(gx + 0.29f, by, shelfTopZ + rHalfH + 0.004f),
                            Vector3.zero, gs.rSc, gs.rPrim,
                            gs.rName, SupermarketCategory.Epicerie, gs.rPr, gs.rNrj, gs.rBst, gs.rMat);
                    }
                }
            }

            // =====================================================================
            // ZONE 3 : VITRINES REFRIGEREES & BOISSONS (MUR DU FOND Y = -6.10)
            // =====================================================================
            float[] fridgeLvls = { 0.56f, 1.00f, 1.44f, 1.88f };
            (float xStart, float xEnd, string name, int pr, float nrj, float bst, int mat, Vector3 sc, PrimitiveType prim, SupermarketCategory cat)[] fridgeSections =
            {
                (-7.90f, -5.00f, "Bouteille Eau",   2, 20f, 45f, 10, new Vector3(0.085f, 0.125f, 0.085f), PrimitiveType.Cylinder, SupermarketCategory.Boissons),
                (-4.60f, -1.70f, "Jus d'Orange",    4, 28f, 65f,  1, new Vector3(0.11f,  0.24f,  0.11f),  PrimitiveType.Cube,     SupermarketCategory.Boissons),
                (-1.30f,  1.60f, "Canette Soda",    2, 22f, 70f,  9, new Vector3(0.075f, 0.075f, 0.075f), PrimitiveType.Cylinder, SupermarketCategory.Boissons),
                ( 2.00f,  4.90f, "Bouteille Lait",  3, 26f, 60f,  8, new Vector3(0.095f, 0.125f, 0.095f), PrimitiveType.Cylinder, SupermarketCategory.Frais),
                ( 5.30f,  7.90f, "Sandwich Frais",  5, 40f, 90f,  5, new Vector3(0.22f,  0.12f,  0.14f),  PrimitiveType.Cube,     SupermarketCategory.Frais),
            };

            for (int sec = 0; sec < fridgeSections.Length; sec++)
            {
                var fs = fridgeSections[sec];
                float fHalfH = (fs.prim == PrimitiveType.Cylinder || fs.prim == PrimitiveType.Capsule) ? fs.sc.y : fs.sc.y * 0.5f;
                for (int lv = 0; lv < fridgeLvls.Length; lv++)
                {
                    float shelfTopZ = FZ + fridgeLvls[lv] + 0.020f;
                    int count = 6;
                    for (int k = 0; k < count; k++)
                    {
                        float t = count > 1 ? (float)k / (count - 1) : 0.5f;
                        float bx = Mathf.Lerp(fs.xStart, fs.xEnd, t);
                        AddSlot(
                            Bl(bx, -5.96f, shelfTopZ + fHalfH + 0.004f),
                            Vector3.zero, fs.sc, fs.prim,
                            fs.name, fs.cat, fs.pr, fs.nrj, fs.bst, fs.mat);
                    }
                }
            }

            // Instancie tous les produits physiques en rayon
            for (int i = 0; i < _slots.Count; i++)
                SpawnProductForSlot(i);
        }

        private void SpawnProductForSlot(int index)
        {
            if (index < 0 || index >= _slots.Count) return;
            ShelfSlotSpec spec = _slots[index];

            GameObject go = GameObject.CreatePrimitive(spec.primitive);
            go.name = $"Produit_{spec.itemName.Replace(" ", "_")}_{index}";
            go.transform.SetParent(_productsRoot, false);
            go.transform.localPosition = spec.localPos;
            go.transform.localEulerAngles = spec.localEuler;
            go.transform.localScale = spec.scale;

            Renderer r = go.GetComponent<Renderer>();
            if (r != null && _productMaterials != null && spec.materialIndex >= 0 && spec.materialIndex < _productMaterials.Length)
                r.sharedMaterial = _productMaterials[spec.materialIndex];

            // Remplace le collider primitif par un BoxCollider leger (optimal mobile)
            Collider oldCol = go.GetComponent<Collider>();
            if (oldCol != null && !(oldCol is BoxCollider))
            {
                Destroy(oldCol);
                go.AddComponent<BoxCollider>();
            }

            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.mass = 0.35f;
            rb.isKinematic = true;
            rb.useGravity = false;

            SupermarketItem item = go.AddComponent<SupermarketItem>();
            item.ConfigureOnShelf(this, index, spec.itemName, spec.category, spec.priceEur, spec.energy, spec.boostSec);
        }
    }
}

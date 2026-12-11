using System.Collections.Generic;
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
    /// Article physique pris en rayon chez Brico Materiaux (planche, outil, consommable ou bon machine).
    /// Porte l'etat isPaid = false tant qu'il n'a pas ete scanne et regle sur une des 5 caisses automatiques.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class BricoMerchandiseItem : MonoBehaviour
    {
        public static readonly List<BricoMerchandiseItem> ActiveItems = new List<BricoMerchandiseItem>();

        public string productId;
        public string displayName = "Article Brico";
        public int price = 25;
        public BricoProductCategory category = BricoProductCategory.WoodPlank;
        public WoodSpecies woodSpecies = WoodSpecies.Pin;
        public int subIndex;
        public bool isPaid;
        public bool IsInCart { get; set; }

        public Rigidbody Rb { get; private set; }
        public TextMesh StatusBadgeText { get; set; }

        private void Awake()
        {
            Rb = GetComponent<Rigidbody>();
            if (!ActiveItems.Contains(this))
                ActiveItems.Add(this);
        }

        private void OnDestroy()
        {
            ActiveItems.Remove(this);
        }

        public void RefreshBadge()
        {
            if (StatusBadgeText == null) return;
            if (isPaid)
            {
                StatusBadgeText.text = $"{displayName}\n[PAYE]";
                StatusBadgeText.color = new Color(0.15f, 0.72f, 0.28f);
            }
            else
            {
                StatusBadgeText.text = $"{displayName}\n{price} EUR (NON PAYE)";
                StatusBadgeText.color = new Color(0.92f, 0.22f, 0.14f);
            }
        }

        /// <summary>
        /// Valide le paiement de l'article en caisse : passe isPaid = true, debloque outils/machines/materiaux
        /// ou convertit les bois en vraies pieces WoodCraftPiece utilisables dans l'atelier et chargeables dans le Trafic.
        /// </summary>
        public void MarkPaid(BricoStoreManager manager)
        {
            if (isPaid) return;
            isPaid = true;

            CareerProgressionManager career = CareerProgressionManager.Instance;
            switch (category)
            {
                case BricoProductCategory.WoodPlank:
                case BricoProductCategory.WoodBeam:
                case BricoProductCategory.WoodMassif:
                case BricoProductCategory.WoodPanel:
                {
                    WoodCraftPiece wood = GetComponent<WoodCraftPiece>();
                    if (wood != null)
                    {
                        wood.enabled = true;
                        if (wood.Data != null)
                        {
                            wood.Data.species = woodSpecies;
                            wood.Data.ApplySpeciesMaterial();
                        }
                    }
                    break;
                }

                case BricoProductCategory.AdvancedMaterial:
                {
                    if (career != null)
                    {
                        string[] keys = { "plywood", "glass", "fabric", "hinges" };
                        string key = keys[Mathf.Clamp(subIndex, 0, keys.Length - 1)];
                        career.AddAdvancedMaterial(key, 1);
                    }
                    break;
                }

                case BricoProductCategory.ToolPack:
                {
                    // Debloque cet outil physique directement (utilisable sans aucune conversion dans l'atelier!)
                    PowerDrillTool localTool = GetComponent<PowerDrillTool>();
                    if (localTool != null)
                        localTool.isUnlocked = true;

                    if (career != null)
                    {
                        WorkshopToolType toolType = (WorkshopToolType)subIndex;
                        career.UnlockTool(toolType);
                        // Pack finition debloque traceur + colle + serre-joint + pinceau si demande
                        if (toolType == WorkshopToolType.Tracage)
                        {
                            career.UnlockTool(WorkshopToolType.Colle);
                            career.UnlockTool(WorkshopToolType.SerreJoint);
                            career.UnlockTool(WorkshopToolType.Pinceau);
                        }
                    }
                    break;
                }

                case BricoProductCategory.Consumable:
                {
                    if (career != null)
                    {
                        if (subIndex == 0) career.AddAdvancedMaterial("hinges", 2);
                        else if (subIndex == 1) career.UnlockTool(WorkshopToolType.Colle);
                        else if (subIndex == 2) career.UnlockTool(WorkshopToolType.Pinceau);
                    }
                    break;
                }

                case BricoProductCategory.MachineVoucher:
                {
                    if (career != null && subIndex >= 0 && subIndex < CareerProgressionManager.MachineNames.Length)
                        career.UnlockMachine((WorkshopMachineId)subIndex);
                    break;
                }

                case BricoProductCategory.WorkshopStorage:
                {
                    if (career != null)
                        career.RefreshDiegeticDisplays();
                    break;
                }
            }

            RefreshBadge();
            if (manager != null)
                manager.OnItemPaid(this);
        }
    }

    /// <summary>
    /// Presentoir interactif d'un rayon dans Magasin_Brico_Grand (Allees 1 a 4).
    /// Appuyer sur E prend l'article en main (regle 1 objet en main) ou le depose directement dans le Chariot pousse (max 8).
    /// </summary>
    public class BricoShelfDisplay : MonoBehaviour, IWorkshopMachineInteractable
    {
        public BricoStoreManager storeManager;
        public string productId;
        public string displayName;
        public int price = 25;
        public BricoProductCategory category = BricoProductCategory.WoodPlank;
        public WoodSpecies woodSpecies = WoodSpecies.Pin;
        public int subIndex;
        public Material previewMaterial;

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (category == BricoProductCategory.MachineVoucher && career != null
                && career.IsMachineUnlocked((WorkshopMachineId)subIndex))
            {
                return $"{displayName} (DEJA INSTALLEE)";
            }
            if (category == BricoProductCategory.ToolPack && career != null
                && career.IsToolUnlocked((WorkshopToolType)subIndex))
            {
                return $"{displayName} (DEJA POSSEDE)";
            }
            return $"PRENDRE {displayName} ({price} EUR) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null || storeManager == null) return false;

            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (category == BricoProductCategory.MachineVoucher && career != null
                && career.IsMachineUnlocked((WorkshopMachineId)subIndex))
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.5f);
                return true;
            }

            // 1. Si le joueur pousse un chariot avec de la place (< 8 articles), depose directement dans le chariot!
            if (player.PushedCart != null)
            {
                if (player.PushedCart.IsFull)
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.7f);
                    return true;
                }
                BricoMerchandiseItem cartItem = storeManager.SpawnMerchandiseItem(this, player.PushedCart.transform.position + Vector3.up * 0.6f);
                player.PushedCart.AddItem(cartItem);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.65f);
                return true;
            }

            // 2. Sinon regle stricte 1 seul objet en main : si mains pleines, refuser proprement
            if (player.HasAnythingInHand)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.55f);
                return true;
            }

            // 3. Mains libres : faire apparaitre l'article physique (isPaid = false) directement dans la main du joueur
            Vector3 spawnPos = player.transform.position + player.transform.forward * 1.1f + Vector3.up * 1.1f;
            BricoMerchandiseItem item = storeManager.SpawnMerchandiseItem(this, spawnPos);
            player.PublicGrabRigidbody(item.Rb, item.GetComponent<WoodCraftPiece>());
            return true;
        }
    }

    /// <summary>
    /// Chariot de magasin diegetique (Chariot_Magasin) pouvant empiler jusqu'a 8 articles/planches avant passage en caisse.
    /// Touche E pour pousser/deposer un article tenu, touche A pour garer le chariot.
    /// </summary>
    public class BricoShoppingCart : MonoBehaviour, IWorkshopMachineInteractable
    {
        public const int MaxCapacity = 8;
        public readonly List<BricoMerchandiseItem> Items = new List<BricoMerchandiseItem>();

        public bool IsPushedByPlayer => _pusher != null;
        public bool IsFull => Items.Count >= MaxCapacity;
        public TextMesh CartCounterText { get; set; }

        private FPSInteractionController _pusher;
        private Vector3 _floorPos;

        private void Start()
        {
            _floorPos = transform.position;
            RefreshCounter();
        }

        private void LateUpdate()
        {
            if (_pusher == null) return;

            if (!_pusher.GameplayEnabled)
            {
                SetPushed(_pusher, false);
                return;
            }

            // Suivi fluide devant le joueur a 1.55m, maintenu au niveau du sol du magasin / parking
            Vector3 fwd = _pusher.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            fwd.Normalize();

            Vector3 targetPos = _pusher.transform.position + fwd * 1.55f;
            targetPos.y = Mathf.Max(0.12f, _pusher.transform.position.y - 0.88f);
            // Maintien simple sur le sol
            if (Physics.Raycast(targetPos + Vector3.up * 1.2f, Vector3.down, out RaycastHit hit, 2.5f, ~0, QueryTriggerInteraction.Ignore))
                targetPos.y = hit.point.y;
            else
                targetPos.y = _floorPos.y;

            transform.position = Vector3.Lerp(transform.position, targetPos, Time.deltaTime * 11f);
            Quaternion targetRot = Quaternion.LookRotation(fwd, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * 11f);
        }

        public void SetPushed(FPSInteractionController player, bool pushed)
        {
            if (pushed)
            {
                if (player == null) return;
                if (player.HasAnythingInHand && player.PushedCart != this)
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.5f);
                    return;
                }
                _pusher = player;
                player.PushedCart = this;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.6f);
            }
            else
            {
                if (_pusher != null && _pusher.PushedCart == this)
                    _pusher.PushedCart = null;
                _pusher = null;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.45f);
            }
        }

        public bool AddItem(BricoMerchandiseItem item)
        {
            if (item == null || IsFull || Items.Contains(item)) return false;

            Items.Add(item);
            item.IsInCart = true;
            if (item.Rb != null)
            {
                item.Rb.isKinematic = true;
                item.Rb.useGravity = false;
            }
            item.transform.SetParent(transform, false);

            int slot = Items.Count - 1;
            int col = slot % 2;
            int row = (slot / 2) % 2;
            int layer = slot / 4;
            item.transform.localPosition = new Vector3((col == 0 ? -0.18f : 0.18f), 0.36f + layer * 0.20f, (row == 0 ? -0.26f : 0.26f));
            item.transform.localRotation = Quaternion.identity;

            RefreshCounter();
            return true;
        }

        public bool HasUnpaidItems()
        {
            CleanupDestroyed();
            for (int i = 0; i < Items.Count; i++)
            {
                if (!Items[i].isPaid) return true;
            }
            return false;
        }

        public List<BricoMerchandiseItem> GetUnpaidItems()
        {
            CleanupDestroyed();
            List<BricoMerchandiseItem> list = new List<BricoMerchandiseItem>();
            for (int i = 0; i < Items.Count; i++)
            {
                if (!Items[i].isPaid) list.Add(Items[i]);
            }
            return list;
        }

        public BricoMerchandiseItem PopLastItem()
        {
            CleanupDestroyed();
            if (Items.Count == 0) return null;
            int last = Items.Count - 1;
            BricoMerchandiseItem item = Items[last];
            Items.RemoveAt(last);
            item.IsInCart = false;
            item.transform.SetParent(null, true);
            if (item.Rb != null)
            {
                item.Rb.isKinematic = false;
                item.Rb.useGravity = true;
            }
            RefreshCounter();
            return item;
        }

        public void RefreshCounter()
        {
            CleanupDestroyed();
            if (CartCounterText == null) return;
            int unpaid = 0;
            for (int i = 0; i < Items.Count; i++)
                if (!Items[i].isPaid) unpaid++;

            CartCounterText.text = $"CHARIOT {Items.Count}/{MaxCapacity}\n" + (unpaid > 0 ? $"{unpaid} A PAYER" : (Items.Count > 0 ? "TOUT PAYE" : "LIBRE [E]"));
        }

        private void CleanupDestroyed()
        {
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                if (Items[i] == null) Items.RemoveAt(i);
            }
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (IsPushedByPlayer)
                return "GARER CHARIOT [A / E]";

            FPSInteractionController player = Object.FindAnyObjectByType<FPSInteractionController>();
            if (player != null && player.HeldRigidbody != null)
            {
                BricoMerchandiseItem heldMerch = player.HeldRigidbody.GetComponent<BricoMerchandiseItem>();
                if (heldMerch != null)
                    return IsFull ? "CHARIOT PLEIN (8/8)" : $"POSER DANS CHARIOT ({Items.Count}/{MaxCapacity}) [E]";
            }

            return Items.Count > 0
                ? $"POUSSER CHARIOT ({Items.Count}/{MaxCapacity}) [E]"
                : "POUSSER CHARIOT MAGASIN [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null) return false;

            if (IsPushedByPlayer)
            {
                SetPushed(player, false);
                return true;
            }

            // Si le joueur tient un article Brico en main, on l'empile proprement dans le chariot!
            if (player.HeldRigidbody != null)
            {
                BricoMerchandiseItem heldMerch = player.HeldRigidbody.GetComponent<BricoMerchandiseItem>();
                if (heldMerch != null)
                {
                    if (IsFull)
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.65f);
                        return true;
                    }
                    player.ReleaseHeldObject();
                    AddItem(heldMerch);
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.65f);
                    return true;
                }
            }

            // Sinon on prend les commandes du chariot
            SetPushed(player, true);
            return true;
        }
    }

    /// <summary>
    /// Portes coulissantes automatiques du grand magasin Brico (entree toujours libre, sortie verrouillee si alarme antivol).
    /// </summary>
    public class BricoAutomaticDoor : MonoBehaviour
    {
        public Transform leftLeaf;
        public Transform rightLeaf;
        public bool isExitDoor;
        public AntiTheftGate linkedAntiTheftGate;
        public float triggerRadius = 3.6f;
        public float slideOffsetX = 1.48f;
        public float slideSpeed = 5.5f;

        private Vector3 _leftClosed;
        private Vector3 _rightClosed;
        private FPSInteractionController _player;
        private float _openAmount;

        private void Start()
        {
            if (leftLeaf != null) _leftClosed = leftLeaf.localPosition;
            if (rightLeaf != null) _rightClosed = rightLeaf.localPosition;
            _player = Object.FindAnyObjectByType<FPSInteractionController>();
        }

        private void Update()
        {
            if (_player == null)
                _player = Object.FindAnyObjectByType<FPSInteractionController>();

            bool locked = isExitDoor && linkedAntiTheftGate != null && linkedAntiTheftGate.IsAlarmLocked;
            bool shouldOpen = false;
            if (!locked && _player != null)
            {
                float dist = Vector3.Distance(_player.transform.position, transform.position);
                shouldOpen = dist <= triggerRadius;
            }

            float target = shouldOpen ? 1f : 0f;
            _openAmount = Mathf.MoveTowards(_openAmount, target, Time.deltaTime * (locked ? slideSpeed * 2.0f : slideSpeed));

            if (leftLeaf != null)
                leftLeaf.localPosition = _leftClosed + new Vector3(-slideOffsetX * _openAmount, 0f, 0f);
            if (rightLeaf != null)
                rightLeaf.localPosition = _rightClosed + new Vector3(slideOffsetX * _openAmount, 0f, 0f);
        }
    }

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
                    break;
                }
                default:
                    // Outils, consommables, bon de commande grosse machine ou rangement mural -> caisse/bon physique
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
                WoodCraftPiece wc = go.GetComponent<WoodCraftPiece>();
                if (wc != null && wc.Data != null)
                {
                    wc.Data.species = shelf.woodSpecies;
                    wc.Data.ApplySpeciesMaterial();
                }
            }

            BricoMerchandiseItem merch = go.AddComponent<BricoMerchandiseItem>();
            merch.productId = shelf.productId;
            merch.displayName = shelf.displayName;
            merch.price = shelf.price;
            merch.category = shelf.category;
            merch.woodSpecies = shelf.woodSpecies;
            merch.subIndex = shelf.subIndex;
            merch.isPaid = false;

            // Etiquette 3D discrete sur l'article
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

using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Magasin de meubles du joueur attenant a l'atelier (Boutique_Joueur_Attenante) :
    /// - Gere les 6 podiums d'exposition (ShopPodiumSlot) et la caisse physique.
    /// - Fait entrer periodiquement des clients PNJ ultra-legers (low-poly, GPU-instanced)
    ///   qui examinent les meubles exposes, valident le prix et achetent a la caisse.
    /// </summary>
    public class PlayerFurnitureShop : MonoBehaviour
    {
        [Header("Podiums & Caisse physique")]
        public List<ShopPodiumSlot> podiums = new List<ShopPodiumSlot>();
        public Transform entrancePoint;
        public Transform cashRegisterPoint;
        public TextMesh registerStatusText;

        [Header("Parametres Clients PNJ (leger mobile iPhone 16e)")]
        [SerializeField] private float customerVisitInterval = 14f;
        [SerializeField] private float customerMoveSpeed = 1.85f;
        [SerializeField] private float inspectDuration = 2.8f;

        public int ShopSalesCount { get; private set; }
        public int ShopTotalRevenue { get; private set; }

        private enum NpcState { Idle, WalkingToPodium, Inspecting, WalkingToRegister, Leaving }
        private NpcState _npcState = NpcState.Idle;
        private GameObject _activeNpc;
        private ShopPodiumSlot _targetPodium;
        private float _spawnTimer = 5f;
        private float _inspectTimer;

        private void Start()
        {
            RefreshRegisterDisplay();
        }

        private void Update()
        {
            if (_npcState == NpcState.Idle)
            {
                _spawnTimer -= Time.deltaTime;
                if (_spawnTimer <= 0f)
                {
                    _spawnTimer = customerVisitInterval;
                    TrySpawnCustomerForDisplayedFurniture();
                }
                return;
            }

            if (_activeNpc == null)
            {
                _npcState = NpcState.Idle;
                return;
            }

            switch (_npcState)
            {
                case NpcState.WalkingToPodium:
                    if (_targetPodium == null || !_targetPodium.HasFurniture)
                    {
                        _npcState = NpcState.Leaving;
                        break;
                    }
                    Vector3 inspectPos = _targetPodium.transform.position - _targetPodium.transform.forward * 0.95f;
                    inspectPos.y = transform.position.y;
                    if (MoveNpcTowards(inspectPos))
                    {
                        _inspectTimer = inspectDuration;
                        _npcState = NpcState.Inspecting;
                    }
                    break;

                case NpcState.Inspecting:
                    _inspectTimer -= Time.deltaTime;
                    if (_inspectTimer <= 0f)
                    {
                        // Le client achete si le prix demande reste raisonnable (<= 140% du prix conseille)
                        if (_targetPodium != null && _targetPodium.HasFurniture
                            && _targetPodium.AskingPrice <= Mathf.RoundToInt(_targetPodium.RecommendedPrice * 1.40f))
                        {
                            _npcState = NpcState.WalkingToRegister;
                        }
                        else
                        {
                            _npcState = NpcState.Leaving;
                        }
                    }
                    break;

                case NpcState.WalkingToRegister:
                    Vector3 regPos = cashRegisterPoint != null ? cashRegisterPoint.position : transform.position;
                    regPos.y = transform.position.y;
                    if (MoveNpcTowards(regPos))
                    {
                        ExecuteCustomerPurchase(_targetPodium);
                        _npcState = NpcState.Leaving;
                    }
                    break;

                case NpcState.Leaving:
                    Vector3 exitPos = entrancePoint != null ? entrancePoint.position : transform.position + Vector3.back * 4f;
                    exitPos.y = transform.position.y;
                    if (MoveNpcTowards(exitPos))
                    {
                        Destroy(_activeNpc);
                        _activeNpc = null;
                        _targetPodium = null;
                        _npcState = NpcState.Idle;
                    }
                    break;
            }
        }

        public bool TrySpawnCustomerForDisplayedFurniture()
        {
            if (_npcState != NpcState.Idle) return false;

            ShopPodiumSlot chosen = null;
            for (int i = 0; i < podiums.Count; i++)
            {
                if (podiums[i] != null && podiums[i].HasFurniture)
                {
                    chosen = podiums[i];
                    break;
                }
            }
            if (chosen == null) return false;

            _targetPodium = chosen;
            Vector3 spawnPos = entrancePoint != null ? entrancePoint.position : transform.position + Vector3.back * 4f;
            _activeNpc = CreateLightweightNpc(spawnPos);
            _npcState = NpcState.WalkingToPodium;
            return true;
        }

        public int ExecuteCustomerPurchase(ShopPodiumSlot slot)
        {
            if (slot == null || !slot.HasFurniture) return 0;
            int price = slot.CompleteSaleAndClear();
            if (price <= 0) return 0;

            ShopSalesCount++;
            ShopTotalRevenue += price;
            CareerProgressionManager.Instance?.AddCash(price, countAsFurnitureSale: true);
            RefreshRegisterDisplay();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip,
                cashRegisterPoint != null ? cashRegisterPoint.position : transform.position, 0.9f);
            return price;
        }

        private bool MoveNpcTowards(Vector3 target)
        {
            Vector3 pos = _activeNpc.transform.position;
            Vector3 to = target - pos;
            to.y = 0f;
            float dist = to.magnitude;
            if (dist < 0.25f) return true;

            Vector3 dir = to / dist;
            _activeNpc.transform.position = pos + dir * (customerMoveSpeed * Time.deltaTime);
            _activeNpc.transform.rotation = Quaternion.Slerp(
                _activeNpc.transform.rotation,
                Quaternion.LookRotation(dir, Vector3.up),
                Time.deltaTime * 8f);
            return false;
        }

        private void RefreshRegisterDisplay()
        {
            if (registerStatusText != null)
            {
                registerStatusText.text = $"BOUTIQUE ATELIER\nVENTES : {ShopSalesCount}\nRECETTE : {ShopTotalRevenue} EUR";
            }
        }

        /// <summary>
        /// Cree un client PNJ low-poly ultra-leger (~48 triangles, GPU Instancing actif, zero Animator lourd).
        /// </summary>
        private static GameObject CreateLightweightNpc(Vector3 pos)
        {
            GameObject root = new GameObject("Client_PNJ_Boutique");
            root.transform.position = pos;

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Color shirtColor = new Color(Random.Range(0.20f, 0.78f), Random.Range(0.25f, 0.70f), Random.Range(0.30f, 0.80f));

            Material bodyMat = new Material(lit) { enableInstancing = true };
            bodyMat.SetColor("_BaseColor", shirtColor);
            Material headMat = new Material(lit) { enableInstancing = true };
            headMat.SetColor("_BaseColor", new Color(0.90f, 0.75f, 0.62f));
            Material legsMat = new Material(lit) { enableInstancing = true };
            legsMat.SetColor("_BaseColor", new Color(0.18f, 0.22f, 0.30f));

            CreateNpcPart(root.transform, "Legs", PrimitiveType.Cube, new Vector3(0f, 0.42f, 0f), new Vector3(0.34f, 0.84f, 0.22f), legsMat);
            CreateNpcPart(root.transform, "Torso", PrimitiveType.Cube, new Vector3(0f, 1.12f, 0f), new Vector3(0.42f, 0.58f, 0.24f), bodyMat);
            CreateNpcPart(root.transform, "Head", PrimitiveType.Cube, new Vector3(0f, 1.56f, 0f), new Vector3(0.26f, 0.26f, 0.26f), headMat);

            return root;
        }

        private static void CreateNpcPart(Transform parent, string name, PrimitiveType type, Vector3 lp, Vector3 ls, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(type);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            go.transform.localPosition = lp;
            go.transform.localScale = ls;
            go.GetComponent<Renderer>().sharedMaterial = mat;
        }
    }
}

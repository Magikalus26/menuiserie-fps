using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Controleur 100 % diegetique de la Boutique d'Artisan Menuisier (Boutique_Joueur_Complet) :
    /// - 6 Podiums d'exposition (Podium_Vente_1..6) avec depot/reprise propre des meubles finis (E).
    /// - 6 Etiquettes de prix physiques inclinees (Podium_Etiquette_1..6) reglables (Conseille, +10%, +20%, +30%, -10%).
    /// - Petit OS tactile sur Boutique_Caisse_Ecran (OUVERTE/FERMEE, historique ventes, CA du jour, encaissement).
    /// - Tiroir-caisse physique coulissant (Boutique_Tiroir_Caisse) pour recuperer les recettes en especes (E).
    /// - Clients PNJ legers GPU-instanced qui visitent la boutique, admirent les meubles et achetent selon la marge.
    /// Optimisation iPhone 16e : UI rafraichies UNIQUEMENT sur changement d'etat + culling distance 11 m.
    /// </summary>
    public class PlayerShopController : MonoBehaviour
    {
        public static PlayerShopController Instance { get; private set; }

        [Header("References 3D des 6 Podiums & Comptoir-Caisse")]
        public Transform[] podiumTransforms = new Transform[6];
        public Transform[] priceTagQuads = new Transform[6];
        public Transform registerScreenQuad;
        public Transform cashDrawerTransform;
        public Transform counterBellTransform;
        public Transform entrancePoint;
        public Transform registerNpcPoint;

        [Header("Parametres Clients PNJ (leger iPhone 16e)")]
        public float baseVisitInterval = 13f;
        public float npcMoveSpeed = 1.9f;
        public float activeUiDistance = 11.5f;

        // Etat public inspectable
        public bool IsShopOpen { get; private set; } = true;
        public int TodaySalesCount { get; private set; }
        public int TodayRevenueEur { get; private set; }
        public int PendingDrawerCash { get; private set; }
        public bool IsDrawerOpen { get; private set; }
        public readonly List<string> SalesHistory = new List<string>();

        private static readonly float[] PriceMultipliers = { 1.00f, 1.10f, 1.20f, 1.30f, 0.90f };
        private static readonly string[] PriceTierLabels = { "CONSEILLE", "+10% MARGE", "+20% MARGE", "+30% MAX", "-10% PROMO" };

        private class PodiumData
        {
            public int Index;
            public Transform PodiumT;
            public Transform TagQuad;
            public FinishedFurniture Furniture;
            public int TierIndex; // index dans PriceMultipliers
            public GameObject TagCanvasRoot;
            public Text TagTitle;
            public Text TagPrice;
            public Text TagSub;
            public Image TagAccentBar;

            public bool HasFurniture => Furniture != null;
            public int RecommendedPrice => Furniture != null ? Mathf.Max(25, Furniture.saleValue) : 0;
            public int AskingPrice => HasFurniture ? Mathf.RoundToInt(RecommendedPrice * PriceMultipliers[TierIndex]) : 0;
        }

        private readonly PodiumData[] _podiums = new PodiumData[6];

        // UI Ecran Caisse
        private struct RegBtn
        {
            public RectTransform Rect;
            public string Label;
            public Action OnClick;
        }
        private GameObject _regCanvasRoot;
        private readonly List<RegBtn> _regButtons = new List<RegBtn>();
        private Image _regOpenBtnImg;
        private Text _regOpenBtnText;
        private Text _regMetricsText;
        private Text _regHistoryText;
        private Text _regDrawerBtnText;
        private Text _regFooterText;
        private string _regFeedback = "Boutique ouverte — Exposez vos meubles sur les 6 podiums !";

        // Animations physiques tiroir-caisse & sonnette
        private Vector3 _drawerClosedLocalPos;
        private Vector3 _bellRestLocalPos;
        private float _bellPressTimer;

        // Machine a etats client PNJ leger
        private enum NpcState { Idle, WalkingToPodium, Inspecting, WalkingToRegister, Leaving }
        private NpcState _npcState = NpcState.Idle;
        private GameObject _activeNpc;
        private PodiumData _targetPodium;
        private float _visitTimer = 6f;
        private float _inspectTimer;

        // Audio procedural leger
        private static AudioClip _chaChingClip;
        private static AudioClip _bellDingClip;
        private static AudioClip _drawerSlideClip;

        private Font _font;

        private void Awake()
        {
            Instance = this;
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            EnsureAudioClips();
            AutoBindTransforms();

            if (cashDrawerTransform != null) _drawerClosedLocalPos = cashDrawerTransform.localPosition;
            if (counterBellTransform != null) _bellRestLocalPos = counterBellTransform.localPosition;

            for (int i = 0; i < 6; i++)
            {
                _podiums[i] = new PodiumData
                {
                    Index = i + 1,
                    PodiumT = podiumTransforms[i],
                    TagQuad = priceTagQuads[i],
                    TierIndex = 0
                };
                BuildPriceTagUI(_podiums[i]);
            }
            BuildRegisterUI();
        }

        private void Start()
        {
            for (int i = 0; i < 6; i++) RefreshPriceTagUI(_podiums[i]);
            RefreshRegisterUI();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void AutoBindTransforms()
        {
            for (int i = 0; i < 6; i++)
            {
                if (podiumTransforms[i] == null) podiumTransforms[i] = FindDeep(transform, $"Podium_Vente_{i + 1}");
                if (priceTagQuads[i] == null) priceTagQuads[i] = FindDeep(transform, $"Podium_Etiquette_{i + 1}");
            }
            if (registerScreenQuad == null) registerScreenQuad = FindDeep(transform, "Boutique_Caisse_Ecran");
            if (cashDrawerTransform == null) cashDrawerTransform = FindDeep(transform, "Boutique_Tiroir_Caisse");
            if (counterBellTransform == null) counterBellTransform = FindDeep(transform, "Boutique_Sonnette");
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            // 1. Animation fluide tiroir-caisse (+0.26m vers l'avant -Z local Unity) & sonnette
            if (cashDrawerTransform != null)
            {
                Vector3 target = _drawerClosedLocalPos + (IsDrawerOpen ? new Vector3(0f, 0f, -0.26f) : Vector3.zero);
                if ((cashDrawerTransform.localPosition - target).sqrMagnitude > 0.000001f)
                    cashDrawerTransform.localPosition = Vector3.Lerp(cashDrawerTransform.localPosition, target, dt * 9f);
            }
            if (counterBellTransform != null)
            {
                if (_bellPressTimer > 0f) _bellPressTimer -= dt;
                Vector3 target = _bellRestLocalPos + (_bellPressTimer > 0f ? new Vector3(0f, -0.012f, 0f) : Vector3.zero);
                if ((counterBellTransform.localPosition - target).sqrMagnitude > 0.000001f)
                    counterBellTransform.localPosition = Vector3.Lerp(counterBellTransform.localPosition, target, dt * 18f);
            }

            // 2. Culling distance des 7 Canvas (6 etiquettes + 1 caisse) pour 60 FPS iPhone 16e
            //    (AUCUN rafraichissement texte dans Update — 100 % sur changement d'etat!)
            Camera cam = Camera.main;
            if (cam != null)
            {
                bool showUi = (cam.transform.position - transform.position).sqrMagnitude <= activeUiDistance * activeUiDistance;
                if (_regCanvasRoot != null && _regCanvasRoot.activeSelf != showUi)
                    _regCanvasRoot.SetActive(showUi);
                for (int i = 0; i < 6; i++)
                {
                    if (_podiums[i].TagCanvasRoot != null && _podiums[i].TagCanvasRoot.activeSelf != showUi)
                        _podiums[i].TagCanvasRoot.SetActive(showUi);
                }
            }

            // 3. Cycle léger des clients PNJ
            UpdateNpcCustomer(dt);
        }

        // =====================================================================
        // INTERACTIONS DIEGETIQUES (PODIUMS, ETIQUETTES, CAISSE, TIROIR, SONNETTE)
        // =====================================================================

        public string GetPartHoverLabel(BoutiquePartKind kind, int podiumIdx, FPSInteractionController fps, bool hasHit, Vector3 hitPt)
        {
            switch (kind)
            {
                case BoutiquePartKind.Podium:
                {
                    PodiumData pd = GetPodium(podiumIdx);
                    if (pd == null) return "PODIUM";
                    if (!pd.HasFurniture)
                    {
                        FinishedFurniture held = GetHeldFurniture(fps);
                        if (held != null) return $"EXPOSER {held.furnitureName.ToUpperInvariant()} SUR PODIUM {podiumIdx} [E]";
                        return $"PODIUM {podiumIdx} (VIDE — APPORTEZ UN MEUBLE)";
                    }
                    return $"REPRENDRE {pd.Furniture.furnitureName.ToUpperInvariant()} ({pd.AskingPrice} EUR) [E]";
                }

                case BoutiquePartKind.PriceTag:
                {
                    PodiumData pd = GetPodium(podiumIdx);
                    if (pd == null || !pd.HasFurniture) return $"ETIQUETTE PODIUM {podiumIdx} (VIDE)";
                    return $"MODIFIER PRIX : {pd.AskingPrice} EUR ({PriceTierLabels[pd.TierIndex]}) [E]";
                }

                case BoutiquePartKind.RegisterScreen:
                    if (hasHit && TryFindRegBtn(hitPt, out RegBtn b))
                        return $"CAISSE : {b.Label} [E]";
                    return IsShopOpen ? "CAISSE BOUTIQUE (OUVERTE) [E]" : "CAISSE BOUTIQUE (FERMEE) [E]";

                case BoutiquePartKind.CashDrawer:
                    if (PendingDrawerCash > 0)
                        return $"ENCAISSER LA RECETTE ({PendingDrawerCash} EUR) [E]";
                    return IsDrawerOpen ? "FERMER TIROIR-CAISSE [E]" : "OUVRIR TIROIR-CAISSE (0 EUR) [E]";

                case BoutiquePartKind.CounterBell:
                    return "SONNER LA CLOCHETTE BOUTIQUE [E]";
            }
            return "BOUTIQUE ARTISAN";
        }

        public bool HandlePartInteract(BoutiquePartKind kind, int podiumIdx, FPSInteractionController player, bool hasHit, Vector3 hitPt)
        {
            switch (kind)
            {
                case BoutiquePartKind.Podium:
                    return InteractWithPodium(podiumIdx, player);

                case BoutiquePartKind.PriceTag:
                    return CyclePodiumPrice(podiumIdx);

                case BoutiquePartKind.RegisterScreen:
                    if (hasHit && TryClickRegBtn(hitPt)) return true;
                    ToggleShopOpen();
                    return true;

                case BoutiquePartKind.CashDrawer:
                    InteractWithCashDrawer();
                    return true;

                case BoutiquePartKind.CounterBell:
                    RingCounterBell();
                    return true;
            }
            return false;
        }

        private bool InteractWithPodium(int podiumIdx, FPSInteractionController player)
        {
            PodiumData pd = GetPodium(podiumIdx);
            if (pd == null) return false;

            if (!pd.HasFurniture)
            {
                FinishedFurniture held = GetHeldFurniture(player);
                if (held == null || held.isDelivered) return false;
                PlaceFurnitureOnPodium(podiumIdx, held, player);
                return true;
            }
            else if (player != null && !player.HasAnythingInHand)
            {
                // Permet au joueur de reprendre son meuble expose en main avec E
                FinishedFurniture f = pd.Furniture;
                pd.Furniture = null;
                pd.TierIndex = 0;
                Rigidbody rb = f.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.isKinematic = false;
                    player.PublicGrabRigidbody(rb, null);
                }
                RefreshPriceTagUI(pd);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, pd.PodiumT.position, 0.7f);
                return true;
            }
            return false;
        }

        public bool PlaceFurnitureOnPodium(int podiumIdx, FinishedFurniture furniture, FPSInteractionController player = null)
        {
            PodiumData pd = GetPodium(podiumIdx);
            if (pd == null || pd.HasFurniture || furniture == null) return false;

            player?.ReleaseIfHolding(furniture.gameObject);
            pd.Furniture = furniture;
            pd.TierIndex = 0;

            Rigidbody rb = furniture.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            // Place proprement le meuble centre au sommet du podium (hauteur podium = 0.36m au-dessus de son origine!)
            Vector3 topPos = pd.PodiumT != null ? pd.PodiumT.position + Vector3.up * 0.36f : transform.position + Vector3.up * 0.48f;
            furniture.transform.SetPositionAndRotation(topPos, transform.rotation);

            RefreshPriceTagUI(pd);
            _regFeedback = $"{furniture.furnitureName} expose sur Podium {podiumIdx} ({pd.AskingPrice} EUR) !";
            RefreshRegisterUI();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, topPos, 0.8f);
            return true;
        }

        public bool CyclePodiumPrice(int podiumIdx)
        {
            PodiumData pd = GetPodium(podiumIdx);
            if (pd == null || !pd.HasFurniture) return false;
            pd.TierIndex = (pd.TierIndex + 1) % PriceMultipliers.Length;
            RefreshPriceTagUI(pd);
            _regFeedback = $"Podium {podiumIdx} : {pd.AskingPrice} EUR ({PriceTierLabels[pd.TierIndex]})";
            RefreshRegisterUI();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                pd.TagQuad != null ? pd.TagQuad.position : transform.position, 0.7f);
            return true;
        }

        public int GetPodiumAskingPrice(int podiumIdx)
        {
            PodiumData pd = GetPodium(podiumIdx);
            return pd != null ? pd.AskingPrice : 0;
        }

        public void ToggleShopOpen()
        {
            IsShopOpen = !IsShopOpen;
            _regFeedback = IsShopOpen
                ? "BOUTIQUE OUVERTE — Les clients du village arrivent !"
                : "BOUTIQUE FERMEE — Aucun nouveau client";
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                registerScreenQuad != null ? registerScreenQuad.position : transform.position, 0.8f);
            RefreshRegisterUI();
        }

        public int InteractWithCashDrawer()
        {
            Vector3 pos = cashDrawerTransform != null ? cashDrawerTransform.position : transform.position;
            if (PendingDrawerCash > 0)
            {
                int collected = PendingDrawerCash;
                PendingDrawerCash = 0;
                IsDrawerOpen = true;
                CareerProgressionManager.Instance?.AddCash(collected, countAsFurnitureSale: false);
                SaveGameManager.Instance?.SaveGame();
                _regFeedback = $"ENCAISSE : +{collected} EUR recuperes dans le tiroir-caisse !";
                PlaySound(_chaChingClip, pos, 0.95f);
                RefreshRegisterUI();
                return collected;
            }
            IsDrawerOpen = !IsDrawerOpen;
            _regFeedback = IsDrawerOpen ? "Tiroir-caisse ouvert (vide)" : "Tiroir-caisse ferme";
            PlaySound(_drawerSlideClip, pos, 0.75f);
            RefreshRegisterUI();
            return 0;
        }

        public void RingCounterBell()
        {
            _bellPressTimer = 0.22f;
            PlaySound(_bellDingClip, counterBellTransform != null ? counterBellTransform.position : transform.position, 0.9f);
            if (IsShopOpen && _npcState == NpcState.Idle)
                _visitTimer = Mathf.Min(_visitTimer, 1.0f);
            _regFeedback = "Ding ! Appel client actif.";
            RefreshRegisterUI();
        }

        public int CompleteNpcPurchase(int podiumIdx)
        {
            PodiumData pd = GetPodium(podiumIdx);
            if (pd == null || !pd.HasFurniture) return 0;

            int soldPrice = pd.AskingPrice;
            string fname = pd.Furniture.furnitureName;
            pd.Furniture.isDelivered = true;
            Destroy(pd.Furniture.gameObject);
            pd.Furniture = null;
            pd.TierIndex = 0;

            TodaySalesCount++;
            TodayRevenueEur += soldPrice;
            PendingDrawerCash += soldPrice;
            QuestProgressTracker.Instance?.NotifyBoutiqueSaleCompleted();
            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.totalFurnitureSold++;

            SalesHistory.Insert(0, $"P{podiumIdx} | {fname} : +{soldPrice} EUR");
            if (SalesHistory.Count > 6) SalesHistory.RemoveAt(SalesHistory.Count - 1);

            _regFeedback = $"VENDU ! {fname} (+{soldPrice} EUR) — Ouvrez le tiroir-caisse [E] !";
            RefreshPriceTagUI(pd);
            RefreshRegisterUI();
            PlaySound(_chaChingClip, registerScreenQuad != null ? registerScreenQuad.position : transform.position, 0.9f);
            return soldPrice;
        }

        public bool DebugClickRegisterButton(string btnName)
        {
            for (int i = 0; i < _regButtons.Count; i++)
            {
                if (_regButtons[i].Rect != null && _regButtons[i].Rect.name == btnName)
                {
                    _regButtons[i].OnClick?.Invoke();
                    return true;
                }
            }
            return false;
        }

        // =====================================================================
        // CLIENTS PNJ LEGERS (GPU INSTANCED)
        // =====================================================================

        private void UpdateNpcCustomer(float dt)
        {
            if (_npcState == NpcState.Idle)
            {
                if (!IsShopOpen) return;
                _visitTimer -= dt;
                if (_visitTimer <= 0f)
                {
                    _visitTimer = baseVisitInterval;
                    TrySpawnCustomer();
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
                    Vector3 spot = _targetPodium.PodiumT.position - transform.forward * 1.10f;
                    spot.y = transform.position.y + 0.12f;
                    if (MoveNpc(spot, dt))
                    {
                        // Plus la marge est elevee, plus le client hesite longtemps avant d'acheter !
                        float mult = PriceMultipliers[_targetPodium.TierIndex];
                        _inspectTimer = 2.0f + Mathf.Max(0f, mult - 0.9f) * 6.5f;
                        _npcState = NpcState.Inspecting;
                    }
                    break;

                case NpcState.Inspecting:
                    _inspectTimer -= dt;
                    if (_inspectTimer <= 0f)
                    {
                        if (_targetPodium != null && _targetPodium.HasFurniture)
                            _npcState = NpcState.WalkingToRegister;
                        else
                            _npcState = NpcState.Leaving;
                    }
                    break;

                case NpcState.WalkingToRegister:
                    Vector3 regPos = registerNpcPoint != null ? registerNpcPoint.position : transform.position + new Vector3(2.8f, 0.12f, 1.2f);
                    if (MoveNpc(regPos, dt))
                    {
                        if (_targetPodium != null && _targetPodium.HasFurniture)
                            CompleteNpcPurchase(_targetPodium.Index);
                        _npcState = NpcState.Leaving;
                    }
                    break;

                case NpcState.Leaving:
                    Vector3 exitPos = entrancePoint != null ? entrancePoint.position : transform.position - transform.forward * 4.8f;
                    if (MoveNpc(exitPos, dt))
                    {
                        Destroy(_activeNpc);
                        _activeNpc = null;
                        _targetPodium = null;
                        _npcState = NpcState.Idle;
                    }
                    break;
            }
        }

        public bool TrySpawnCustomer()
        {
            if (!IsShopOpen || _npcState != NpcState.Idle) return false;
            PodiumData best = null;
            for (int i = 0; i < 6; i++)
            {
                if (_podiums[i].HasFurniture)
                {
                    if (best == null || PriceMultipliers[_podiums[i].TierIndex] < PriceMultipliers[best.TierIndex])
                        best = _podiums[i];
                }
            }
            if (best == null) return false;

            _targetPodium = best;
            Vector3 spawnPos = entrancePoint != null ? entrancePoint.position : transform.position - transform.forward * 4.8f;
            _activeNpc = CreateLightNpc(spawnPos);
            _npcState = NpcState.WalkingToPodium;
            return true;
        }

        private bool MoveNpc(Vector3 target, float dt)
        {
            Vector3 pos = _activeNpc.transform.position;
            Vector3 diff = target - pos;
            diff.y = 0f;
            float dist = diff.magnitude;
            if (dist < 0.18f) return true;
            Vector3 dir = diff / dist;
            _activeNpc.transform.position = pos + dir * Mathf.Min(dist, npcMoveSpeed * dt);
            _activeNpc.transform.rotation = Quaternion.Slerp(_activeNpc.transform.rotation, Quaternion.LookRotation(dir, Vector3.up), dt * 7f);
            return false;
        }

        private GameObject CreateLightNpc(Vector3 pos)
        {
            GameObject npc = new GameObject("Client_Boutique_PNJ");
            npc.transform.position = pos;
            Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");

            GameObject body = GameObject.CreatePrimitive(PrimitiveType.Capsule);
            Destroy(body.GetComponent<Collider>());
            body.transform.SetParent(npc.transform, false);
            body.transform.localPosition = new Vector3(0f, 0.90f, 0f);
            body.transform.localScale = new Vector3(0.46f, 0.65f, 0.36f);
            Material bm = new Material(sh) { enableInstancing = true };
            Color coat = new Color(0.18f, 0.38f, 0.56f);
            bm.color = coat; if (bm.HasProperty("_BaseColor")) bm.SetColor("_BaseColor", coat);
            body.GetComponent<Renderer>().sharedMaterial = bm;

            GameObject head = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            Destroy(head.GetComponent<Collider>());
            head.transform.SetParent(npc.transform, false);
            head.transform.localPosition = new Vector3(0f, 1.56f, 0f);
            head.transform.localScale = Vector3.one * 0.34f;
            Material hm = new Material(sh) { enableInstancing = true };
            Color skin = new Color(0.92f, 0.78f, 0.66f);
            hm.color = skin; if (hm.HasProperty("_BaseColor")) hm.SetColor("_BaseColor", skin);
            head.GetComponent<Renderer>().sharedMaterial = hm;
            return npc;
        }

        // =====================================================================
        // CONSTRUCTION DES 7 WORLD SPACE CANVAS (6 ETIQUETTES + 1 ECRAN CAISSE)
        // ZERO sharedMesh.vertices / normals -> 100 % isReadable=false SAFE !
        // =====================================================================

        private void BuildPriceTagUI(PodiumData pd)
        {
            if (pd.TagQuad == null) return;
            MeshFilter mf = pd.TagQuad.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return;

            Bounds lb = mf.sharedMesh.bounds;
            Vector3 worldCenter = pd.TagQuad.TransformPoint(lb.center);
            // Etiquette inclinee 24 deg vers le haut face a l'entree (-transform.forward incline vers +Y)
            Vector3 outN = (Quaternion.AngleAxis(-24f, transform.right) * (-transform.forward)).normalized;

            GameObject go = new GameObject($"Canvas_Etiquette_{pd.Index}");
            go.transform.SetParent(transform, true);
            go.transform.position = worldCenter + outN * 0.016f;
            go.transform.rotation = Quaternion.LookRotation(-outN, Vector3.up);
            go.transform.localScale = new Vector3(0.34f / 340f, 0.20f / 200f, 0.001f);

            Canvas cv = go.AddComponent<Canvas>();
            cv.renderMode = RenderMode.WorldSpace;
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(340f, 200f);
            go.AddComponent<Image>().color = new Color(0.96f, 0.93f, 0.85f, 1f);

            GameObject bar = CreatePanel(go.transform, "Bar", new Vector2(0, 78), new Vector2(340, 44), new Color(0.11f, 0.32f, 0.22f, 1f));
            pd.TagAccentBar = bar.GetComponent<Image>();
            pd.TagTitle = CreateLabel(go.transform, "Title", $"PODIUM {pd.Index}", new Vector2(0, 78), new Vector2(320, 38), 20, FontStyle.Bold, new Color(0.98f, 0.90f, 0.56f));
            pd.TagPrice = CreateLabel(go.transform, "Price", "LIBRE", new Vector2(0, 6), new Vector2(320, 66), 34, FontStyle.Bold, new Color(0.10f, 0.14f, 0.18f));
            pd.TagSub   = CreateLabel(go.transform, "Sub", "Posez un meuble [E]", new Vector2(0, -64), new Vector2(320, 52), 17, FontStyle.Bold, new Color(0.28f, 0.34f, 0.40f));
            pd.TagCanvasRoot = go;
        }

        private void RefreshPriceTagUI(PodiumData pd)
        {
            if (pd == null || pd.TagTitle == null) return;
            if (!pd.HasFurniture)
            {
                if (pd.TagAccentBar != null) pd.TagAccentBar.color = new Color(0.20f, 0.28f, 0.34f, 1f);
                pd.TagTitle.text = $"PODIUM {pd.Index} — DISPONIBLE";
                pd.TagPrice.text = "LIBRE";
                pd.TagSub.text = "Apportez un meuble [E]";
            }
            else
            {
                if (pd.TagAccentBar != null) pd.TagAccentBar.color = new Color(0.09f, 0.38f, 0.22f, 1f);
                string v = pd.Furniture.isVarnished ? " (VERNI)" : "";
                pd.TagTitle.text = $"{pd.Furniture.furnitureName}{v}";
                pd.TagPrice.text = $"{pd.AskingPrice} EUR";
                pd.TagSub.text = $"{PriceTierLabels[pd.TierIndex]}  |  Conseille {pd.RecommendedPrice} EUR\n[E] Modifier le prix";
            }
        }

        private void BuildRegisterUI()
        {
            if (registerScreenQuad == null) return;
            MeshFilter mf = registerScreenQuad.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return;

            Bounds lb = mf.sharedMesh.bounds;
            Vector3 worldCenter = registerScreenQuad.TransformPoint(lb.center);
            Vector3 outN = (Quaternion.AngleAxis(-10f, transform.right) * (-transform.forward)).normalized;

            GameObject go = new GameObject("Canvas_Boutique_Caisse");
            go.transform.SetParent(transform, true);
            go.transform.position = worldCenter + outN * 0.016f;
            go.transform.rotation = Quaternion.LookRotation(-outN, Vector3.up);
            go.transform.localScale = new Vector3(0.50f / 600f, 0.31f / 372f, 0.001f);

            Canvas cv = go.AddComponent<Canvas>();
            cv.renderMode = RenderMode.WorldSpace;
            go.AddComponent<GraphicRaycaster>();
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(600f, 372f);
            go.AddComponent<Image>().color = new Color(0.06f, 0.11f, 0.16f, 1f);
            _regCanvasRoot = go;

            CreatePanel(go.transform, "Top", new Vector2(0, 158), new Vector2(600, 56), new Color(0.09f, 0.32f, 0.22f, 1f));
            CreateLabel(go.transform, "Title", "CAISSE — MENUISERIE ARTISANALE", new Vector2(0, 158), new Vector2(560, 44), 21, FontStyle.Bold, new Color(0.98f, 0.90f, 0.52f));

            // Bouton OUVERTE / FERMEE + Bouton ENCAISSER TIROIR
            _regOpenBtnImg = CreateRegBtn(go.transform, "Btn_ToggleOpen", "BOUTIQUE : OUVERTE", new Vector2(-146, 92), new Vector2(276, 56), new Color(0.14f, 0.60f, 0.30f), ToggleShopOpen);
            _regOpenBtnText = _regOpenBtnImg.GetComponentInChildren<Text>();

            Image drwImg = CreateRegBtn(go.transform, "Btn_CollectDrawer", "ENCAISSER TIROIR (0 EUR)", new Vector2(146, 92), new Vector2(276, 56), new Color(0.76f, 0.54f, 0.14f), () => InteractWithCashDrawer());
            _regDrawerBtnText = drwImg.GetComponentInChildren<Text>();

            // Metriques + Historique ventes
            CreatePanel(go.transform, "MetBg", new Vector2(0, 26), new Vector2(568, 52), new Color(0.10f, 0.16f, 0.22f, 1f));
            _regMetricsText = CreateLabel(go.transform, "Met", "", new Vector2(0, 26), new Vector2(548, 44), 18, FontStyle.Bold, Color.white);

            CreatePanel(go.transform, "HistBg", new Vector2(0, -68), new Vector2(568, 120), new Color(0.08f, 0.13f, 0.19f, 1f));
            _regHistoryText = CreateLabel(go.transform, "Hist", "", new Vector2(0, -68), new Vector2(544, 108), 16, FontStyle.Normal, new Color(0.88f, 0.95f, 1.0f), TextAnchor.UpperLeft);

            CreatePanel(go.transform, "Foot", new Vector2(0, -160), new Vector2(600, 50), new Color(0.03f, 0.06f, 0.10f, 1f));
            _regFooterText = CreateLabel(go.transform, "FootTxt", _regFeedback, new Vector2(0, -160), new Vector2(576, 42), 15, FontStyle.Bold, new Color(0.46f, 0.96f, 0.64f));
        }

        private void RefreshRegisterUI()
        {
            if (_regCanvasRoot == null) return;
            if (_regOpenBtnImg != null)
                _regOpenBtnImg.color = IsShopOpen ? new Color(0.14f, 0.60f, 0.30f) : new Color(0.72f, 0.18f, 0.16f);
            if (_regOpenBtnText != null)
                _regOpenBtnText.text = IsShopOpen ? "BOUTIQUE : OUVERTE" : "BOUTIQUE : FERMEE";
            if (_regDrawerBtnText != null)
                _regDrawerBtnText.text = $"ENCAISSER TIROIR ({PendingDrawerCash} EUR)";

            int occupied = 0;
            for (int i = 0; i < 6; i++) if (_podiums[i].HasFurniture) occupied++;
            if (_regMetricsText != null)
                _regMetricsText.text = $"CA DU JOUR : {TodayRevenueEur} EUR  |  VENTES : {TodaySalesCount}  |  PODIUMS : {occupied}/6";

            if (_regHistoryText != null)
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine("DERNIERES VENTES REALISEES :");
                if (SalesHistory.Count == 0)
                    sb.AppendLine("• Aucune vente aujourd'hui — Exposez vos meubles !");
                else
                    for (int i = 0; i < Mathf.Min(4, SalesHistory.Count); i++)
                        sb.AppendLine("• " + SalesHistory[i]);
                _regHistoryText.text = sb.ToString();
            }
            if (_regFooterText != null) _regFooterText.text = _regFeedback;
        }

        private PodiumData GetPodium(int index1Based)
        {
            int idx = index1Based - 1;
            return (idx >= 0 && idx < _podiums.Length) ? _podiums[idx] : null;
        }

        private static FinishedFurniture GetHeldFurniture(FPSInteractionController fps)
        {
            if (fps == null || fps.HeldObject == null) return null;
            return fps.HeldObject.GetComponentInParent<FinishedFurniture>();
        }

        private bool TryFindRegBtn(Vector3 hitPt, out RegBtn matched)
        {
            matched = default;
            if (_regCanvasRoot == null || !_regCanvasRoot.activeInHierarchy) return false;
            for (int i = _regButtons.Count - 1; i >= 0; i--)
            {
                RectTransform rt = _regButtons[i].Rect;
                if (rt == null || !rt.gameObject.activeInHierarchy) continue;
                Vector3 lp = rt.InverseTransformPoint(hitPt);
                if (rt.rect.Contains(new Vector2(lp.x, lp.y)))
                {
                    matched = _regButtons[i];
                    return true;
                }
            }
            return false;
        }

        private bool TryClickRegBtn(Vector3 hitPt)
        {
            if (TryFindRegBtn(hitPt, out RegBtn b))
            {
                b.OnClick?.Invoke();
                return true;
            }
            return false;
        }

        private GameObject CreatePanel(Transform parent, string name, Vector2 pos, Vector2 size, Color col)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos; rt.sizeDelta = size;
            Image img = go.AddComponent<Image>(); img.color = col; img.raycastTarget = false;
            return go;
        }

        private Text CreateLabel(Transform parent, string name, string text, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color col, TextAnchor anchor = TextAnchor.MiddleCenter)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos; rt.sizeDelta = size;
            Text t = go.AddComponent<Text>();
            t.font = _font; t.text = text; t.fontSize = fontSize; t.fontStyle = style;
            t.alignment = anchor; t.color = col; t.raycastTarget = false;
            return t;
        }

        private Image CreateRegBtn(Transform parent, string name, string label, Vector2 pos, Vector2 size, Color col, Action onClick)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos; rt.sizeDelta = size;
            Image img = go.AddComponent<Image>(); img.color = col;
            Button b = go.AddComponent<Button>(); b.targetGraphic = img; b.onClick.AddListener(() => onClick?.Invoke());
            CreateLabel(go.transform, "Lbl", label, Vector2.zero, size - new Vector2(10f, 6f), 17, FontStyle.Bold, Color.white);
            _regButtons.Add(new RegBtn { Rect = rt, Label = label, OnClick = onClick });
            return img;
        }

        private static Transform FindDeep(Transform parent, string targetName)
        {
            foreach (Transform c in parent)
            {
                if (c.name == targetName) return c;
                Transform f = FindDeep(c, targetName);
                if (f != null) return f;
            }
            return null;
        }

        private static void PlaySound(AudioClip clip, Vector3 pos, float vol)
        {
            if (clip != null) AudioSource.PlayClipAtPoint(clip, pos, vol);
        }

        private static void EnsureAudioClips()
        {
            if (_chaChingClip != null) return;
            const int sr = 22050;
            // Cha-ching caisse enregistreuse
            {
                int n = (int)(sr * 0.65f);
                float[] d = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    if (t < 0.14f)
                        d[i] = Mathf.Exp(-t * 24f) * 0.35f * Mathf.Sin(2f * Mathf.PI * 1650f * t);
                    else
                    {
                        float t2 = t - 0.14f;
                        d[i] = Mathf.Exp(-t2 * 7.5f) * (0.45f * Mathf.Sin(2f * Mathf.PI * 2480f * t2) + 0.25f * Mathf.Sin(2f * Mathf.PI * 3720f * t2));
                    }
                }
                _chaChingClip = AudioClip.Create("ShopChaChing", n, 1, sr, false);
                _chaChingClip.SetData(d, 0);
            }
            // Clochette comptoir
            {
                int n = (int)(sr * 0.70f);
                float[] d = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    d[i] = Mathf.Exp(-t * 6.0f) * (0.50f * Mathf.Sin(2f * Mathf.PI * 2120f * t) + 0.22f * Mathf.Sin(2f * Mathf.PI * 4240f * t));
                }
                _bellDingClip = AudioClip.Create("ShopBellDing", n, 1, sr, false);
                _bellDingClip.SetData(d, 0);
            }
            // Glissement tiroir-caisse
            {
                int n = (int)(sr * 0.24f);
                float[] d = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    d[i] = Mathf.Sin(Mathf.PI * t / 0.24f) * 0.22f * Mathf.Sin(2f * Mathf.PI * (260f + 180f * t) * t);
                }
                _drawerSlideClip = AudioClip.Create("ShopDrawerSlide", n, 1, sr, false);
                _drawerSlideClip.SetData(d, 0);
            }
        }
    }
}

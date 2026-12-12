using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Systeme diegetique complet de la Mairie du Village (Batiment_Mairie_Complet) :
    /// 1. Horloge 3D de facade animee (Mairie_Horloge_Heure & Mairie_Horloge_Minute).
    /// 2. Guichet Urbanisme & Cadastre (Mairie_Ecran_Cadastre + Maquette 3D des 5 Maisons) :
    ///    - Cliquer/viser une maison sur la maquette affiche son prix, sa surface et son statut (A vendre / Propriete).
    ///    - Achat officiel des 5 Maisons du Village, Permis d'Artisan / Extension d'Atelier, Fourgon Trafic,
    ///      et edition de Cheques physiques de Subvention Artisanale (a encaisser a la Banque!).
    /// 3. Panneau d'Affichage Municipal (Mairie_Panneau_Affichage) :
    ///    - Arretes municipaux et commandes publiques speciales de la Mairie recompensees par cheque officiel.
    /// 4. Distributeur de tickets de file d'attente.
    /// Optimisation iPhone 16e : culling distance par ecran (8.0 m) + rafraichissement plafonne a 20 FPS.
    /// </summary>
    public class MairieSystemsController : MonoBehaviour
    {
        public static MairieSystemsController Instance { get; private set; }

        [Header("References 3D de la Mairie")]
        public Transform clockHourHand;
        public Transform clockMinuteHand;
        public Transform cadastreScreenMesh;
        public Transform noticeBoardMesh;
        public Transform[] maquetteHouses = new Transform[5];

        [Header("Optimisation iPhone 16e (60 FPS Safari iOS WebGL)")]
        public float activeScreenDistance = 8.5f;
        public float activeRefreshFps = 20f;

        // Etat public inspectable
        public int SelectedHouseIndex { get; private set; } = 1; // 1..5
        public bool HasArtisanPermit { get; private set; }
        public int LastQueueTicketNumber { get; private set; }
        public int ActivePublicOrderIndex { get; private set; } = -1;
        public int IssuedChequesCount { get; private set; }

        private static readonly int[] HouseSurfacesM2 = { 0, 42, 78, 118, 165, 220 };
        private static readonly string[] HouseDescriptions =
        {
            "",
            "Studio artisanal chaleureux — Quartier Sud-Ouest",
            "Pavillon lumineux avec jardin — Avenue du Village",
            "Grande maison familiale a etage — Place Sud",
            "Maison bourgeoise en pierre de taille — Cote Est",
            "Villa d'architecte panoramique — Domaine Est"
        };

        private static readonly (string title, string details, int rewardEur)[] PublicOrders =
        {
            ("Salle du Conseil", "Fabriquer 4 chaises + 1 table en chene massif", 950),
            ("Bureau du Maire",  "Renover le pupitre d'orateur & boiseries noyer", 540),
            ("Bibliotheque",     "Fournir 2 etageres sur mesure vernies", 680)
        };

        private struct UiClickBtn
        {
            public RectTransform Rect;
            public string Label;
            public Action OnClick;
        }

        private class MairieScreen
        {
            public GameObject Root;
            public Transform Anchor;
            public readonly List<UiClickBtn> Buttons = new List<UiClickBtn>();
        }

        private MairieScreen _cadScr;
        private MairieScreen _boardScr;

        // UI Cadastre
        private Text _cadHouseTitleText;
        private Text _cadHouseInfoText;
        private Text _cadBuyHouseBtnText;
        private Text _cadPermitBtnText;
        private Text _cadStatusText;
        private string _cadFeedback = "Cliquez une maison sur la maquette 3D ou utilisez l'ecran";
        private int _lastGrantDay = -1;

        // UI Panneau d'Affichage
        private Text _boardDecreeText;
        private readonly Text[] _boardOrderTexts = new Text[3];
        private readonly Image[] _boardOrderImgs = new Image[3];
        private Text _boardFooterText;
        private string _boardFeedback = "Selectionnez une commande publique officielle [E]";

        private float _clockMinutes = 10f * 60f + 12f;
        private float _refreshTimer;
        private bool _uiDirty = true;
        private Font _font;

        private void Awake()
        {
            Instance = this;
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            AutoBindTransforms();
            BuildCadastreUI();
            BuildNoticeBoardUI();
        }

        private void Start()
        {
            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged += MarkDirty;
            RefreshAllUI();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged -= MarkDirty;
        }

        private void MarkDirty() => _uiDirty = true;

        private void AutoBindTransforms()
        {
            if (clockHourHand == null) clockHourHand = FindDeep(transform, "Mairie_Horloge_Heure");
            if (clockMinuteHand == null) clockMinuteHand = FindDeep(transform, "Mairie_Horloge_Minute");
            if (cadastreScreenMesh == null) cadastreScreenMesh = FindDeep(transform, "Mairie_Ecran_Cadastre");
            if (noticeBoardMesh == null) noticeBoardMesh = FindDeep(transform, "Mairie_Panneau_Affichage");
            for (int i = 0; i < 5; i++)
            {
                if (maquetteHouses[i] == null)
                    maquetteHouses[i] = FindDeep(transform, $"Maquette_Maison_{i + 1}");
            }
        }

        private void Update()
        {
            float dt = Time.deltaTime;

            // Anime les aiguilles 3D de l'horloge en facade (1 min de jeu = 4 sec reelles)
            _clockMinutes = (_clockMinutes + dt * 0.25f) % (12f * 60f);
            if (clockMinuteHand != null)
                clockMinuteHand.localRotation = Quaternion.Euler(0f, 0f, -(_clockMinutes % 60f) * 6f);
            if (clockHourHand != null)
                clockHourHand.localRotation = Quaternion.Euler(0f, 0f, -(_clockMinutes / 60f) * 30f);

            // Culling distance par ecran (60 FPS iPhone 16e!)
            Camera cam = Camera.main;
            float maxSqr = activeScreenDistance * activeScreenDistance;
            bool anyActive = false;
            anyActive |= UpdateScreenCulling(_cadScr, cam, maxSqr);
            anyActive |= UpdateScreenCulling(_boardScr, cam, maxSqr);
            if (!anyActive) return;

            _refreshTimer -= dt;
            if (_refreshTimer <= 0f && _uiDirty)
            {
                _refreshTimer = 1f / Mathf.Max(5f, activeRefreshFps);
                _uiDirty = false;
                RefreshAllUI();
            }
        }

        private bool UpdateScreenCulling(MairieScreen scr, Camera cam, float maxSqr)
        {
            if (scr == null || scr.Root == null) return false;
            bool show = true;
            if (cam != null && scr.Anchor != null)
                show = (cam.transform.position - scr.Anchor.position).sqrMagnitude <= maxSqr;
            if (scr.Root.activeSelf != show)
            {
                scr.Root.SetActive(show);
                if (show) _uiDirty = true;
            }
            return show;
        }

        // =====================================================================
        // INTERACTIONS DIEGETIQUES (CADASTRE, MAQUETTE 3D, PANNEAU, TICKETS)
        // =====================================================================

        public string GetPartHoverLabel(MairiePartKind kind, int houseIdx, bool hasHit, Vector3 hitPt)
        {
            switch (kind)
            {
                case MairiePartKind.MaquetteHouse:
                {
                    int idx = Mathf.Clamp(houseIdx, 1, 5);
                    CareerProgressionManager c = CareerProgressionManager.Instance;
                    bool owned = c != null && c.ownedHouseIndex >= idx;
                    string status = owned ? "PROPRIETE DU JOUEUR" : $"{CareerProgressionManager.HousePrices[idx]} EUR — A VENDRE";
                    return $"MAQUETTE : {CareerProgressionManager.HouseNames[idx]} ({HouseSurfacesM2[idx]} m2 | {status}) [E]";
                }
                case MairiePartKind.CadastreScreen:
                    if (hasHit && TryFindButton(_cadScr, hitPt, out UiClickBtn b1))
                        return $"CADASTRE : {b1.Label} [E]";
                    return "ECRAN URBANISME & CADASTRE [E]";

                case MairiePartKind.NoticeBoard:
                    if (hasHit && TryFindButton(_boardScr, hitPt, out UiClickBtn b2))
                        return $"MAIRIE : {b2.Label} [E]";
                    return "PANNEAU D'AFFICHAGE MUNICIPAL [E]";

                case MairiePartKind.TicketDispenser:
                    return $"PRENDRE TICKET DE FILE (#{LastQueueTicketNumber + 1:00}) [E]";
            }
            return "MAIRIE DU VILLAGE";
        }

        public bool HandlePartInteract(MairiePartKind kind, int houseIdx, FPSInteractionController player, bool hasHit, Vector3 hitPt)
        {
            switch (kind)
            {
                case MairiePartKind.MaquetteHouse:
                    SelectMaquetteHouse(houseIdx);
                    return true;

                case MairiePartKind.CadastreScreen:
                    if (hasHit && TryClickButton(_cadScr, hitPt)) return true;
                    return false;

                case MairiePartKind.NoticeBoard:
                    if (hasHit && TryClickButton(_boardScr, hitPt)) return true;
                    AcceptPublicOrder(0);
                    return true;

                case MairiePartKind.TicketDispenser:
                    LastQueueTicketNumber = (LastQueueTicketNumber % 99) + 1;
                    _cadFeedback = $"Ticket n°{LastQueueTicketNumber:00} delivre — Presentez-vous au Guichet Cadastre !";
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.75f);
                    _uiDirty = true;
                    RefreshAllUI();
                    return true;
            }
            return false;
        }

        public void SelectMaquetteHouse(int houseIndex)
        {
            SelectedHouseIndex = Mathf.Clamp(houseIndex, 1, 5);
            CareerProgressionManager c = CareerProgressionManager.Instance;
            bool owned = c != null && c.ownedHouseIndex >= SelectedHouseIndex;
            _cadFeedback = owned
                ? $"{CareerProgressionManager.HouseNames[SelectedHouseIndex]} — Deja en votre possession !"
                : $"{CareerProgressionManager.HouseNames[SelectedHouseIndex]} ({HouseSurfacesM2[SelectedHouseIndex]} m2) — {CareerProgressionManager.HousePrices[SelectedHouseIndex]} EUR";
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                cadastreScreenMesh != null ? cadastreScreenMesh.position : transform.position, 0.7f);
            _uiDirty = true;
            RefreshAllUI();
        }

        public void BuySelectedHouse()
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            if (c == null) return;
            if (c.ownedHouseIndex >= SelectedHouseIndex)
            {
                _cadFeedback = "Vous etes deja proprietaire de cette maison !";
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.65f);
                _uiDirty = true;
                RefreshAllUI();
                return;
            }

            int price = CareerProgressionManager.HousePrices[SelectedHouseIndex];
            if (!c.TrySpendCardOrCash(price))
            {
                _cadFeedback = $"FONDS INSUFFISANTS ({price} EUR requis — Pret Pro dispo a la Banque !)";
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.75f);
                _uiDirty = true;
                RefreshAllUI();
                return;
            }

            c.ownedHouseIndex = SelectedHouseIndex;
            PlayerHouseController.Maison1Instance?.RefreshOwnershipVisuals();
            QuestProgressTracker.Instance?.NotifyHousePurchased(SelectedHouseIndex);
            c.RecordBankTransaction($"-{price} EUR Achat {CareerProgressionManager.HouseNames[SelectedHouseIndex]}");
            SaveGameManager.Instance?.SaveGame();
            c.RefreshDiegeticDisplays();
            _cadFeedback = $"TITRE DE PROPRIETE SIGNÉ : {CareerProgressionManager.HouseNames[SelectedHouseIndex]} !";
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.95f);
            _uiDirty = true;
            RefreshAllUI();
        }

        public void BuyArtisanPermit()
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            if (c == null) return;
            if (HasArtisanPermit)
            {
                _cadFeedback = "Permis d'Artisan & Extension d'Atelier deja delivres !";
                _uiDirty = true;
                RefreshAllUI();
                return;
            }
            const int permitPrice = 350;
            if (!c.TrySpendCardOrCash(permitPrice))
            {
                _cadFeedback = $"Fonds insuffisants ({permitPrice} EUR requis pour le Permis Artisan)";
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.7f);
                _uiDirty = true;
                RefreshAllUI();
                return;
            }
            HasArtisanPermit = true;
            c.RecordBankTransaction($"-{permitPrice} EUR Permis Artisan Mairie");
            SaveGameManager.Instance?.SaveGame();
            _cadFeedback = "PERMIS D'ARTISAN OFFICIEL DELIVRE ! Extension d'atelier autorisee.";
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.9f);
            _uiDirty = true;
            RefreshAllUI();
        }

        public void IssueGrantCheque()
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            int day = c != null ? c.dayNumber : 1;
            if (_lastGrantDay == day)
            {
                _cadFeedback = "Subvention artisanale du jour deja remise sur le comptoir !";
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.65f);
                _uiDirty = true;
                RefreshAllUI();
                return;
            }
            _lastGrantDay = day;
            SpawnOfficialMairieCheque($"Subvention Artisan J{day}", 250);
            _cadFeedback = "CHEQUE 250 EUR pose sur le comptoir ! Portez-le a la Banque [E].";
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.85f);
            _uiDirty = true;
            RefreshAllUI();
        }

        public void AcceptPublicOrder(int index)
        {
            int idx = Mathf.Clamp(index, 0, PublicOrders.Length - 1);
            ActivePublicOrderIndex = idx;
            var ord = PublicOrders[idx];
            // Remet un cheque d'acompte officiel (30%) sur le comptoir du Cadastre a encaisser a la Banque!
            int depositCheque = Mathf.RoundToInt(ord.rewardEur * 0.30f);
            SpawnOfficialMairieCheque($"Acompte {ord.title}", depositCheque);
            _boardFeedback = $"MARCHE PUBLIC ACCEPTE : {ord.title} ({ord.rewardEur} EUR) — Acompte {depositCheque} EUR au guichet !";
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip,
                noticeBoardMesh != null ? noticeBoardMesh.position : transform.position, 0.85f);
            _uiDirty = true;
            RefreshAllUI();
        }

        private void SpawnOfficialMairieCheque(string title, int amount)
        {
            // Pose bien a plat sur le comptoir Cadastre en pierre devant l'ecran
            Vector3 pos = transform.TransformPoint(new Vector3(4.85f, 1.375f, -0.30f - (IssuedChequesCount % 3) * 0.14f));
            BankChequeItem.SpawnPhysicalCheque(transform, pos, transform.rotation * Quaternion.Euler(0f, 10f, 0f),
                title, "Mairie du Village", amount, startKinematic: true);
            IssuedChequesCount++;
        }

        public bool DebugClickButton(string screenId, string btnName)
        {
            MairieScreen scr = screenId == "board" ? _boardScr : _cadScr;
            if (scr == null) return false;
            for (int i = 0; i < scr.Buttons.Count; i++)
            {
                if (scr.Buttons[i].Rect != null && scr.Buttons[i].Rect.name == btnName)
                {
                    scr.Buttons[i].OnClick?.Invoke();
                    return true;
                }
            }
            return false;
        }

        // =====================================================================
        // CONSTRUCTION DES 2 ECRANS WORLD SPACE CANVAS (ZERO isReadable!)
        // =====================================================================

        private MairieScreen CreateCanvasOnQuad(Transform quad, string name, float canvasW, float canvasH, Color bgCol, Vector3 outwardWorld)
        {
            if (quad == null) return null;
            MeshFilter mf = quad.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return null;

            Bounds lb = mf.sharedMesh.bounds;
            Vector3 worldCenter = quad.TransformPoint(lb.center);
            Vector3 outN = outwardWorld.normalized;
            Vector3 s = Vector3.Scale(lb.size, quad.lossyScale);
            float quadH = Mathf.Max(0.28f, Mathf.Abs(s.y));
            float quadW = Mathf.Max(0.45f, Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z)));

            GameObject go = new GameObject(name);
            go.transform.SetParent(transform, true);
            go.transform.position = worldCenter + outN * 0.010f;
            go.transform.rotation = Quaternion.LookRotation(-outN, Vector3.up);
            go.transform.localScale = new Vector3(quadW / canvasW, quadH / canvasH, 0.001f);

            Canvas cv = go.AddComponent<Canvas>();
            cv.renderMode = RenderMode.WorldSpace;
            go.AddComponent<GraphicRaycaster>();
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(canvasW, canvasH);
            go.AddComponent<Image>().color = bgCol;

            return new MairieScreen { Root = go, Anchor = quad };
        }

        private void BuildCadastreUI()
        {
            // Mairie_Ecran_Cadastre regarde vers +Y Blender = -Z local Unity (-transform.forward)
            _cadScr = CreateCanvasOnQuad(cadastreScreenMesh, "Canvas_Mairie_Cadastre", 700f, 420f, new Color(0.06f, 0.11f, 0.19f, 1f), -transform.forward);
            if (_cadScr == null) return;
            Transform root = _cadScr.Root.transform;

            CreatePanel(root, "Top", new Vector2(0, 182), new Vector2(700, 56), new Color(0.11f, 0.24f, 0.46f, 1f));
            CreateLabel(root, "Title", "MAIRIE — URBANISME, CADASTRE & PROPRIETES", new Vector2(0, 182), new Vector2(670, 44), 20, FontStyle.Bold, new Color(0.98f, 0.88f, 0.46f));

            // Fiche de la maison selectionnee sur la Maquette 3D
            CreatePanel(root, "HouseCard", new Vector2(0, 88), new Vector2(660, 110), new Color(0.09f, 0.16f, 0.28f, 1f));
            _cadHouseTitleText = CreateLabel(root, "HT", "", new Vector2(0, 118), new Vector2(640, 38), 21, FontStyle.Bold, Color.white);
            _cadHouseInfoText  = CreateLabel(root, "HI", "", new Vector2(0, 68),  new Vector2(640, 64), 17, FontStyle.Normal, new Color(0.84f, 0.92f, 1.0f));

            // Selecteurs rapides 5 Maisons (en complement du clic direct sur la Maquette 3D!)
            for (int i = 1; i <= 5; i++)
            {
                int idx = i;
                float x = -260f + (i - 1) * 130f;
                CreateScreenBtn(_cadScr, root, $"Btn_M{i}", $"MAISON {i}", new Vector2(x, 4), new Vector2(120, 44), new Color(0.18f, 0.34f, 0.56f), () => SelectMaquetteHouse(idx));
            }

            // 3 Boutons d'action officielle
            Image buyImg = CreateScreenBtn(_cadScr, root, "Btn_BuyHouse", "ACHETER MAISON", new Vector2(-220, -76), new Vector2(212, 82), new Color(0.14f, 0.58f, 0.32f), BuySelectedHouse);
            _cadBuyHouseBtnText = buyImg.GetComponentInChildren<Text>();

            Image permImg = CreateScreenBtn(_cadScr, root, "Btn_Permit", "PERMIS ARTISAN\n(350 EUR)", new Vector2(0, -76), new Vector2(212, 82), new Color(0.16f, 0.46f, 0.78f), BuyArtisanPermit);
            _cadPermitBtnText = permImg.GetComponentInChildren<Text>();

            CreateScreenBtn(_cadScr, root, "Btn_Grant", "CHEQUE SUBVENTION\n(250 EUR)", new Vector2(220, -76), new Vector2(212, 82), new Color(0.78f, 0.56f, 0.14f), IssueGrantCheque);

            CreatePanel(root, "Foot", new Vector2(0, -176), new Vector2(700, 64), new Color(0.03f, 0.06f, 0.11f, 1f));
            _cadStatusText = CreateLabel(root, "Stat", _cadFeedback, new Vector2(0, -176), new Vector2(676, 54), 16, FontStyle.Bold, new Color(0.45f, 0.95f, 0.62f));
        }

        private void BuildNoticeBoardUI()
        {
            // Mairie_Panneau_Affichage sur cloison X = +1.21 Blender regarde -X Blender = +X local Unity (+transform.right)
            _boardScr = CreateCanvasOnQuad(noticeBoardMesh, "Canvas_Mairie_Panneau", 760f, 510f, new Color(0.95f, 0.92f, 0.84f, 1f), transform.right);
            if (_boardScr == null) return;
            Transform root = _boardScr.Root.transform;

            CreatePanel(root, "Top", new Vector2(0, 224), new Vector2(760, 62), new Color(0.09f, 0.22f, 0.48f, 1f));
            CreateLabel(root, "Title", "AFFICHAGE MUNICIPAL OFFICIEL — ARRETES & MARCHES PUBLICS", new Vector2(0, 224), new Vector2(730, 50), 20, FontStyle.Bold, new Color(0.98f, 0.90f, 0.50f));

            // Arretes municipaux
            CreatePanel(root, "DecreeCard", new Vector2(0, 146), new Vector2(716, 78), new Color(0.98f, 0.96f, 0.90f, 1f));
            _boardDecreeText = CreateLabel(root, "DecTxt",
                "ARRETE N°2026-14 : Subvention artisanale de 250 EUR/jour disponible au Guichet Cadastre.\n" +
                "ARRETE N°2026-18 : Encaissement des cheques officiels Mairie a la Borne Cheques de la Banque.",
                new Vector2(0, 146), new Vector2(692, 68), 16, FontStyle.Bold, new Color(0.12f, 0.16f, 0.24f));

            // 3 Commandes publiques cliquables
            for (int i = 0; i < PublicOrders.Length; i++)
            {
                int idx = i;
                float y = 44f - i * 88f;
                var ord = PublicOrders[i];
                _boardOrderImgs[i] = CreateScreenBtn(_boardScr, root, $"Btn_PubOrder_{i}",
                    $"MARCHE PUBLIC #{i + 1} : {ord.title} — {ord.details}  |  CHEQUE {ord.rewardEur} EUR",
                    new Vector2(0, y), new Vector2(716, 74), new Color(0.16f, 0.34f, 0.54f), () => AcceptPublicOrder(idx));
                _boardOrderTexts[i] = _boardOrderImgs[i].GetComponentInChildren<Text>();
            }

            CreatePanel(root, "Foot", new Vector2(0, -220), new Vector2(760, 62), new Color(0.12f, 0.16f, 0.22f, 1f));
            _boardFooterText = CreateLabel(root, "FootTxt", _boardFeedback, new Vector2(0, -220), new Vector2(730, 52), 16, FontStyle.Bold, new Color(0.48f, 0.95f, 0.64f));
        }

        private void RefreshAllUI()
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            int idx = Mathf.Clamp(SelectedHouseIndex, 1, 5);
            bool owned = c != null && c.ownedHouseIndex >= idx;
            int price = CareerProgressionManager.HousePrices[idx];

            if (_cadHouseTitleText != null)
                _cadHouseTitleText.text = $"{CareerProgressionManager.HouseNames[idx]}  —  {(owned ? "PROPRIETE DU JOUEUR" : "A VENDRE")}";
            if (_cadHouseInfoText != null)
            {
                string funds = c != null ? $"Votre solde : {c.bankBalance} EUR Banque | {c.cash} EUR Especes" : "";
                _cadHouseInfoText.text = $"Surface : {HouseSurfacesM2[idx]} m2  |  Prix : {price} EUR\n{HouseDescriptions[idx]}\n{funds}";
            }
            if (_cadBuyHouseBtnText != null)
                _cadBuyHouseBtnText.text = owned ? "DEJA PROPRIETAIRE" : $"ACHETER MAISON\n({price} EUR)";
            if (_cadPermitBtnText != null)
                _cadPermitBtnText.text = HasArtisanPermit ? "PERMIS ARTISAN\n(VALIDE ✓)" : "PERMIS ARTISAN\n(350 EUR)";
            if (_cadStatusText != null)
                _cadStatusText.text = _cadFeedback;

            for (int i = 0; i < PublicOrders.Length; i++)
            {
                if (_boardOrderImgs[i] == null) continue;
                bool active = ActivePublicOrderIndex == i;
                _boardOrderImgs[i].color = active ? new Color(0.14f, 0.56f, 0.30f) : new Color(0.16f, 0.34f, 0.54f);
            }
            if (_boardFooterText != null)
                _boardFooterText.text = _boardFeedback;
        }

        private bool TryFindButton(MairieScreen scr, Vector3 hitPt, out UiClickBtn matched)
        {
            matched = default;
            if (scr == null || scr.Root == null || !scr.Root.activeInHierarchy) return false;
            for (int i = scr.Buttons.Count - 1; i >= 0; i--)
            {
                RectTransform rt = scr.Buttons[i].Rect;
                if (rt == null || !rt.gameObject.activeInHierarchy) continue;
                Vector3 lp = rt.InverseTransformPoint(hitPt);
                if (rt.rect.Contains(new Vector2(lp.x, lp.y)))
                {
                    matched = scr.Buttons[i];
                    return true;
                }
            }
            return false;
        }

        private bool TryClickButton(MairieScreen scr, Vector3 hitPt)
        {
            if (TryFindButton(scr, hitPt, out UiClickBtn btn))
            {
                btn.OnClick?.Invoke();
                return true;
            }
            return false;
        }

        private GameObject CreatePanel(Transform parent, string name, Vector2 pos, Vector2 size, Color col)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Image img = go.AddComponent<Image>();
            img.color = col;
            img.raycastTarget = false;
            return go;
        }

        private Text CreateLabel(Transform parent, string name, string text, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color col)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Text t = go.AddComponent<Text>();
            t.font = _font;
            t.text = text;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = col;
            t.raycastTarget = false;
            return t;
        }

        private Image CreateScreenBtn(MairieScreen scr, Transform parent, string name, string label, Vector2 pos, Vector2 size, Color col, Action onClick)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Image img = go.AddComponent<Image>();
            img.color = col;
            Button b = go.AddComponent<Button>();
            b.targetGraphic = img;
            b.onClick.AddListener(() => onClick?.Invoke());
            CreateLabel(go.transform, "Lbl", label, Vector2.zero, size - new Vector2(10f, 8f), 16, FontStyle.Bold, Color.white);
            scr.Buttons.Add(new UiClickBtn { Rect = rt, Label = label.Replace("\n", " "), OnClick = onClick });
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
    }
}

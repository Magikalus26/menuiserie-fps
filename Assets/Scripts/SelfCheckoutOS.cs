using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    public enum CheckoutOSState
    {
        VEILLE = 0,
        SCAN_ARTICLES = 1,
        CHOIX_PAIEMENT = 2,
        TRAITEMENT_TPE = 3,
        TICKET_VALIDE = 4
    }

    /// <summary>
    /// Petit ticket de caisse physique sorti de la fente d'imprimante apres paiement valide.
    /// Lisible au viseur et saisissable en main avec E (ou tap tactile iPhone 16e).
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class CheckoutReceiptItem : MonoBehaviour, IWorkshopMachineInteractable
    {
        public int checkoutNumber;
        public int totalPaid;
        public string paymentMethod;
        public string summaryLine;

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            return $"PRENDRE TICKET CAISSE #{checkoutNumber:00} ({totalPaid} EUR - {paymentMethod}) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null || player.HasAnythingInHand) return false;
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb == null) return false;
            transform.SetParent(null, true);
            player.PublicGrabRigidbody(rb, null);
            return true;
        }
    }

    /// <summary>
    /// Micro-OS tactile 100 % diegetique embarque sur chacune des 5 caisses automatiques (Caisse_Auto_1 a 5) :
    /// - Machine a etats : VEILLE -> SCAN_ARTICLES -> CHOIX_PAIEMENT -> TRAITEMENT_TPE -> TICKET_VALIDE
    /// - Voyant mat lumineux synchronise (Vert libre, Bleu scan, Orange paiement/TPE, Rouge alerte)
    /// - Scan reel obligatoire via SelfCheckoutScanner (en main ou plateau de depose / chariot)
    /// - Paiement reel Carte Bancaire sur Caisse_TPE (barre 1.5s) ou Especes + sauvegarde auto + isPaid = true
    /// - Impression physique d'un Ticket_Caisse + remise en VEILLE apres 4 s
    /// - Optimisation iPhone 16e : rafraichissement 20 FPS uniquement a < 6 m et mise en veille au-dela.
    /// </summary>
    public class SelfCheckoutOS : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static readonly List<SelfCheckoutOS> AllCheckouts = new List<SelfCheckoutOS>();

        [Header("Configuration Caisse")]
        public int checkoutNumber = 1;
        public BricoStoreManager storeManager;
        public SelfCheckoutScanner scanner;
        public Transform screenMount;
        public BoxCollider screenCollider;
        public Transform depositTrayPoint;
        public Transform receiptSlotPoint;
        public Renderer statusLampRenderer;
        public Renderer tpeScreenRenderer;

        [Header("Optimisation iPhone 16e")]
        public float activeDistanceMeters = 6.0f;
        public float activeRefreshFps = 20f;

        public CheckoutOSState CurrentState { get; private set; } = CheckoutOSState.VEILLE;
        public int CurrentTotal => _currentTotal;
        public int ScannedItemCount => _scannedItems.Count;
        public bool AwaitingCardTap => _awaitingCardTap;

        private readonly List<BricoMerchandiseItem> _scannedItems = new List<BricoMerchandiseItem>();
        private int _currentTotal;
        private int _scrollOffset;
        private bool _awaitingCardTap;

        private float _tpeProgress;
        private const float TpeAuthDuration = 1.5f;
        private float _validResetTimer;
        private float _alertFlashTimer;
        private string _transientFeedback = "";
        private float _transientFeedbackTimer;
        private float _refreshTimer;
        private float _gameClockMinutes = 9f * 60f + 45f;
        private bool _uiDirty = true;

        // Animation de sortie du ticket physique
        private Transform _animatingReceipt;
        private Vector3 _receiptStartLocal;
        private Vector3 _receiptEndLocal;
        private float _receiptAnimT;

        // World Space Canvas & elements UI
        private const float CanvasW = 520f;
        private const float CanvasH = 370f;
        private const float CanvasScale = 0.00090f; // 0.468m x 0.333m dans la dalle 0.50x0.38m
        private const int VisibleRowCount = 4;

        private Canvas _osCanvas;
        private RectTransform _rootRect;
        private Font _font;

        // Barre superieure
        private Text _topInfoText;
        private Text _topBalanceText;

        // Ecrans par etat
        private GameObject _panelVeille;
        private GameObject _panelScan;
        private GameObject _panelPayment;
        private GameObject _panelTpe;
        private GameObject _panelValid;

        // Scan UI
        private readonly GameObject[] _rowObjects = new GameObject[VisibleRowCount];
        private readonly Text[] _rowNameTexts = new Text[VisibleRowCount];
        private readonly Text[] _rowSubTexts = new Text[VisibleRowCount];
        private readonly Text[] _rowPriceTexts = new Text[VisibleRowCount];
        private Text _scanEmptyHint;
        private Text _scanScrollText;
        private Text _scanTotalText;
        private Text _scanPayBtnText;
        private Image _scanPayBtnImg;
        private Text _scanTrayBtnText;
        private Text _scanFeedbackText;

        // Payment UI
        private Text _payTotalText;
        private Text _payCardSubText;
        private Text _payCashSubText;
        private Text _payPromptText;
        private Image _payCardBtnImg;

        // TPE UI
        private Text _tpeStatusText;
        private RectTransform _tpeProgressFill;
        private Text _tpePercentText;

        // Valid UI
        private Text _validSummaryText;

        // Boutons virtuels cliquables par Raycast 3D (PC & iPhone 16e!)
        private struct VirtualButton
        {
            public RectTransform Rect;
            public string HoverLabel;
            public Func<string> DynamicHoverLabel;
            public Action OnClick;
        }
        private readonly List<VirtualButton> _buttons = new List<VirtualButton>();

        private MaterialPropertyBlock _lampMpb;
        private MaterialPropertyBlock _tpeMpb;

        private static readonly Color LampGreen  = new Color(0.12f, 0.90f, 0.34f);
        private static readonly Color LampBlue   = new Color(0.14f, 0.56f, 0.98f);
        private static readonly Color LampOrange = new Color(0.98f, 0.58f, 0.08f);
        private static readonly Color LampRed    = new Color(0.98f, 0.14f, 0.12f);

        private void Awake()
        {
            if (!AllCheckouts.Contains(this))
                AllCheckouts.Add(this);

            _lampMpb = new MaterialPropertyBlock();
            _tpeMpb = new MaterialPropertyBlock();
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _gameClockMinutes = 9f * 60f + 45f + checkoutNumber * 2f;
        }

        private void OnDestroy()
        {
            AllCheckouts.Remove(this);
        }

        private void Start()
        {
            BuildDiegeticOSCanvas();
            SetState(CheckoutOSState.VEILLE);
            UpdateLampVisuals();
        }

        /// <summary>
        /// Permet a MobileTouchControls (iPhone 16e) de taper directement sur n'importe quel ecran de caisse ou TPE a portee.
        /// </summary>
        public static bool TryGlobalTouchRay(Ray ray, FPSInteractionController player)
        {
            for (int i = 0; i < AllCheckouts.Count; i++)
            {
                SelfCheckoutOS os = AllCheckouts[i];
                if (os == null || !os.isActiveAndEnabled) continue;
                if (os.TryClickScreenRay(ray))
                    return true;
            }
            return false;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            _gameClockMinutes = (_gameClockMinutes + dt * 1.2f) % (24f * 60f);

            // Animation rapide de sortie du ticket physique
            if (_animatingReceipt != null)
            {
                _receiptAnimT += dt * 2.8f;
                float s = Mathf.SmoothStep(0f, 1f, Mathf.Clamp01(_receiptAnimT));
                _animatingReceipt.localPosition = Vector3.Lerp(_receiptStartLocal, _receiptEndLocal, s);
                if (_receiptAnimT >= 1f)
                    _animatingReceipt = null;
            }

            if (_alertFlashTimer > 0f)
                _alertFlashTimer -= dt;

            if (_transientFeedbackTimer > 0f)
            {
                _transientFeedbackTimer -= dt;
                if (_transientFeedbackTimer <= 0f)
                {
                    _transientFeedback = "";
                    _uiDirty = true;
                }
            }

            // Progression autorisation TPE (1.5 s)
            if (CurrentState == CheckoutOSState.TRAITEMENT_TPE)
            {
                _tpeProgress += dt / TpeAuthDuration;
                _uiDirty = true;
                if (_tpeProgress >= 1f)
                {
                    CompleteTpeAuthorization();
                }
            }
            else if (CurrentState == CheckoutOSState.TICKET_VALIDE)
            {
                _validResetTimer -= dt;
                if (_validResetTimer <= 0f)
                {
                    ResetToIdle();
                }
            }

            // Optimisation iPhone 16e : met en veille le Canvas au-dela de 6 m et plafonne le rafraichissement a 20 FPS!
            bool isNearPlayer = true;
            if (Camera.main != null)
            {
                float sqrDist = (Camera.main.transform.position - transform.position).sqrMagnitude;
                isNearPlayer = sqrDist <= activeDistanceMeters * activeDistanceMeters;
            }

            if (_osCanvas != null && _osCanvas.gameObject.activeSelf != isNearPlayer)
            {
                _osCanvas.gameObject.SetActive(isNearPlayer);
                if (isNearPlayer) _uiDirty = true;
            }

            // Le voyant mat reste visible a distance pour le guidage dans le magasin
            UpdateLampVisuals();

            if (!isNearPlayer) return;

            float interval = 1f / Mathf.Max(5f, activeRefreshFps);
            _refreshTimer -= dt;
            if (_refreshTimer <= 0f)
            {
                _refreshTimer = interval;
                RefreshActiveScreenUI();
            }
            else if (_uiDirty)
            {
                RefreshActiveScreenUI();
            }
        }

        public void SetState(CheckoutOSState newState)
        {
            CurrentState = newState;
            if (newState != CheckoutOSState.CHOIX_PAIEMENT)
                _awaitingCardTap = false;

            if (_panelVeille != null)  _panelVeille.SetActive(newState == CheckoutOSState.VEILLE);
            if (_panelScan != null)    _panelScan.SetActive(newState == CheckoutOSState.SCAN_ARTICLES);
            if (_panelPayment != null) _panelPayment.SetActive(newState == CheckoutOSState.CHOIX_PAIEMENT);
            if (_panelTpe != null)     _panelTpe.SetActive(newState == CheckoutOSState.TRAITEMENT_TPE);
            if (_panelValid != null)   _panelValid.SetActive(newState == CheckoutOSState.TICKET_VALIDE);

            _uiDirty = true;
            RefreshActiveScreenUI();
            UpdateLampVisuals();
        }

        public void StartScanningSession()
        {
            if (CurrentState == CheckoutOSState.VEILLE)
                SetState(CheckoutOSState.SCAN_ARTICLES);
        }

        public void RegisterScannedItem(BricoMerchandiseItem item)
        {
            if (item == null || _scannedItems.Contains(item)) return;

            if (CurrentState == CheckoutOSState.VEILLE || CurrentState == CheckoutOSState.CHOIX_PAIEMENT)
                SetState(CheckoutOSState.SCAN_ARTICLES);

            _scannedItems.Add(item);
            RecalculateTotal();

            // Fait defiler automatiquement jusqu'au dernier article scanne
            if (_scannedItems.Count > VisibleRowCount)
                _scrollOffset = _scannedItems.Count - VisibleRowCount;

            _transientFeedback = $"Scanne : {item.displayName} (+{item.price},00 €)";
            _transientFeedbackTimer = 2.2f;
            _uiDirty = true;
            RefreshActiveScreenUI();
        }

        public void RemoveScannedItemAt(int listIndex)
        {
            CleanupDestroyedItems();
            if (listIndex < 0 || listIndex >= _scannedItems.Count) return;

            BricoMerchandiseItem item = _scannedItems[listIndex];
            _scannedItems.RemoveAt(listIndex);
            if (item != null)
            {
                item.isScanned = false;
                item.ScannedByCheckout = null;
                item.RefreshBadge();
            }

            RecalculateTotal();
            _scrollOffset = Mathf.Clamp(_scrollOffset, 0, Mathf.Max(0, _scannedItems.Count - VisibleRowCount));
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.55f);
            _uiDirty = true;
            RefreshActiveScreenUI();
        }

        public void CancelAndResetSession()
        {
            if (CurrentState == CheckoutOSState.TRAITEMENT_TPE) return;

            for (int i = 0; i < _scannedItems.Count; i++)
            {
                if (_scannedItems[i] != null && !_scannedItems[i].isPaid)
                {
                    _scannedItems[i].isScanned = false;
                    _scannedItems[i].ScannedByCheckout = null;
                    _scannedItems[i].RefreshBadge();
                }
            }

            _scannedItems.Clear();
            _currentTotal = 0;
            _scrollOffset = 0;
            _awaitingCardTap = false;
            _transientFeedback = "";
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.6f);
            SetState(CheckoutOSState.VEILLE);
        }

        public void SetTransientFeedback(string msg)
        {
            _transientFeedback = msg;
            _transientFeedbackTimer = 2.8f;
            _uiDirty = true;
        }

        public void OpenPaymentChoice()
        {
            CleanupDestroyedItems();
            RecalculateTotal();
            if (_scannedItems.Count == 0)
            {
                SetTransientFeedback("Scannez au moins un article avant de payer.");
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.55f);
                return;
            }
            _awaitingCardTap = false;
            SetState(CheckoutOSState.CHOIX_PAIEMENT);
        }

        public void SelectCardPayment()
        {
            if (CurrentState != CheckoutOSState.CHOIX_PAIEMENT) return;
            _awaitingCardTap = true;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.6f);
            _uiDirty = true;
            RefreshActiveScreenUI();
        }

        public void BeginTpeAuthorization()
        {
            CleanupDestroyedItems();
            RecalculateTotal();
            if (_scannedItems.Count == 0)
            {
                SetTransientFeedback("Aucun article scanne a regler.");
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.5f);
                return;
            }
            if (CurrentState == CheckoutOSState.TRAITEMENT_TPE || CurrentState == CheckoutOSState.TICKET_VALIDE)
                return;

            _awaitingCardTap = false;
            _tpeProgress = 0f;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.ScannerBeepClip, transform.position, 0.72f);
            SetState(CheckoutOSState.TRAITEMENT_TPE);
        }

        private void CompleteTpeAuthorization()
        {
            CleanupDestroyedItems();
            RecalculateTotal();
            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (career == null)
            {
                SetState(CheckoutOSState.CHOIX_PAIEMENT);
                return;
            }

            if (!career.TrySpendBank(_currentTotal))
            {
                TriggerPaymentRefused("PAIEMENT REFUSE - Solde insuffisant (Banque)");
                return;
            }

            FinalizePaidPurchase("CARTE BANCAIRE");
        }

        public void PayByCash()
        {
            CleanupDestroyedItems();
            RecalculateTotal();
            if (_scannedItems.Count == 0) return;

            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (career == null) return;

            if (!career.TrySpendCash(_currentTotal))
            {
                TriggerPaymentRefused("PAIEMENT REFUSE - Solde insuffisant (Especes)");
                return;
            }

            FinalizePaidPurchase("ESPECES");
        }

        private void TriggerPaymentRefused(string reason)
        {
            _alertFlashTimer = 2.6f;
            _awaitingCardTap = false;
            _transientFeedback = reason;
            _transientFeedbackTimer = 4.0f;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.90f);
            SetState(CheckoutOSState.CHOIX_PAIEMENT);
        }

        private void FinalizePaidPurchase(string methodLabel)
        {
            int paidTotal = _currentTotal;
            List<string> receiptLines = new List<string>();
            for (int i = 0; i < _scannedItems.Count; i++)
            {
                BricoMerchandiseItem item = _scannedItems[i];
                if (item == null) continue;
                receiptLines.Add($"{item.displayName} : {item.price},00 €");
                item.MarkPaid(storeManager);
                item.ScannedByCheckout = null;
            }

            // Sauvegarde immediate du nouveau solde & des deblocages + notification Quest Book
            QuestProgressTracker.Instance?.NotifyBricoPurchasePaid(_scannedItems.Count);
            CareerProgressionManager.Instance?.SaveCareerToPrefs();
            SaveGameManager.Instance?.SaveGame();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.95f);

            SpawnPhysicalReceipt(receiptLines, paidTotal, methodLabel);

            _scannedItems.Clear();
            _currentTotal = 0;
            _scrollOffset = 0;
            _validResetTimer = 4.0f;
            if (_validSummaryText != null)
                _validSummaryText.text = $"REGLE : {paidTotal},00 € ({methodLabel})\nPortiques antivol deverrouilles.\nTicket imprime ci-dessous.";

            SetState(CheckoutOSState.TICKET_VALIDE);
        }

        private void ResetToIdle()
        {
            _scannedItems.Clear();
            _currentTotal = 0;
            _scrollOffset = 0;
            _awaitingCardTap = false;
            _transientFeedback = "";
            SetState(CheckoutOSState.VEILLE);
        }

        private void SpawnPhysicalReceipt(List<string> lines, int paidTotal, string methodLabel)
        {
            if (receiptSlotPoint == null) return;

            GameObject receiptGo = GameObject.CreatePrimitive(PrimitiveType.Cube);
            receiptGo.name = $"Ticket_Caisse_{checkoutNumber:00}";
            receiptGo.transform.SetParent(receiptSlotPoint, false);
            receiptGo.transform.localScale = new Vector3(0.085f, 0.145f, 0.004f);
            receiptGo.transform.localRotation = Quaternion.Euler(14f, 0f, 0f);
            _receiptStartLocal = new Vector3(0f, 0.01f, 0.02f);
            _receiptEndLocal = new Vector3(0f, -0.055f, 0.085f);
            receiptGo.transform.localPosition = _receiptStartLocal;
            _animatingReceipt = receiptGo.transform;
            _receiptAnimT = 0f;

            Renderer rend = receiptGo.GetComponent<Renderer>();
            if (rend != null)
            {
                Material paperMat = new Material(Shader.Find("Universal Render Pipeline/Lit"));
                paperMat.color = new Color(0.97f, 0.96f, 0.92f);
                paperMat.enableInstancing = true;
                rend.sharedMaterial = paperMat;
            }

            BoxCollider bc = receiptGo.GetComponent<BoxCollider>();
            if (bc != null)
                bc.size = new Vector3(1.6f, 1.3f, 8.0f); // Facilite la saisie au viseur

            Rigidbody rb = receiptGo.AddComponent<Rigidbody>();
            rb.mass = 0.08f;
            rb.isKinematic = true;
            rb.useGravity = false;

            CheckoutReceiptItem item = receiptGo.AddComponent<CheckoutReceiptItem>();
            item.checkoutNumber = checkoutNumber;
            item.totalPaid = paidTotal;
            item.paymentMethod = methodLabel;
            item.summaryLine = $"{lines.Count} art. / {paidTotal} EUR";

            // Texte lisible imprime sur le recto du ticket (oriente +Z vers le client)
            GameObject txtGo = new GameObject("Texte_Ticket");
            txtGo.transform.SetParent(receiptGo.transform, false);
            txtGo.transform.localPosition = new Vector3(0f, 0f, 0.65f);
            txtGo.transform.localRotation = Quaternion.Euler(0f, 180f, 0f);
            txtGo.transform.localScale = new Vector3(1f / 0.085f, 1f / 0.145f, 1f);

            TextMesh tm = txtGo.AddComponent<TextMesh>();
            StringBuilder sb = new StringBuilder();
            sb.AppendLine("GRAND BRICO MATERIAUX");
            sb.AppendLine($"CAISSE {checkoutNumber:00}  {FormatClock()}");
            sb.AppendLine("------------------");
            int maxLines = Mathf.Min(lines.Count, 5);
            for (int i = 0; i < maxLines; i++)
                sb.AppendLine(lines[i]);
            if (lines.Count > maxLines)
                sb.AppendLine($"+{lines.Count - maxLines} autres...");
            sb.AppendLine("------------------");
            sb.AppendLine($"TOTAL : {paidTotal},00 €");
            sb.AppendLine($"PAYE ({methodLabel})");
            tm.text = sb.ToString();
            tm.fontSize = 28;
            tm.characterSize = 0.0020f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.color = new Color(0.10f, 0.10f, 0.12f);
        }

        private void RecalculateTotal()
        {
            CleanupDestroyedItems();
            int sum = 0;
            for (int i = 0; i < _scannedItems.Count; i++)
                sum += _scannedItems[i].price;
            _currentTotal = sum;
        }

        private void CleanupDestroyedItems()
        {
            for (int i = _scannedItems.Count - 1; i >= 0; i--)
            {
                if (_scannedItems[i] == null || _scannedItems[i].isPaid)
                    _scannedItems.RemoveAt(i);
            }
        }

        private string FormatClock()
        {
            int mins = Mathf.FloorToInt(_gameClockMinutes) % (24 * 60);
            return $"{mins / 60:00}:{mins % 60:00}";
        }

        private static string FormatProductSubtitle(BricoMerchandiseItem item)
        {
            if (item == null) return "";
            switch (item.category)
            {
                case BricoProductCategory.WoodPlank:
                case BricoProductCategory.WoodBeam:
                case BricoProductCategory.WoodMassif:
                case BricoProductCategory.WoodPanel:
                    return $"Bois {item.woodSpecies}";
                case BricoProductCategory.ToolPack: return "Outillage";
                case BricoProductCategory.Consumable: return "Quincaillerie / Finition";
                case BricoProductCategory.MachineVoucher: return "Machine Atelier";
                case BricoProductCategory.WorkshopStorage: return "Rangement Atelier";
                default: return "Materiau";
            }
        }

        private void RefreshActiveScreenUI()
        {
            _uiDirty = false;
            if (_osCanvas == null) return;

            CareerProgressionManager career = CareerProgressionManager.Instance;
            int cash = career != null ? career.cash : 0;
            int bank = career != null ? career.bankBalance : 0;

            if (_topInfoText != null)
                _topInfoText.text = $"BRICO  |  CAISSE {checkoutNumber:00}  |  {FormatClock()}";
            if (_topBalanceText != null)
                _topBalanceText.text = $"Esp: {cash}€  Bq: {bank}€";

            if (CurrentState == CheckoutOSState.SCAN_ARTICLES)
            {
                CleanupDestroyedItems();
                RecalculateTotal();

                bool empty = _scannedItems.Count == 0;
                if (_scanEmptyHint != null) _scanEmptyHint.gameObject.SetActive(empty);

                for (int r = 0; r < VisibleRowCount; r++)
                {
                    int idx = _scrollOffset + r;
                    bool show = idx < _scannedItems.Count;
                    if (_rowObjects[r] != null) _rowObjects[r].SetActive(show);
                    if (show)
                    {
                        BricoMerchandiseItem it = _scannedItems[idx];
                        _rowNameTexts[r].text = it.displayName;
                        _rowSubTexts[r].text = FormatProductSubtitle(it);
                        _rowPriceTexts[r].text = $"{it.price},00 €";
                    }
                }

                if (_scanScrollText != null)
                {
                    _scanScrollText.text = _scannedItems.Count > VisibleRowCount
                        ? $"{_scrollOffset + 1}-{Mathf.Min(_scrollOffset + VisibleRowCount, _scannedItems.Count)} / {_scannedItems.Count}"
                        : $"{_scannedItems.Count} art.";
                }

                if (_scanTotalText != null)
                    _scanTotalText.text = $"TOTAL : {_currentTotal},00 €";

                if (_scanPayBtnText != null)
                    _scanPayBtnText.text = $"PAYER ({_currentTotal},00 €)";
                if (_scanPayBtnImg != null)
                    _scanPayBtnImg.color = _scannedItems.Count > 0
                        ? new Color(0.10f, 0.68f, 0.30f)
                        : new Color(0.28f, 0.32f, 0.36f);

                int waiting = scanner != null ? scanner.CountUnscannedTrayOrCartItems() : 0;
                if (_scanTrayBtnText != null)
                    _scanTrayBtnText.text = waiting > 0
                        ? $"Scanner l'article pose ({waiting})"
                        : "Scanner l'article pose";

                if (_scanFeedbackText != null)
                    _scanFeedbackText.text = !string.IsNullOrEmpty(_transientFeedback)
                        ? _transientFeedback
                        : "Passez vos articles un par un devant le scanner laser";
            }
            else if (CurrentState == CheckoutOSState.CHOIX_PAIEMENT)
            {
                RecalculateTotal();
                if (_payTotalText != null)
                    _payTotalText.text = $"TOTAL A PAYER : {_currentTotal},00 €";
                if (_payCardSubText != null)
                    _payCardSubText.text = $"Compte Banque : {bank},00 €";
                if (_payCashSubText != null)
                    _payCashSubText.text = $"Portefeuille : {cash},00 €";
                if (_payCardBtnImg != null)
                    _payCardBtnImg.color = _awaitingCardTap
                        ? new Color(0.10f, 0.56f, 0.96f)
                        : new Color(0.14f, 0.36f, 0.68f);

                if (_payPromptText != null)
                {
                    if (_alertFlashTimer > 0f && !string.IsNullOrEmpty(_transientFeedback))
                    {
                        _payPromptText.text = _transientFeedback;
                        _payPromptText.color = new Color(1.0f, 0.34f, 0.30f);
                    }
                    else if (_awaitingCardTap)
                    {
                        _payPromptText.text = "Presentez votre carte sur le TPE (visez TPE + [E] / tap)";
                        _payPromptText.color = new Color(0.98f, 0.82f, 0.20f);
                    }
                    else
                    {
                        _payPromptText.text = "Choisissez votre mode de reglement ou retirez un article.";
                        _payPromptText.color = new Color(0.84f, 0.90f, 0.96f);
                    }
                }
            }
            else if (CurrentState == CheckoutOSState.TRAITEMENT_TPE)
            {
                float p = Mathf.Clamp01(_tpeProgress);
                if (_tpeStatusText != null)
                    _tpeStatusText.text = $"AUTORISATION EN COURS...\nMontant : {_currentTotal},00 €";
                if (_tpeProgressFill != null)
                    _tpeProgressFill.anchorMax = new Vector2(p, 1f);
                if (_tpePercentText != null)
                    _tpePercentText.text = $"{Mathf.RoundToInt(p * 100f)} %";
            }
        }

        private void UpdateLampVisuals()
        {
            Color lampCol;
            float lampIntensity = 1.35f;

            if (_alertFlashTimer > 0f)
            {
                bool blink = Mathf.FloorToInt(Time.time * 9f) % 2 == 0;
                lampCol = blink ? LampRed : new Color(0.28f, 0.04f, 0.04f);
                lampIntensity = blink ? 2.2f : 0.3f;
            }
            else
            {
                switch (CurrentState)
                {
                    case CheckoutOSState.VEILLE:
                    case CheckoutOSState.TICKET_VALIDE:
                        lampCol = LampGreen;
                        break;
                    case CheckoutOSState.SCAN_ARTICLES:
                        lampCol = LampBlue;
                        break;
                    case CheckoutOSState.CHOIX_PAIEMENT:
                    case CheckoutOSState.TRAITEMENT_TPE:
                        lampCol = LampOrange;
                        if (CurrentState == CheckoutOSState.TRAITEMENT_TPE)
                            lampIntensity = 1.2f + 0.8f * Mathf.Abs(Mathf.Sin(Time.time * 8f));
                        break;
                    default:
                        lampCol = LampGreen;
                        break;
                }
            }

            if (statusLampRenderer != null && _lampMpb != null)
            {
                statusLampRenderer.GetPropertyBlock(_lampMpb);
                _lampMpb.SetColor("_BaseColor", lampCol);
                _lampMpb.SetColor("_EmissionColor", lampCol * lampIntensity);
                statusLampRenderer.SetPropertyBlock(_lampMpb);
            }

            if (tpeScreenRenderer != null && _tpeMpb != null)
            {
                Color tpeCol = (_awaitingCardTap || CurrentState == CheckoutOSState.TRAITEMENT_TPE)
                    ? new Color(0.18f, 0.78f, 1.0f)
                    : (_alertFlashTimer > 0f ? LampRed : new Color(0.12f, 0.24f, 0.36f));
                tpeScreenRenderer.GetPropertyBlock(_tpeMpb);
                _tpeMpb.SetColor("_BaseColor", tpeCol);
                _tpeMpb.SetColor("_EmissionColor", tpeCol * ((_awaitingCardTap || CurrentState == CheckoutOSState.TRAITEMENT_TPE) ? 1.8f : 0.45f));
                tpeScreenRenderer.SetPropertyBlock(_tpeMpb);
            }
        }

        // =========================================================================
        // INTERACTION RAYCAST 3D (PC Viseur + E / Clic & iPhone 16e Tap direct!)
        // =========================================================================

        public bool TryClickScreenRay(Ray ray)
        {
            if (_osCanvas == null || !_osCanvas.gameObject.activeInHierarchy || screenCollider == null)
                return false;

            if (!screenCollider.Raycast(ray, out RaycastHit hit, 4.2f))
                return false;

            for (int i = _buttons.Count - 1; i >= 0; i--)
            {
                RectTransform rt = _buttons[i].Rect;
                if (rt == null || !rt.gameObject.activeInHierarchy) continue;

                Vector3 ptInBtn = rt.InverseTransformPoint(hit.point);
                if (rt.rect.Contains(new Vector2(ptInBtn.x, ptInBtn.y)))
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, hit.point, 0.55f);
                    _buttons[i].OnClick?.Invoke();
                    return true;
                }
            }

            // En veille, cliquer n'importe ou sur l'ecran demarre la session de scan
            if (CurrentState == CheckoutOSState.VEILLE)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, hit.point, 0.55f);
                StartScanningSession();
                return true;
            }
            return true;
        }

        public string GetHoveredButtonLabel(Ray ray)
        {
            if (_osCanvas == null || !_osCanvas.gameObject.activeInHierarchy || screenCollider == null)
                return null;
            if (!screenCollider.Raycast(ray, out RaycastHit hit, 4.2f))
                return null;

            for (int i = _buttons.Count - 1; i >= 0; i--)
            {
                RectTransform rt = _buttons[i].Rect;
                if (rt == null || !rt.gameObject.activeInHierarchy) continue;

                Vector3 ptInBtn = rt.InverseTransformPoint(hit.point);
                if (rt.rect.Contains(new Vector2(ptInBtn.x, ptInBtn.y)))
                {
                    return _buttons[i].DynamicHoverLabel != null
                        ? _buttons[i].DynamicHoverLabel()
                        : _buttons[i].HoverLabel;
                }
            }
            return null;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            FPSInteractionController player = UnityEngine.Object.FindAnyObjectByType<FPSInteractionController>();

            if (actionTag == "tray")
            {
                if (player != null && player.HeldRigidbody != null
                    && player.HeldRigidbody.GetComponent<BricoMerchandiseItem>() != null)
                {
                    return $"POSER ARTICLE SUR PLATEAU DEPOSE #{checkoutNumber:00} [E]";
                }
                int waiting = scanner != null ? scanner.CountUnscannedTrayOrCartItems() : 0;
                return waiting > 0
                    ? $"SCANNER ARTICLE DU PLATEAU ({waiting}) [E]"
                    : $"PLATEAU DEPOSE CAISSE #{checkoutNumber:00}";
            }

            if (actionTag == "tpe")
            {
                if (CurrentState == CheckoutOSState.TRAITEMENT_TPE)
                    return "TPE : AUTORISATION EN COURS...";
                if (_scannedItems.Count == 0)
                    return "TPE SANS CONTACT (SCANNEZ D'ABORD)";
                return $"PAYER CARTE SANS CONTACT TPE ({_currentTotal},00 €) [E]";
            }

            // Si le joueur vise un bouton precis sur l'ecran tactile 3D
            if (player != null && player.playerCamera != null)
            {
                Ray camRay = new Ray(player.playerCamera.transform.position, player.playerCamera.transform.forward);
                string btnLbl = GetHoveredButtonLabel(camRay);
                if (!string.IsNullOrEmpty(btnLbl))
                    return btnLbl + " [E]";
            }

            if (CurrentState == CheckoutOSState.VEILLE)
                return $"CAISSE {checkoutNumber:00} — COMMENCER LE SCAN [E]";
            if (CurrentState == CheckoutOSState.SCAN_ARTICLES)
                return _scannedItems.Count > 0
                    ? $"CAISSE {checkoutNumber:00} ({_scannedItems.Count} art. — {_currentTotal} €) [E]"
                    : $"CAISSE {checkoutNumber:00} — SCANNEZ VOS ARTICLES";
            if (CurrentState == CheckoutOSState.CHOIX_PAIEMENT)
                return _awaitingCardTap
                    ? "PRESENTEZ VOTRE CARTE SUR LE TPE"
                    : $"CHOISIR PAIEMENT ({_currentTotal} €) [E]";
            if (CurrentState == CheckoutOSState.TRAITEMENT_TPE)
                return "AUTORISATION EN COURS...";
            return "PAIEMENT VALIDE — PRENEZ VOTRE TICKET";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null) return false;

            // 1. Plateau de depose gauche : poser l'article tenu en main, ou scanner un article deja pose
            if (actionTag == "tray")
            {
                if (player.HeldRigidbody != null)
                {
                    BricoMerchandiseItem heldMerch = player.HeldRigidbody.GetComponent<BricoMerchandiseItem>();
                    if (heldMerch != null)
                    {
                        player.ReleaseHeldObject();
                        Vector3 dropPos = (depositTrayPoint != null ? depositTrayPoint.position : transform.position)
                            + new Vector3(UnityEngine.Random.Range(-0.14f, 0.14f), 0.12f, UnityEngine.Random.Range(-0.14f, 0.14f));
                        heldMerch.transform.position = dropPos;
                        if (heldMerch.Rb != null)
                        {
                            heldMerch.Rb.linearVelocity = Vector3.zero;
                            heldMerch.Rb.angularVelocity = Vector3.zero;
                        }
                        if (CurrentState == CheckoutOSState.VEILLE)
                            SetState(CheckoutOSState.SCAN_ARTICLES);
                        _uiDirty = true;
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, dropPos, 0.55f);
                        return true;
                    }
                }
                if (scanner != null)
                    return scanner.ScanNextTrayOrCartItem();
                return true;
            }

            // 2. Terminal de paiement TPE sans contact
            if (actionTag == "tpe")
            {
                BeginTpeAuthorization();
                return true;
            }

            // 3. Clic sur un bouton virtuel de l'ecran tactile 3D Caisse_Ecran_UI
            if (player.playerCamera != null)
            {
                Ray camRay = new Ray(player.playerCamera.transform.position, player.playerCamera.transform.forward);
                if (TryClickScreenRay(camRay))
                    return true;
            }

            // Fallback si clic sur le caisson : demarre le scan
            if (CurrentState == CheckoutOSState.VEILLE)
            {
                StartScanningSession();
                return true;
            }
            return true;
        }

        // =========================================================================
        // CONSTRUCTION DU MICRO-OS DIEGETIQUE (WORLD SPACE CANVAS)
        // =========================================================================

        private void BuildDiegeticOSCanvas()
        {
            Transform host = screenMount != null ? screenMount : transform;
            GameObject canvasGo = new GameObject($"SelfCheckoutOS_Canvas_{checkoutNumber:00}");
            canvasGo.transform.SetParent(host, false);
            canvasGo.transform.localPosition = new Vector3(0f, 0f, -0.008f);
            canvasGo.transform.localRotation = Quaternion.identity;
            canvasGo.transform.localScale = Vector3.one * CanvasScale;

            _osCanvas = canvasGo.AddComponent<Canvas>();
            _osCanvas.renderMode = RenderMode.WorldSpace;
            _rootRect = canvasGo.GetComponent<RectTransform>();
            _rootRect.sizeDelta = new Vector2(CanvasW, CanvasH);

            Image bg = canvasGo.AddComponent<Image>();
            bg.color = new Color(0.08f, 0.11f, 0.16f, 0.99f);

            // --- BARRE SUPERIEURE (y = +161, h = 48) ---
            RectTransform topBar = CreatePanel(_rootRect, "TopBar", new Vector2(0f, 161f), new Vector2(CanvasW, 48f), new Color(0.05f, 0.08f, 0.12f));
            _topInfoText = CreateText(topBar, "TopInfo", $"BRICO  |  CAISSE {checkoutNumber:00}  |  09:45", 17, FontStyle.Bold,
                new Color(0.98f, 0.80f, 0.14f), new Vector2(-108f, 9f), new Vector2(290f, 24f), TextAnchor.MiddleLeft);
            _topBalanceText = CreateText(topBar, "TopBal", "Esp: 150€  Bq: 0€", 14, FontStyle.Bold,
                new Color(0.75f, 0.92f, 0.82f), new Vector2(-108f, -12f), new Vector2(290f, 20f), TextAnchor.MiddleLeft);

            CreateVirtualButton(topBar, "Btn_Cancel", "Aide / Annuler", new Vector2(182f, 0f), new Vector2(138f, 34f),
                new Color(0.74f, 0.20f, 0.18f), Color.white, 14, "ANNULER / AIDE CAISSE", null, CancelAndResetSession);

            // --- ECRAN 1 : VEILLE ---
            _panelVeille = CreatePanel(_rootRect, "Panel_Veille", new Vector2(0f, -24f), new Vector2(CanvasW - 16f, CanvasH - 64f), new Color(0.10f, 0.14f, 0.20f)).gameObject;
            CreateText(_panelVeille.transform, "WelcomeLogo", "GRAND BRICO MATERIAUX", 24, FontStyle.Bold,
                new Color(0.98f, 0.80f, 0.14f), new Vector2(0f, 102f), new Vector2(460f, 38f), TextAnchor.MiddleCenter);
            CreateText(_panelVeille.transform, "WelcomeSub", $"CAISSE AUTOMATIQUE {checkoutNumber:00} — LIBRE", 18, FontStyle.Bold,
                new Color(0.32f, 0.92f, 0.48f), new Vector2(0f, 64f), new Vector2(460f, 30f), TextAnchor.MiddleCenter);
            CreateVirtualButton(_panelVeille.transform, "Btn_StartScan", "COMMENCER LE SCAN", new Vector2(0f, -6f), new Vector2(360f, 76f),
                new Color(0.10f, 0.68f, 0.30f), Color.white, 24, "COMMENCER LE SCAN", null, StartScanningSession);
            CreateText(_panelVeille.transform, "WelcomeHint", "Ou passez directement un article devant\nla vitre du scanner laser pour demarrer.", 15, FontStyle.Normal,
                new Color(0.78f, 0.84f, 0.92f), new Vector2(0f, -92f), new Vector2(460f, 48f), TextAnchor.MiddleCenter);

            // --- ECRAN 2 : SCAN_ARTICLES ---
            _panelScan = CreatePanel(_rootRect, "Panel_Scan", new Vector2(0f, -24f), new Vector2(CanvasW - 16f, CanvasH - 64f), new Color(0.09f, 0.12f, 0.18f)).gameObject;

            // Zone liste des articles (4 lignes visibles + fleches scroll)
            RectTransform listBg = CreatePanel(_panelScan.transform, "ListArea", new Vector2(-24f, 48f), new Vector2(436f, 178f), new Color(0.06f, 0.08f, 0.12f));
            _scanEmptyHint = CreateText(listBg, "EmptyHint", "Aucun article scanne.\nApprochez un produit du scanner laser\nou posez-le sur le plateau gauche.", 16, FontStyle.Italic,
                new Color(0.68f, 0.74f, 0.82f), Vector2.zero, new Vector2(410f, 110f), TextAnchor.MiddleCenter);

            for (int r = 0; r < VisibleRowCount; r++)
            {
                int rowCapture = r;
                float ry = 64f - r * 42f;
                RectTransform rowRt = CreatePanel(listBg, $"Row_{r}", new Vector2(0f, ry), new Vector2(424f, 38f),
                    r % 2 == 0 ? new Color(0.12f, 0.16f, 0.23f) : new Color(0.10f, 0.14f, 0.20f));
                _rowObjects[r] = rowRt.gameObject;
                _rowNameTexts[r] = CreateText(rowRt, "Name", "", 15, FontStyle.Bold, Color.white, new Vector2(-78f, 7f), new Vector2(250f, 20f), TextAnchor.MiddleLeft);
                _rowSubTexts[r]  = CreateText(rowRt, "Sub",  "", 11, FontStyle.Normal, new Color(0.68f, 0.78f, 0.88f), new Vector2(-78f, -10f), new Vector2(250f, 16f), TextAnchor.MiddleLeft);
                _rowPriceTexts[r] = CreateText(rowRt, "Price", "", 16, FontStyle.Bold, new Color(0.98f, 0.84f, 0.22f), new Vector2(106f, 0f), new Vector2(92f, 30f), TextAnchor.MiddleRight);

                CreateVirtualButton(rowRt, $"Btn_Del_{r}", "X", new Vector2(182f, 0f), new Vector2(40f, 30f),
                    new Color(0.78f, 0.18f, 0.16f), Color.white, 16, null,
                    () =>
                    {
                        int idx = _scrollOffset + rowCapture;
                        return idx < _scannedItems.Count ? $"RETIRER {_scannedItems[idx].displayName}" : "RETIRER ARTICLE";
                    },
                    () => RemoveScannedItemAt(_scrollOffset + rowCapture));
            }

            // Fleches de defilement a droite de la liste
            CreateVirtualButton(_panelScan.transform, "Btn_ScrollUp", "▲", new Vector2(222f, 108f), new Vector2(44f, 44f),
                new Color(0.18f, 0.24f, 0.34f), Color.white, 20, "DEFILER HAUT", null,
                () => { _scrollOffset = Mathf.Max(0, _scrollOffset - 1); _uiDirty = true; });
            _scanScrollText = CreateText(_panelScan.transform, "ScrollCount", "0 art.", 12, FontStyle.Bold,
                new Color(0.76f, 0.82f, 0.90f), new Vector2(222f, 48f), new Vector2(54f, 26f), TextAnchor.MiddleCenter);
            CreateVirtualButton(_panelScan.transform, "Btn_ScrollDown", "▼", new Vector2(222f, -12f), new Vector2(44f, 44f),
                new Color(0.18f, 0.24f, 0.34f), Color.white, 20, "DEFILER BAS", null,
                () => { _scrollOffset = Mathf.Min(Mathf.Max(0, _scannedItems.Count - VisibleRowCount), _scrollOffset + 1); _uiDirty = true; });

            // Ligne bouton "Scanner l'article pose" + retour feedback
            (_, _scanTrayBtnText) = CreateVirtualButton(_panelScan.transform, "Btn_ScanTray", "Scanner l'article pose",
                new Vector2(-114f, -66f), new Vector2(256f, 36f),
                new Color(0.14f, 0.44f, 0.78f), Color.white, 15, "SCANNER L'ARTICLE POSE", null,
                () => { scanner?.ScanNextTrayOrCartItem(); });
            _scanFeedbackText = CreateText(_panelScan.transform, "Feedback", "", 12, FontStyle.Normal,
                new Color(0.70f, 0.88f, 0.98f), new Vector2(132f, -66f), new Vector2(224f, 36f), TextAnchor.MiddleLeft);

            // Pied de page : TOTAL geant + Bouton PAYER
            RectTransform footer = CreatePanel(_panelScan.transform, "Footer", new Vector2(0f, -120f), new Vector2(492f, 60f), new Color(0.05f, 0.08f, 0.13f));
            _scanTotalText = CreateText(footer, "TotalTxt", "TOTAL : 0,00 €", 26, FontStyle.Bold,
                new Color(0.99f, 0.86f, 0.20f), new Vector2(-114f, 0f), new Vector2(250f, 50f), TextAnchor.MiddleLeft);
            (_scanPayBtnImg, _scanPayBtnText) = CreateVirtualButton(footer, "Btn_Pay", "PAYER (0,00 €)",
                new Vector2(126f, 0f), new Vector2(224f, 48f),
                new Color(0.10f, 0.68f, 0.30f), Color.white, 20, null,
                () => $"PAYER ({_currentTotal},00 €)", OpenPaymentChoice);

            // --- ECRAN 3 : CHOIX_PAIEMENT ---
            _panelPayment = CreatePanel(_rootRect, "Panel_Payment", new Vector2(0f, -24f), new Vector2(CanvasW - 16f, CanvasH - 64f), new Color(0.09f, 0.12f, 0.18f)).gameObject;
            _payTotalText = CreateText(_panelPayment.transform, "PayTotal", "TOTAL A PAYER : 0,00 €", 26, FontStyle.Bold,
                new Color(0.99f, 0.86f, 0.20f), new Vector2(0f, 114f), new Vector2(470f, 42f), TextAnchor.MiddleCenter);

            (_payCardBtnImg, _) = CreateVirtualButton(_panelPayment.transform, "Btn_PayCard", "CARTE BANCAIRE\n(Compte Banque)",
                new Vector2(-120f, 24f), new Vector2(226f, 92f),
                new Color(0.14f, 0.36f, 0.68f), Color.white, 19, "CHOISIR CARTE BANCAIRE (TPE)", null, SelectCardPayment);
            _payCardSubText = CreateText(_panelPayment.transform, "CardSub", "Compte Banque : 0,00 €", 13, FontStyle.Bold,
                new Color(0.76f, 0.90f, 1.0f), new Vector2(-120f, -34f), new Vector2(226f, 24f), TextAnchor.MiddleCenter);

            CreateVirtualButton(_panelPayment.transform, "Btn_PayCash", "ESPECES\n(Portefeuille)",
                new Vector2(120f, 24f), new Vector2(226f, 92f),
                new Color(0.14f, 0.58f, 0.30f), Color.white, 19, "PAYER EN ESPECES", null, PayByCash);
            _payCashSubText = CreateText(_panelPayment.transform, "CashSub", "Portefeuille : 150,00 €", 13, FontStyle.Bold,
                new Color(0.76f, 0.96f, 0.82f), new Vector2(120f, -34f), new Vector2(226f, 24f), TextAnchor.MiddleCenter);

            _payPromptText = CreateText(_panelPayment.transform, "PayPrompt", "", 15, FontStyle.Bold,
                Color.white, new Vector2(0f, -72f), new Vector2(474f, 40f), TextAnchor.MiddleCenter);

            CreateVirtualButton(_panelPayment.transform, "Btn_BackScan", "← Retour aux articles (retirer un produit)",
                new Vector2(0f, -122f), new Vector2(360f, 40f),
                new Color(0.22f, 0.26f, 0.34f), Color.white, 15, "RETOUR AUX ARTICLES", null,
                () => SetState(CheckoutOSState.SCAN_ARTICLES));

            // --- ECRAN 4 : TRAITEMENT_TPE ---
            _panelTpe = CreatePanel(_rootRect, "Panel_TPE", new Vector2(0f, -24f), new Vector2(CanvasW - 16f, CanvasH - 64f), new Color(0.08f, 0.12f, 0.20f)).gameObject;
            CreateText(_panelTpe.transform, "TpeTitle", "TERMINAL DE PAIEMENT TPE", 22, FontStyle.Bold,
                new Color(0.42f, 0.82f, 1.0f), new Vector2(0f, 96f), new Vector2(460f, 36f), TextAnchor.MiddleCenter);
            _tpeStatusText = CreateText(_panelTpe.transform, "TpeStatus", "AUTORISATION EN COURS...", 20, FontStyle.Bold,
                Color.white, new Vector2(0f, 34f), new Vector2(460f, 64f), TextAnchor.MiddleCenter);

            RectTransform barBg = CreatePanel(_panelTpe.transform, "ProgBg", new Vector2(0f, -34f), new Vector2(380f, 30f), new Color(0.14f, 0.18f, 0.26f));
            GameObject fillGo = new GameObject("ProgFill");
            fillGo.transform.SetParent(barBg, false);
            _tpeProgressFill = fillGo.AddComponent<RectTransform>();
            _tpeProgressFill.anchorMin = Vector2.zero;
            _tpeProgressFill.anchorMax = new Vector2(0f, 1f);
            _tpeProgressFill.offsetMin = Vector2.zero;
            _tpeProgressFill.offsetMax = Vector2.zero;
            Image fillImg = fillGo.AddComponent<Image>();
            fillImg.color = new Color(0.16f, 0.84f, 0.44f);

            _tpePercentText = CreateText(_panelTpe.transform, "TpePct", "0 %", 18, FontStyle.Bold,
                new Color(0.98f, 0.84f, 0.20f), new Vector2(0f, -74f), new Vector2(180f, 28f), TextAnchor.MiddleCenter);

            // --- ECRAN 5 : TICKET_VALIDE ---
            _panelValid = CreatePanel(_rootRect, "Panel_Valid", new Vector2(0f, -24f), new Vector2(CanvasW - 16f, CanvasH - 64f), new Color(0.07f, 0.20f, 0.13f)).gameObject;
            CreateText(_panelValid.transform, "ValidOk", "✓ PAIEMENT ACCEPTE !", 28, FontStyle.Bold,
                new Color(0.32f, 0.98f, 0.50f), new Vector2(0f, 74f), new Vector2(460f, 48f), TextAnchor.MiddleCenter);
            _validSummaryText = CreateText(_panelValid.transform, "ValidSub", "", 18, FontStyle.Bold,
                Color.white, new Vector2(0f, -12f), new Vector2(460f, 96f), TextAnchor.MiddleCenter);
            CreateText(_panelValid.transform, "ValidBye", "Merci pour votre visite chez Grand Brico !", 16, FontStyle.Normal,
                new Color(0.78f, 0.96f, 0.84f), new Vector2(0f, -94f), new Vector2(460f, 34f), TextAnchor.MiddleCenter);
        }

        private RectTransform CreatePanel(Transform parent, string name, Vector2 pos, Vector2 size, Color col)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Image img = go.AddComponent<Image>();
            img.color = col;
            img.raycastTarget = false;
            return rt;
        }

        private Text CreateText(Transform parent, string name, string text, int size, FontStyle style, Color col, Vector2 pos, Vector2 sz, TextAnchor align)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = sz;
            Text t = go.AddComponent<Text>();
            t.font = _font;
            t.text = text;
            t.fontSize = size;
            t.fontStyle = style;
            t.color = col;
            t.alignment = align;
            t.raycastTarget = false;
            return t;
        }

        private (Image bg, Text label) CreateVirtualButton(
            Transform parent, string name, string label, Vector2 pos, Vector2 size,
            Color bgCol, Color txtCol, int fontSize, string hoverLabel, Func<string> dynamicHover, Action onClick)
        {
            RectTransform rt = CreatePanel(parent, name, pos, size, bgCol);
            Image bg = rt.GetComponent<Image>();
            Text txt = CreateText(rt, "Label", label, fontSize, FontStyle.Bold, txtCol, Vector2.zero, size - new Vector2(10f, 6f), TextAnchor.MiddleCenter);
            txt.resizeTextForBestFit = true;
            txt.resizeTextMinSize = 10;
            txt.resizeTextMaxSize = fontSize;

            _buttons.Add(new VirtualButton
            {
                Rect = rt,
                HoverLabel = hoverLabel,
                DynamicHoverLabel = dynamicHover,
                OnClick = onClick
            });
            return (bg, txt);
        }
    }
}

using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    public enum BankPartKind
    {
        AtmScreen = 0,
        AtmKeypad = 1,
        AtmCardReader = 2,
        MonnayeurScreen = 3,
        MonnayeurHopper = 4,
        ChequeScreen = 5,
        ChequeSlot = 6,
        GuichetBell = 7,
        GuichetScreen = 8,
        GuichetTray = 9
    }

    /// <summary>
    /// Systeme bancaire 100 % diegetique pour la Banque du Village (Batiment_Banque_Complet) :
    /// 1. Banque_ATM (ATM_Ecran_UI, ATM_Trappe_Billets) : solde courant/epargne, retrait especes avec billets physiques,
    ///    depot especes et virement rapide.
    /// 2. Banque_Machine_Monnayeur (Monnayeur_Ecran_UI, Monnayeur_Tremie) : depot de toute la monnaie du portefeuille
    ///    avec bruit de tri de pieces + comptage rapide a l'ecran.
    /// 3. Banque_Borne_Cheque (BorneCheque_Ecran_UI, BorneCheque_Fente) : avale et scanne un cheque physique tenu en main
    ///    (BankChequeItem), credite le compte et imprime un recu physique.
    /// 4. Banque_Guichet_Accueil (Guichet_Sonnette, Guichet_Ecran_UI) : sonnette physique + services conseiller
    ///    (prets pro CNC/Maisons jusqu'a 6500 EUR, remboursements et releve complet des transactions).
    /// Optimisation iPhone 16e : rafraichissement plafonne a 20 FPS uniquement a < 10 m, mise en veille au-dela.
    /// </summary>
    public class BankSystemsController : MonoBehaviour
    {
        public static BankSystemsController Instance { get; private set; }

        [Header("References 3D des 4 Equipements")]
        public Transform atmScreenMesh;
        public Transform atmCashFlap;
        public Transform atmCardReader;
        public Transform monnayeurScreenMesh;
        public Transform monnayeurHopper;
        public Transform chequeScreenMesh;
        public Transform chequeSlot;
        public Transform guichetBell;
        public Transform guichetScreenMesh;
        public Transform guichetTray;

        [Header("Optimisation iPhone 16e (Safari iOS WebGL 60 FPS)")]
        public float activeDistanceMeters = 10.5f;
        public float activeRefreshFps = 20f;

        // Etat public inspectable
        public bool IsAdvisorActive { get; private set; }
        public bool IsCoinCounting { get; private set; }
        public bool IsChequeScanning { get; private set; }
        public int GuichetActiveTab { get; private set; } // 0 = Prets Pro, 1 = Releve Complet
        public int DispensedCashCount { get; private set; }
        public int CashedChequeCount { get; private set; }

        private struct ScreenButton
        {
            public RectTransform Rect;
            public string Label;
            public Action OnClick;
        }

        private class DiegeticScreen
        {
            public Canvas Canvas;
            public GameObject Root;
            public readonly List<ScreenButton> Buttons = new List<ScreenButton>();
        }

        private DiegeticScreen _atmScreen;
        private DiegeticScreen _monScreen;
        private DiegeticScreen _chqScreen;
        private DiegeticScreen _guiScreen;

        // Textes dynamiques ATM
        private Text _atmBalanceText;
        private Text _atmStatusText;
        private string _atmFeedback = "Pret — Selectionnez une operation";
        private float _atmFeedbackTimer;

        // Animation trappe billets ATM + liasse physique
        private Quaternion _atmFlapClosedRot;
        private float _atmFlapTimer;
        private Transform _atmCashBundle;
        private Vector3 _atmCashStartPos;
        private Vector3 _atmCashEndPos;
        private float _atmCashAnimT;

        // Textes & animation Monnayeur
        private Text _monWalletText;
        private Text _monCounterText;
        private Text _monStatusText;
        private int _coinCountTarget;
        private float _coinCountElapsed;
        private const float CoinCountDuration = 1.55f;
        private string _monFeedback = "Versez vos pieces/billets dans la tremie";

        // Textes & animation Borne Cheques
        private Text _chqInfoText;
        private Text _chqStatusText;
        private RectTransform _chqProgressFill;
        private GameObject _chqProgressBg;
        private BankChequeItem _scanningCheque;
        private Vector3 _chequeFeedStartPos;
        private Vector3 _chequeFeedEndPos;
        private float _chequeScanElapsed;
        private const float ChequeScanDuration = 1.35f;
        private string _chqFeedback = "Presentez un cheque physique devant la fente [E]";
        private int _lastGrantDay = -1;
        private Transform _chequeReceiptAnim;
        private Vector3 _chequeReceiptStart;
        private Vector3 _chequeReceiptEnd;
        private float _chequeReceiptT;

        // Textes & animation Guichet Conseiller
        private Vector3 _bellRestLocalPos;
        private float _bellPressTimer;
        private Text _guiHeaderText;
        private GameObject _guiLoansPanel;
        private GameObject _guiLedgerPanel;
        private Text _guiLoanSummaryText;
        private Text _guiLedgerBodyText;
        private Text _guiStatusText;
        private Image _guiTabLoansImg;
        private Image _guiTabLedgerImg;
        private string _guiFeedback = "Appuyez sur la sonnette [E] pour appeler le conseiller";

        // Audio procedural leger (zero fichier audio lourd)
        private static AudioClip _bellDingClip;
        private static AudioClip _coinSortClip;
        private static AudioClip _cashDispenseClip;
        private static AudioClip _chequeScanClip;
        private static AudioClip _uiClickClip;
        private static AudioClip _errorBeepClip;

        private Font _font;
        private float _refreshTimer;
        private bool _uiDirty = true;

        private void Awake()
        {
            Instance = this;
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            EnsureAudioClips();
            AutoBindMissingTransforms();

            if (atmCashFlap != null) _atmFlapClosedRot = atmCashFlap.localRotation;
            if (guichetBell != null) _bellRestLocalPos = guichetBell.localPosition;

            BuildAtmScreen();
            BuildMonnayeurScreen();
            BuildChequeScreen();
            BuildGuichetScreen();
        }

        private void Start()
        {
            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged += MarkDirty;
            RefreshAllScreensUI();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged -= MarkDirty;
        }

        private void MarkDirty() => _uiDirty = true;

        private void AutoBindMissingTransforms()
        {
            if (atmScreenMesh == null) atmScreenMesh = FindDeep(transform, "ATM_Ecran_UI");
            if (atmCashFlap == null) atmCashFlap = FindDeep(transform, "ATM_Trappe_Billets");
            if (atmCardReader == null) atmCardReader = FindDeep(transform, "ATM_Lecteur_Carte");
            if (monnayeurScreenMesh == null) monnayeurScreenMesh = FindDeep(transform, "Monnayeur_Ecran_UI");
            if (monnayeurHopper == null) monnayeurHopper = FindDeep(transform, "Monnayeur_Tremie");
            if (chequeScreenMesh == null) chequeScreenMesh = FindDeep(transform, "BorneCheque_Ecran_UI");
            if (chequeSlot == null) chequeSlot = FindDeep(transform, "BorneCheque_Fente");
            if (guichetBell == null) guichetBell = FindDeep(transform, "Guichet_Sonnette");
            if (guichetScreenMesh == null) guichetScreenMesh = FindDeep(transform, "Guichet_Ecran_UI");
            if (guichetTray == null) guichetTray = FindDeep(transform, "Guichet_Passe_Documents");
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            UpdatePhysicalAnimations(dt);

            // Culling distance 60 FPS iPhone 16e : desactive les 4 ecrans au-dela de activeDistanceMeters
            Camera cam = Camera.main;
            bool nearby = true;
            if (cam != null)
            {
                float sqr = (cam.transform.position - transform.position).sqrMagnitude;
                nearby = sqr <= activeDistanceMeters * activeDistanceMeters;
            }
            SetScreensActive(nearby);
            if (!nearby) return;

            if (_atmFeedbackTimer > 0f)
            {
                _atmFeedbackTimer -= dt;
                if (_atmFeedbackTimer <= 0f)
                {
                    _atmFeedback = "Pret — Selectionnez une operation";
                    _uiDirty = true;
                }
            }

            // Plafond 20 FPS pour les mises a jour UI Canvas
            _refreshTimer -= dt;
            if (_refreshTimer <= 0f && (_uiDirty || IsCoinCounting || IsChequeScanning))
            {
                _refreshTimer = 1f / Mathf.Max(5f, activeRefreshFps);
                _uiDirty = false;
                RefreshAllScreensUI();
            }
        }

        private void SetScreensActive(bool active)
        {
            if (_atmScreen?.Root != null && _atmScreen.Root.activeSelf != active) _atmScreen.Root.SetActive(active);
            if (_monScreen?.Root != null && _monScreen.Root.activeSelf != active) _monScreen.Root.SetActive(active);
            if (_chqScreen?.Root != null && _chqScreen.Root.activeSelf != active) _chqScreen.Root.SetActive(active);
            if (_guiScreen?.Root != null && _guiScreen.Root.activeSelf != active) _guiScreen.Root.SetActive(active);
        }

        private void UpdatePhysicalAnimations(float dt)
        {
            // 1. Trappe billets ATM + sortie physique de la liasse
            if (atmCashFlap != null)
            {
                if (_atmFlapTimer > 0f) _atmFlapTimer -= dt;
                Quaternion targetRot = _atmFlapTimer > 0f
                    ? _atmFlapClosedRot * Quaternion.Euler(-58f, 0f, 0f)
                    : _atmFlapClosedRot;
                atmCashFlap.localRotation = Quaternion.Lerp(atmCashFlap.localRotation, targetRot, dt * 10f);
            }
            if (_atmCashBundle != null)
            {
                _atmCashAnimT += dt * 1.15f;
                if (_atmCashAnimT <= 1f)
                {
                    _atmCashBundle.position = Vector3.Lerp(_atmCashStartPos, _atmCashEndPos, Mathf.SmoothStep(0f, 1f, _atmCashAnimT));
                }
                else if (_atmCashAnimT > 2.4f)
                {
                    Destroy(_atmCashBundle.gameObject);
                    _atmCashBundle = null;
                }
            }

            // 2. Comptage temps reel Monnayeur
            if (IsCoinCounting)
            {
                _coinCountElapsed += dt;
                if (_coinCountElapsed >= CoinCountDuration)
                {
                    IsCoinCounting = false;
                    CareerProgressionManager c = CareerProgressionManager.Instance;
                    int credited = c != null ? c.DepositAllCashToBank("Versement Monnayeur") : 0;
                    if (credited <= 0 && _coinCountTarget > 0) credited = _coinCountTarget;
                    _monFeedback = $"CREDITE : +{credited} EUR sur votre compte !";
                    SaveGameManager.Instance?.SaveGame();
                    PlayClip(_uiClickClip, monnayeurScreenMesh != null ? monnayeurScreenMesh.position : transform.position, 0.85f);
                    _uiDirty = true;
                }
            }

            // 3. Avaleur + Scan optique Borne Cheques + sortie recu physique
            if (IsChequeScanning && _scanningCheque != null)
            {
                _chequeScanElapsed += dt;
                float t = Mathf.Clamp01(_chequeScanElapsed / ChequeScanDuration);
                float feedT = Mathf.Clamp01(t * 2.1f);
                _scanningCheque.transform.position = Vector3.Lerp(_chequeFeedStartPos, _chequeFeedEndPos, feedT);
                if (t >= 1f)
                {
                    IsChequeScanning = false;
                    int amt = _scanningCheque.amountEur;
                    string issuer = _scanningCheque.issuerName;
                    _scanningCheque.isCashed = true;
                    Destroy(_scanningCheque.gameObject);
                    _scanningCheque = null;

                    CareerProgressionManager.Instance?.CreditBankFromCheque(amt, issuer);
                    SaveGameManager.Instance?.SaveGame();
                    CashedChequeCount++;
                    _chqFeedback = $"CHEQUE VALIDE : +{amt} EUR ({issuer}) ! Recu imprime.";
                    SpawnChequeReceipt(amt, issuer);
                    PlayClip(_uiClickClip, chequeScreenMesh != null ? chequeScreenMesh.position : transform.position, 0.9f);
                    _uiDirty = true;
                }
            }
            if (_chequeReceiptAnim != null)
            {
                _chequeReceiptT += dt * 1.4f;
                if (_chequeReceiptT <= 1f)
                    _chequeReceiptAnim.position = Vector3.Lerp(_chequeReceiptStart, _chequeReceiptEnd, Mathf.SmoothStep(0f, 1f, _chequeReceiptT));
                else if (_chequeReceiptT > 4.5f)
                {
                    Destroy(_chequeReceiptAnim.gameObject);
                    _chequeReceiptAnim = null;
                }
            }

            // 4. Enfoncement physique de la sonnette du guichet
            if (guichetBell != null)
            {
                if (_bellPressTimer > 0f) _bellPressTimer -= dt;
                Vector3 targetPos = _bellRestLocalPos + (_bellPressTimer > 0f ? new Vector3(0f, -0.012f, 0f) : Vector3.zero);
                guichetBell.localPosition = Vector3.Lerp(guichetBell.localPosition, targetPos, dt * 18f);
            }
        }

        // =====================================================================
        // INTERACTIONS DIRECTES (PC E / CLIC & IPHONE 16E TAP)
        // =====================================================================

        public string GetPartHoverLabel(BankPartKind part, FPSInteractionController fps, bool hasHit, Vector3 hitPoint)
        {
            switch (part)
            {
                case BankPartKind.AtmScreen:
                    if (hasHit && TryFindScreenButton(_atmScreen, hitPoint, out ScreenButton b1))
                        return $"DAB : {b1.Label} [E]";
                    return "DISTRIBUTEUR DAB — VISER UN BOUTON [E]";

                case BankPartKind.AtmKeypad:
                case BankPartKind.AtmCardReader:
                    return "DAB : RETIRER 100 EUR RAPIDE [E]";

                case BankPartKind.MonnayeurScreen:
                    if (hasHit && TryFindScreenButton(_monScreen, hitPoint, out ScreenButton b2))
                        return $"MONNAYEUR : {b2.Label} [E]";
                    return "MONNAYEUR AUTOMATIQUE [E]";

                case BankPartKind.MonnayeurHopper:
                {
                    int cash = CareerProgressionManager.Instance != null ? CareerProgressionManager.Instance.cash : 0;
                    return cash > 0 ? $"VERSER TOUTE LA MONNAIE ({cash} EUR) [E]" : "TREMIE MONNAYEUR (PORTEFEUILLE VIDE)";
                }

                case BankPartKind.ChequeScreen:
                    if (hasHit && TryFindScreenButton(_chqScreen, hitPoint, out ScreenButton b3))
                        return $"BORNE CHEQUES : {b3.Label} [E]";
                    return GetChequeHoverLabel(fps);

                case BankPartKind.ChequeSlot:
                    return GetChequeHoverLabel(fps);

                case BankPartKind.GuichetBell:
                    return IsAdvisorActive ? "SONNER LE CONSEILLER [E]" : "APPELER LE CONSEILLER (SONNETTE) [E]";

                case BankPartKind.GuichetScreen:
                    if (!IsAdvisorActive) return "SONNER D'ABORD POUR ACTIVER LE GUICHET [E]";
                    if (hasHit && TryFindScreenButton(_guiScreen, hitPoint, out ScreenButton b4))
                        return $"GUICHET : {b4.Label} [E]";
                    return "ECRAN CONSEILLER BANCAIRE [E]";

                case BankPartKind.GuichetTray:
                    return "PASSE-DOCUMENTS (SONNER LE CONSEILLER) [E]";

                default:
                    return "BANQUE DU VILLAGE";
            }
        }

        private string GetChequeHoverLabel(FPSInteractionController fps)
        {
            BankChequeItem held = GetHeldCheque(fps);
            if (held != null)
                return $"INSERER CHEQUE {held.amountEur} EUR ({held.chequeTitle}) [E]";
            return "BORNE CHEQUES — TENIR UN CHEQUE EN MAIN [E]";
        }

        public bool HandlePartInteract(BankPartKind part, FPSInteractionController player, bool hasHit, Vector3 hitPoint)
        {
            switch (part)
            {
                case BankPartKind.AtmScreen:
                    if (hasHit && TryClickScreen(_atmScreen, hitPoint)) return true;
                    return false;

                case BankPartKind.AtmKeypad:
                case BankPartKind.AtmCardReader:
                    DoAtmWithdraw(100);
                    return true;

                case BankPartKind.MonnayeurScreen:
                    if (hasHit && TryClickScreen(_monScreen, hitPoint)) return true;
                    StartCoinSorterDepositAll();
                    return true;

                case BankPartKind.MonnayeurHopper:
                    StartCoinSorterDepositAll();
                    return true;

                case BankPartKind.ChequeScreen:
                    if (GetHeldCheque(player) != null)
                        return TryInsertHeldCheque(player);
                    if (hasHit && TryClickScreen(_chqScreen, hitPoint)) return true;
                    return false;

                case BankPartKind.ChequeSlot:
                    return TryInsertHeldCheque(player);

                case BankPartKind.GuichetBell:
                case BankPartKind.GuichetTray:
                    RingAdvisorBell();
                    return true;

                case BankPartKind.GuichetScreen:
                    if (!IsAdvisorActive)
                    {
                        RingAdvisorBell();
                        return true;
                    }
                    if (hasHit && TryClickScreen(_guiScreen, hitPoint)) return true;
                    return false;
            }
            return false;
        }

        // =====================================================================
        // ACTIONS METIER DES 4 MACHINES
        // =====================================================================

        public void DoAtmWithdraw(int amount)
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            Vector3 pos = atmScreenMesh != null ? atmScreenMesh.position : transform.position;
            if (c != null && c.WithdrawFromBank(amount))
            {
                DispensedCashCount++;
                _atmFeedback = $"RETRAIT VALIDE : {amount} EUR — Prenez vos billets !";
                _atmFeedbackTimer = 4.0f;
                TriggerAtmCashDispenseVisual();
                SaveGameManager.Instance?.SaveGame();
                PlayClip(_cashDispenseClip, pos, 0.9f);
            }
            else
            {
                _atmFeedback = "SOLDE BANCAIRE INSUFFISANT";
                _atmFeedbackTimer = 3.0f;
                PlayClip(_errorBeepClip, pos, 0.75f);
            }
            _uiDirty = true;
            RefreshAllScreensUI();
        }

        public void DoAtmDeposit(int amount)
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            Vector3 pos = atmScreenMesh != null ? atmScreenMesh.position : transform.position;
            int toDeposit = amount < 0 ? (c != null ? c.cash : 0) : amount;
            if (c != null && toDeposit > 0 && c.DepositToBank(toDeposit))
            {
                _atmFeedback = $"DEPOT VALIDE : +{toDeposit} EUR credite !";
                _atmFeedbackTimer = 3.5f;
                SaveGameManager.Instance?.SaveGame();
                PlayClip(_uiClickClip, pos, 0.85f);
            }
            else
            {
                _atmFeedback = "ESPECES INSUFFISANTES EN PORTEFEUILLE";
                _atmFeedbackTimer = 3.0f;
                PlayClip(_errorBeepClip, pos, 0.75f);
            }
            _uiDirty = true;
            RefreshAllScreensUI();
        }

        public void DoAtmTransferToSavings(int amount)
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            Vector3 pos = atmScreenMesh != null ? atmScreenMesh.position : transform.position;
            if (c != null && c.TransferCheckingToSavings(amount))
            {
                _atmFeedback = $"VIREMENT : {amount} EUR vers Epargne OK";
                _atmFeedbackTimer = 3.5f;
                SaveGameManager.Instance?.SaveGame();
                PlayClip(_uiClickClip, pos, 0.8f);
            }
            else
            {
                _atmFeedback = "SOLDE COURANT INSUFFISANT";
                _atmFeedbackTimer = 3.0f;
                PlayClip(_errorBeepClip, pos, 0.75f);
            }
            _uiDirty = true;
            RefreshAllScreensUI();
        }

        public void DoAtmTransferFromSavings(int amount)
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            Vector3 pos = atmScreenMesh != null ? atmScreenMesh.position : transform.position;
            if (c != null && c.TransferSavingsToChecking(amount))
            {
                _atmFeedback = $"VIREMENT : {amount} EUR vers Compte Courant OK";
                _atmFeedbackTimer = 3.5f;
                SaveGameManager.Instance?.SaveGame();
                PlayClip(_uiClickClip, pos, 0.8f);
            }
            else
            {
                _atmFeedback = "SOLDE EPARGNE INSUFFISANT";
                _atmFeedbackTimer = 3.0f;
                PlayClip(_errorBeepClip, pos, 0.75f);
            }
            _uiDirty = true;
            RefreshAllScreensUI();
        }

        private void TriggerAtmCashDispenseVisual()
        {
            _atmFlapTimer = 2.4f;
            if (atmCashFlap == null) return;
            if (_atmCashBundle != null) Destroy(_atmCashBundle.gameObject);

            GameObject bundle = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bundle.name = "ATM_Billets_Sortie";
            Collider col = bundle.GetComponent<Collider>();
            if (col != null) Destroy(col);

            // Liasse verte/bleue de billets en euros
            Renderer r = bundle.GetComponent<Renderer>();
            if (r != null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                Material m = new Material(sh);
                m.enableInstancing = true;
                Color billCol = new Color(0.24f, 0.68f, 0.36f);
                m.color = billCol;
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", billCol);
                r.sharedMaterial = m;
            }

            Vector3 outDir = GetQuadOutwardNormal(atmScreenMesh);
            bundle.transform.localScale = new Vector3(0.15f, 0.014f, 0.08f);
            bundle.transform.rotation = Quaternion.LookRotation(outDir, Vector3.up);
            _atmCashStartPos = atmCashFlap.position - Vector3.up * 0.04f - outDir * 0.04f;
            _atmCashEndPos = atmCashFlap.position - Vector3.up * 0.04f + outDir * 0.14f;
            bundle.transform.position = _atmCashStartPos;
            _atmCashBundle = bundle.transform;
            _atmCashAnimT = 0f;
        }

        public void StartCoinSorterDepositAll()
        {
            Vector3 pos = monnayeurScreenMesh != null ? monnayeurScreenMesh.position : transform.position;
            if (IsCoinCounting) return;
            CareerProgressionManager c = CareerProgressionManager.Instance;
            if (c == null || c.cash <= 0)
            {
                _monFeedback = "AUCUNE ESPECE A DEPOSER DANS LE PORTEFEUILLE";
                PlayClip(_errorBeepClip, pos, 0.7f);
                _uiDirty = true;
                RefreshAllScreensUI();
                return;
            }
            _coinCountTarget = c.cash;
            _coinCountElapsed = 0f;
            IsCoinCounting = true;
            _monFeedback = "TRI & COMPTAGE DES PIECES EN COURS...";
            PlayClip(_coinSortClip, pos, 0.95f);
            _uiDirty = true;
            RefreshAllScreensUI();
        }

        public void CancelCoinSorter()
        {
            Vector3 pos = monnayeurScreenMesh != null ? monnayeurScreenMesh.position : transform.position;
            IsCoinCounting = false;
            _coinCountTarget = 0;
            _monFeedback = "OPERATION ANNULEE — Pieces rendues dans le bac";
            PlayClip(_uiClickClip, pos, 0.7f);
            _uiDirty = true;
            RefreshAllScreensUI();
        }

        public bool TryInsertHeldCheque(FPSInteractionController player)
        {
            Vector3 pos = chequeSlot != null ? chequeSlot.position : transform.position;
            if (IsChequeScanning) return false;

            BankChequeItem held = GetHeldCheque(player);
            if (held == null || held.isCashed)
            {
                _chqFeedback = "Prenez un cheque physique en main [E] puis presentez-le ici";
                PlayClip(_errorBeepClip, pos, 0.65f);
                _uiDirty = true;
                RefreshAllScreensUI();
                return true;
            }

            player.ReleaseIfHolding(held.gameObject);
            Rigidbody rb = held.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.linearVelocity = Vector3.zero;
            }
            Collider col = held.GetComponent<Collider>();
            if (col != null) col.enabled = false;

            Vector3 outDir = GetQuadOutwardNormal(chequeScreenMesh);
            _chequeFeedStartPos = pos + outDir * 0.14f;
            _chequeFeedEndPos = pos - outDir * 0.08f;
            held.transform.position = _chequeFeedStartPos;
            held.transform.rotation = Quaternion.LookRotation(outDir, Vector3.up);

            _scanningCheque = held;
            _chequeScanElapsed = 0f;
            IsChequeScanning = true;
            _chqFeedback = $"SCAN OPTIQUE : {held.chequeTitle} ({held.amountEur} EUR)...";
            PlayClip(_chequeScanClip, pos, 0.9f);
            _uiDirty = true;
            RefreshAllScreensUI();
            return true;
        }

        public void ClaimDailyGrantCheque()
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            int day = c != null ? c.dayNumber : 1;
            Vector3 pos = chequeSlot != null ? chequeSlot.position : transform.position;
            if (_lastGrantDay == day)
            {
                _chqFeedback = "Subvention du jour deja editee sur le pupitre !";
                PlayClip(_errorBeepClip, pos, 0.65f);
                _uiDirty = true;
                RefreshAllScreensUI();
                return;
            }
            _lastGrantDay = day;
            Vector3 spawnPos = transform.TransformPoint(new Vector3(4.20f, 1.185f, 0.36f));
            BankChequeItem.SpawnPhysicalCheque(transform, spawnPos, transform.rotation * Quaternion.Euler(0f, 88f, -10f), $"Subvention Mairie J{day}", "Mairie du Village", 250, startKinematic: true);
            _chqFeedback = "Cheque 250 EUR pose sur le pupitre ! Prenez-le [E] et inserez-le.";
            PlayClip(_uiClickClip, pos, 0.85f);
            _uiDirty = true;
            RefreshAllScreensUI();
        }

        private void SpawnChequeReceipt(int amount, string issuer)
        {
            if (chequeScreenMesh == null) return;
            if (_chequeReceiptAnim != null) Destroy(_chequeReceiptAnim.gameObject);

            GameObject rec = GameObject.CreatePrimitive(PrimitiveType.Cube);
            rec.name = "Recu_Cheque_Banque";
            Collider col = rec.GetComponent<Collider>();
            if (col != null) Destroy(col);
            rec.transform.localScale = new Vector3(0.09f, 0.13f, 0.004f);

            Vector3 outDir = GetQuadOutwardNormal(chequeScreenMesh);
            rec.transform.rotation = Quaternion.LookRotation(-outDir, Vector3.up);
            _chequeReceiptStart = chequeScreenMesh.position + outDir * 0.01f - Vector3.up * 0.08f + chequeScreenMesh.right * 0.34f;
            _chequeReceiptEnd = _chequeReceiptStart + outDir * 0.09f - Vector3.up * 0.05f;
            rec.transform.position = _chequeReceiptStart;
            _chequeReceiptAnim = rec.transform;
            _chequeReceiptT = 0f;
        }

        public void RingAdvisorBell()
        {
            _bellPressTimer = 0.22f;
            IsAdvisorActive = true;
            _guiFeedback = "Bonjour ! Conseiller disponible — Prets Pro & Releves actifs.";
            Vector3 pos = guichetBell != null ? guichetBell.position : transform.position;
            PlayClip(_bellDingClip, pos, 0.95f);
            _uiDirty = true;
            RefreshAllScreensUI();
        }

        public void DoGuichetLoan(int amount)
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            Vector3 pos = guichetScreenMesh != null ? guichetScreenMesh.position : transform.position;
            if (c != null && c.TakeLoan(amount, creditToBank: true))
            {
                _guiFeedback = $"PRET PRO ACCORDE : +{amount} EUR credite sur compte bancaire !";
                SaveGameManager.Instance?.SaveGame();
                PlayClip(_uiClickClip, pos, 0.9f);
            }
            else
            {
                _guiFeedback = $"PLAFOND PRET PRO ATTEINT (Max {CareerProgressionManager.MaxProfessionalLoanDebt} EUR)";
                PlayClip(_errorBeepClip, pos, 0.75f);
            }
            _uiDirty = true;
            RefreshAllScreensUI();
        }

        public void DoGuichetRepay(int amount)
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            Vector3 pos = guichetScreenMesh != null ? guichetScreenMesh.position : transform.position;
            int amt = amount < 0 && c != null ? c.loanDebt : amount;
            if (c != null && amt > 0 && c.RepayLoan(amt))
            {
                _guiFeedback = $"ECHEANCE REMBOURSEE — Dette restante : {c.loanDebt} EUR";
                SaveGameManager.Instance?.SaveGame();
                PlayClip(_uiClickClip, pos, 0.9f);
            }
            else
            {
                _guiFeedback = c != null && c.loanDebt == 0 ? "AUCUNE DETTE EN COURS" : "FONDS INSUFFISANTS POUR REMBOURSER";
                PlayClip(_errorBeepClip, pos, 0.75f);
            }
            _uiDirty = true;
            RefreshAllScreensUI();
        }

        public void SetGuichetTab(int tab)
        {
            GuichetActiveTab = tab;
            if (_guiLoansPanel != null) _guiLoansPanel.SetActive(tab == 0);
            if (_guiLedgerPanel != null) _guiLedgerPanel.SetActive(tab == 1);
            PlayClip(_uiClickClip, guichetScreenMesh != null ? guichetScreenMesh.position : transform.position, 0.65f);
            _uiDirty = true;
            RefreshAllScreensUI();
        }

        // =====================================================================
        // CONSTRUCTION DES 4 ECRANS WORLD SPACE CANVAS (100 % DIEGETIQUES)
        // =====================================================================

        private DiegeticScreen CreateCanvasOnQuad(Transform quad, string name, float canvasW, float canvasH, Color bgCol, Vector3 outwardHintWorld)
        {
            if (quad == null) return null;
            MeshFilter mf = quad.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return null;

            // Utilise uniquement sharedMesh.bounds (compatible isReadable=false iPhone 16e WebGL!)
            Bounds lb = mf.sharedMesh.bounds;
            Vector3 worldCenter = quad.TransformPoint(lb.center);
            Vector3 outNormal = outwardHintWorld.normalized;

            Vector3 s = Vector3.Scale(lb.size, quad.lossyScale);
            float quadH = Mathf.Max(0.22f, Mathf.Abs(s.y));
            float quadW = Mathf.Max(0.32f, Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z)));

            GameObject go = new GameObject(name);
            go.transform.SetParent(transform, true);
            go.transform.position = worldCenter + outNormal * 0.008f;
            // En Unity World Space Canvas, l'avant UI est -forward -> LookRotation(-outNormal, Vector3.up)
            go.transform.rotation = Quaternion.LookRotation(-outNormal, Vector3.up);
            go.transform.localScale = new Vector3(quadW / canvasW, quadH / canvasH, 0.001f);

            Canvas cv = go.AddComponent<Canvas>();
            cv.renderMode = RenderMode.WorldSpace;
            go.AddComponent<GraphicRaycaster>();
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(canvasW, canvasH);

            Image bg = go.AddComponent<Image>();
            bg.color = bgCol;

            return new DiegeticScreen { Canvas = cv, Root = go };
        }

        private Vector3 GetQuadOutwardNormal(Transform quad)
        {
            if (quad == atmScreenMesh || quad == guichetScreenMesh)
                return -transform.forward;
            if (quad == monnayeurScreenMesh || quad == chequeScreenMesh)
                return -transform.right;
            return -transform.forward;
        }

        private void BuildAtmScreen()
        {
            _atmScreen = CreateCanvasOnQuad(atmScreenMesh, "Canvas_ATM_OS", 640f, 420f, new Color(0.05f, 0.11f, 0.21f, 1f), -transform.forward);
            if (_atmScreen == null) return;
            Transform root = _atmScreen.Root.transform;

            // Bandeau titre
            CreatePanel(root, "TopBar", new Vector2(0, 182), new Vector2(640, 56), new Color(0.09f, 0.25f, 0.48f, 1f));
            CreateLabel(root, "Title", "BANQUE DU VILLAGE — DAB 24/7", new Vector2(0, 182), new Vector2(600, 44), 22, FontStyle.Bold, new Color(0.98f, 0.86f, 0.42f));

            // Soldes
            CreatePanel(root, "BalCard", new Vector2(0, 110), new Vector2(604, 74), new Color(0.08f, 0.16f, 0.29f, 1f));
            _atmBalanceText = CreateLabel(root, "BalTxt", "", new Vector2(0, 110), new Vector2(588, 66), 19, FontStyle.Bold, Color.white);

            // Rangee 1 : Retraits especes (fait sortir billets de ATM_Trappe_Billets)
            CreateScreenBtn(_atmScreen, root, "Btn_W50",  "RETIRER 50 EUR",  new Vector2(-202, 24), new Vector2(188, 66), new Color(0.14f, 0.48f, 0.82f), () => DoAtmWithdraw(50));
            CreateScreenBtn(_atmScreen, root, "Btn_W100", "RETIRER 100 EUR", new Vector2(   0, 24), new Vector2(188, 66), new Color(0.14f, 0.48f, 0.82f), () => DoAtmWithdraw(100));
            CreateScreenBtn(_atmScreen, root, "Btn_W250", "RETIRER 250 EUR", new Vector2( 202, 24), new Vector2(188, 66), new Color(0.14f, 0.48f, 0.82f), () => DoAtmWithdraw(250));

            // Rangee 2 : Depots especes
            CreateScreenBtn(_atmScreen, root, "Btn_D50",  "DEPOSER 50 EUR",  new Vector2(-202, -52), new Vector2(188, 62), new Color(0.14f, 0.56f, 0.34f), () => DoAtmDeposit(50));
            CreateScreenBtn(_atmScreen, root, "Btn_D100", "DEPOSER 100 EUR", new Vector2(   0, -52), new Vector2(188, 62), new Color(0.14f, 0.56f, 0.34f), () => DoAtmDeposit(100));
            CreateScreenBtn(_atmScreen, root, "Btn_DAll", "DEPOSER TOUT",    new Vector2( 202, -52), new Vector2(188, 62), new Color(0.12f, 0.64f, 0.38f), () => DoAtmDeposit(-1));

            // Rangee 3 : Virements rapides Courant <-> Epargne
            CreateScreenBtn(_atmScreen, root, "Btn_ToSav",   "VIREMENT -> EPARGNE 100 EUR", new Vector2(-152, -124), new Vector2(290, 56), new Color(0.76f, 0.54f, 0.14f), () => DoAtmTransferToSavings(100));
            CreateScreenBtn(_atmScreen, root, "Btn_FromSav", "VIREMENT <- EPARGNE 100 EUR", new Vector2( 152, -124), new Vector2(290, 56), new Color(0.62f, 0.44f, 0.14f), () => DoAtmTransferFromSavings(100));

            // Barre statut bas
            CreatePanel(root, "Foot", new Vector2(0, -184), new Vector2(640, 48), new Color(0.03f, 0.07f, 0.14f, 1f));
            _atmStatusText = CreateLabel(root, "Stat", _atmFeedback, new Vector2(0, -184), new Vector2(610, 40), 17, FontStyle.Bold, new Color(0.45f, 0.94f, 0.62f));
        }

        private void BuildMonnayeurScreen()
        {
            _monScreen = CreateCanvasOnQuad(monnayeurScreenMesh, "Canvas_Monnayeur_OS", 600f, 420f, new Color(0.06f, 0.12f, 0.18f, 1f), -transform.right);
            if (_monScreen == null) return;
            Transform root = _monScreen.Root.transform;

            CreatePanel(root, "TopBar", new Vector2(0, 182), new Vector2(600, 56), new Color(0.10f, 0.34f, 0.44f, 1f));
            CreateLabel(root, "Title", "MONNAYEUR AUTOMATIQUE", new Vector2(0, 182), new Vector2(560, 44), 22, FontStyle.Bold, Color.white);

            CreatePanel(root, "InfoBox", new Vector2(0, 96), new Vector2(560, 90), new Color(0.09f, 0.18f, 0.26f, 1f));
            _monWalletText = CreateLabel(root, "Wallet", "", new Vector2(0, 114), new Vector2(540, 42), 20, FontStyle.Bold, new Color(0.98f, 0.88f, 0.44f));
            _monCounterText = CreateLabel(root, "Counter", "0 EUR comptes", new Vector2(0, 72), new Vector2(540, 38), 22, FontStyle.Bold, new Color(0.32f, 0.96f, 0.56f));

            CreateScreenBtn(_monScreen, root, "Btn_AllCoins", "VERSER TOUTE LA MONNAIE\nSUR LE COMPTE BANCAIRE", new Vector2(0, -14), new Vector2(540, 94), new Color(0.14f, 0.62f, 0.36f), StartCoinSorterDepositAll);
            CreateScreenBtn(_monScreen, root, "Btn_Dep50",    "DEPOSER 50 EUR", new Vector2(-140, -108), new Vector2(260, 62), new Color(0.16f, 0.46f, 0.72f), () => DoAtmDeposit(50));
            CreateScreenBtn(_monScreen, root, "Btn_Cancel",   "ANNULER",        new Vector2( 140, -108), new Vector2(260, 62), new Color(0.74f, 0.20f, 0.18f), CancelCoinSorter);

            CreatePanel(root, "Foot", new Vector2(0, -182), new Vector2(600, 52), new Color(0.04f, 0.08f, 0.13f, 1f));
            _monStatusText = CreateLabel(root, "Stat", _monFeedback, new Vector2(0, -182), new Vector2(570, 44), 16, FontStyle.Bold, new Color(0.78f, 0.92f, 1.0f));
        }

        private void BuildChequeScreen()
        {
            _chqScreen = CreateCanvasOnQuad(chequeScreenMesh, "Canvas_BorneCheque_OS", 600f, 420f, new Color(0.08f, 0.10f, 0.16f, 1f), -transform.right);
            if (_chqScreen == null) return;
            Transform root = _chqScreen.Root.transform;

            CreatePanel(root, "TopBar", new Vector2(0, 182), new Vector2(600, 56), new Color(0.14f, 0.28f, 0.46f, 1f));
            CreateLabel(root, "Title", "BORNE VERSEMENT DE CHEQUES", new Vector2(0, 182), new Vector2(560, 44), 21, FontStyle.Bold, new Color(0.98f, 0.88f, 0.48f));

            CreatePanel(root, "Card", new Vector2(0, 74), new Vector2(560, 124), new Color(0.12f, 0.16f, 0.24f, 1f));
            _chqInfoText = CreateLabel(root, "Info", "", new Vector2(0, 74), new Vector2(536, 112), 18, FontStyle.Bold, Color.white);

            // Barre de scan optique
            _chqProgressBg = CreatePanel(root, "ProgBg", new Vector2(0, -16), new Vector2(520, 26), new Color(0.18f, 0.22f, 0.30f, 1f));
            GameObject fill = new GameObject("Fill");
            fill.transform.SetParent(_chqProgressBg.transform, false);
            _chqProgressFill = fill.AddComponent<RectTransform>();
            _chqProgressFill.anchorMin = Vector2.zero;
            _chqProgressFill.anchorMax = new Vector2(0f, 1f);
            _chqProgressFill.offsetMin = Vector2.zero;
            _chqProgressFill.offsetMax = Vector2.zero;
            fill.AddComponent<Image>().color = new Color(0.18f, 0.88f, 0.46f, 1f);

            CreateScreenBtn(_chqScreen, root, "Btn_Grant", "EDITER SUBVENTION MAIRIE (250 EUR)", new Vector2(0, -96), new Vector2(520, 78), new Color(0.76f, 0.54f, 0.14f), ClaimDailyGrantCheque);

            CreatePanel(root, "Foot", new Vector2(0, -182), new Vector2(600, 52), new Color(0.04f, 0.06f, 0.11f, 1f));
            _chqStatusText = CreateLabel(root, "Stat", _chqFeedback, new Vector2(0, -182), new Vector2(570, 44), 16, FontStyle.Bold, new Color(0.46f, 0.94f, 0.66f));
        }

        private void BuildGuichetScreen()
        {
            _guiScreen = CreateCanvasOnQuad(guichetScreenMesh, "Canvas_Guichet_OS", 660f, 400f, new Color(0.06f, 0.09f, 0.15f, 1f), -transform.forward);
            if (_guiScreen == null) return;
            Transform root = _guiScreen.Root.transform;

            CreatePanel(root, "TopBar", new Vector2(0, 174), new Vector2(660, 52), new Color(0.12f, 0.22f, 0.38f, 1f));
            _guiHeaderText = CreateLabel(root, "Title", "GUICHET CONSEILLER — BANQUE DU VILLAGE", new Vector2(0, 174), new Vector2(630, 42), 20, FontStyle.Bold, new Color(0.98f, 0.86f, 0.42f));

            // 2 Onglets : PRETS PRO & RELEVE COMPLET
            _guiTabLoansImg = CreateScreenBtn(_guiScreen, root, "Tab_Loans", "PRETS PRO (CNC / MAISONS)", new Vector2(-162, 120), new Vector2(310, 44), new Color(0.14f, 0.48f, 0.82f), () => SetGuichetTab(0));
            _guiTabLedgerImg = CreateScreenBtn(_guiScreen, root, "Tab_Ledger", "RELEVE COMPLET", new Vector2(162, 120), new Vector2(310, 44), new Color(0.18f, 0.24f, 0.34f), () => SetGuichetTab(1));

            // Onglet 0 : Prets Professionnels & Remboursements
            _guiLoansPanel = new GameObject("LoansPanel");
            _guiLoansPanel.transform.SetParent(root, false);
            RectTransform lpRt = _guiLoansPanel.AddComponent<RectTransform>();
            lpRt.sizeDelta = new Vector2(640, 240);
            lpRt.anchoredPosition = new Vector2(0, -16);

            CreatePanel(_guiLoansPanel.transform, "SumBg", new Vector2(0, 74), new Vector2(620, 54), new Color(0.10f, 0.16f, 0.26f, 1f));
            _guiLoanSummaryText = CreateLabel(_guiLoansPanel.transform, "SumTxt", "", new Vector2(0, 74), new Vector2(600, 46), 17, FontStyle.Bold, Color.white);

            CreateScreenBtn(_guiScreen, _guiLoansPanel.transform, "Btn_L500",  "PRET +500 EUR",  new Vector2(-206, 6), new Vector2(196, 62), new Color(0.78f, 0.56f, 0.14f), () => DoGuichetLoan(500));
            CreateScreenBtn(_guiScreen, _guiLoansPanel.transform, "Btn_L1500", "PRET +1500 EUR", new Vector2(   0, 6), new Vector2(196, 62), new Color(0.78f, 0.56f, 0.14f), () => DoGuichetLoan(1500));
            CreateScreenBtn(_guiScreen, _guiLoansPanel.transform, "Btn_L3000", "PRET +3000 EUR", new Vector2( 206, 6), new Vector2(196, 62), new Color(0.78f, 0.56f, 0.14f), () => DoGuichetLoan(3000));

            CreateScreenBtn(_guiScreen, _guiLoansPanel.transform, "Btn_R250",  "REMB. 250 EUR",  new Vector2(-206, -68), new Vector2(196, 62), new Color(0.14f, 0.58f, 0.34f), () => DoGuichetRepay(250));
            CreateScreenBtn(_guiScreen, _guiLoansPanel.transform, "Btn_R1000", "REMB. 1000 EUR", new Vector2(   0, -68), new Vector2(196, 62), new Color(0.14f, 0.58f, 0.34f), () => DoGuichetRepay(1000));
            CreateScreenBtn(_guiScreen, _guiLoansPanel.transform, "Btn_RAll",  "SOLDER DETTE",   new Vector2( 206, -68), new Vector2(196, 62), new Color(0.12f, 0.66f, 0.40f), () => DoGuichetRepay(-1));

            // Onglet 1 : Releve complet des transactions
            _guiLedgerPanel = new GameObject("LedgerPanel");
            _guiLedgerPanel.transform.SetParent(root, false);
            RectTransform lgRt = _guiLedgerPanel.AddComponent<RectTransform>();
            lgRt.sizeDelta = new Vector2(640, 240);
            lgRt.anchoredPosition = new Vector2(0, -16);
            CreatePanel(_guiLedgerPanel.transform, "LgBg", new Vector2(0, 0), new Vector2(620, 214), new Color(0.09f, 0.14f, 0.22f, 1f));
            _guiLedgerBodyText = CreateLabel(_guiLedgerPanel.transform, "LgTxt", "", new Vector2(0, 0), new Vector2(594, 198), 16, FontStyle.Normal, new Color(0.90f, 0.95f, 1.0f), TextAnchor.UpperLeft);
            _guiLedgerPanel.SetActive(false);

            CreatePanel(root, "Foot", new Vector2(0, -176), new Vector2(660, 46), new Color(0.03f, 0.06f, 0.11f, 1f));
            _guiStatusText = CreateLabel(root, "Stat", _guiFeedback, new Vector2(0, -176), new Vector2(636, 40), 16, FontStyle.Bold, new Color(0.45f, 0.94f, 0.62f));
        }

        private void RefreshAllScreensUI()
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            int cash = c != null ? c.cash : 0;
            int bank = c != null ? c.bankBalance : 0;
            int sav = c != null ? c.savingsBalance : 0;
            int debt = c != null ? c.loanDebt : 0;

            if (_atmBalanceText != null)
                _atmBalanceText.text = $"COURANT : {bank} EUR   |   EPARGNE : {sav} EUR\nPORTEFEUILLE ESPECES : {cash} EUR";
            if (_atmStatusText != null)
                _atmStatusText.text = _atmFeedback;

            if (_monWalletText != null)
                _monWalletText.text = $"PORTEFEUILLE : {cash} EUR   |   COMPTE : {bank} EUR";
            if (_monCounterText != null)
            {
                if (IsCoinCounting)
                {
                    float p = Mathf.Clamp01(_coinCountElapsed / CoinCountDuration);
                    int shown = Mathf.RoundToInt(_coinCountTarget * p);
                    _monCounterText.text = $"COMPTAGE : +{shown} / {_coinCountTarget} EUR";
                }
                else
                {
                    _monCounterText.text = cash > 0 ? $"PRET A VERSER : {cash} EUR" : "PORTEFEUILLE VIDE";
                }
            }
            if (_monStatusText != null)
                _monStatusText.text = _monFeedback;

            if (_chqInfoText != null)
            {
                _chqInfoText.text =
                    $"COMPTE BANCAIRE : {bank} EUR  |  CHEQUES ENCAISSES : {CashedChequeCount}\n" +
                    "1. Prenez un cheque Mairie ou Commande en main [E]\n" +
                    "2. Presentez-le devant la fente lumineuse [E]";
            }
            if (_chqProgressFill != null)
            {
                float prog = IsChequeScanning ? Mathf.Clamp01(_chequeScanElapsed / ChequeScanDuration) : 0f;
                _chqProgressFill.anchorMax = new Vector2(prog, 1f);
            }
            if (_chqStatusText != null)
                _chqStatusText.text = _chqFeedback;

            if (_guiHeaderText != null)
                _guiHeaderText.text = IsAdvisorActive
                    ? "CONSEILLER BANCAIRE ACTIF — BANQUE DU VILLAGE"
                    : "GUICHET EN VEILLE — APPUYEZ SUR LA SONNETTE [E]";
            if (_guiTabLoansImg != null)
                _guiTabLoansImg.color = GuichetActiveTab == 0 ? new Color(0.14f, 0.50f, 0.84f) : new Color(0.18f, 0.24f, 0.34f);
            if (_guiTabLedgerImg != null)
                _guiTabLedgerImg.color = GuichetActiveTab == 1 ? new Color(0.14f, 0.50f, 0.84f) : new Color(0.18f, 0.24f, 0.34f);
            if (_guiLoanSummaryText != null)
                _guiLoanSummaryText.text = $"DETTE ACTUELLE : {debt} / {CareerProgressionManager.MaxProfessionalLoanDebt} EUR  |  BANQUE : {bank} EUR";
            if (_guiLedgerBodyText != null && c != null)
            {
                StringBuilder sb = new StringBuilder();
                sb.AppendLine($"COURANT : {bank} EUR  |  EPARGNE : {sav} EUR  |  DETTE : {debt} EUR");
                sb.AppendLine("------------------------------------------------------");
                int max = Mathf.Min(7, c.bankTransactionHistory.Count);
                for (int i = 0; i < max; i++)
                    sb.AppendLine("• " + c.bankTransactionHistory[i]);
                if (max == 0) sb.AppendLine("• Aucune operation enregistree");
                _guiLedgerBodyText.text = sb.ToString();
            }
            if (_guiStatusText != null)
                _guiStatusText.text = _guiFeedback;
        }

        // =====================================================================
        // RAYCAST BOUTONS UI SUR LES 4 ECRANS 3D
        // =====================================================================

        private bool TryFindScreenButton(DiegeticScreen scr, Vector3 worldHitPoint, out ScreenButton matched)
        {
            matched = default;
            if (scr == null || scr.Root == null || !scr.Root.activeInHierarchy) return false;
            for (int i = scr.Buttons.Count - 1; i >= 0; i--)
            {
                RectTransform rt = scr.Buttons[i].Rect;
                if (rt == null || !rt.gameObject.activeInHierarchy) continue;
                Vector3 localPt = rt.InverseTransformPoint(worldHitPoint);
                if (rt.rect.Contains(new Vector2(localPt.x, localPt.y)))
                {
                    matched = scr.Buttons[i];
                    return true;
                }
            }
            return false;
        }

        private bool TryClickScreen(DiegeticScreen scr, Vector3 worldHitPoint)
        {
            if (TryFindScreenButton(scr, worldHitPoint, out ScreenButton btn))
            {
                btn.OnClick?.Invoke();
                return true;
            }
            return false;
        }

        public bool DebugClickButtonByName(string screenId, string buttonName)
        {
            DiegeticScreen scr = screenId == "atm" ? _atmScreen
                : (screenId == "monnayeur" ? _monScreen
                : (screenId == "cheque" ? _chqScreen : _guiScreen));
            if (scr == null) return false;
            for (int i = 0; i < scr.Buttons.Count; i++)
            {
                if (scr.Buttons[i].Rect != null && scr.Buttons[i].Rect.name == buttonName)
                {
                    scr.Buttons[i].OnClick?.Invoke();
                    return true;
                }
            }
            return false;
        }

        private static BankChequeItem GetHeldCheque(FPSInteractionController fps)
        {
            if (fps == null || fps.HeldObject == null) return null;
            return fps.HeldObject.GetComponentInParent<BankChequeItem>();
        }

        // =====================================================================
        // HELPERS UI & AUDIO PROCEDURAL
        // =====================================================================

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

        private Text CreateLabel(Transform parent, string name, string text, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color col, TextAnchor anchor = TextAnchor.MiddleCenter)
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
            t.alignment = anchor;
            t.color = col;
            t.raycastTarget = false;
            return t;
        }

        private Image CreateScreenBtn(DiegeticScreen scr, Transform parent, string name, string label, Vector2 pos, Vector2 size, Color col, Action onClick)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Image img = go.AddComponent<Image>();
            img.color = col;

            Button btn = go.AddComponent<Button>();
            btn.targetGraphic = img;
            btn.onClick.AddListener(() => onClick?.Invoke());

            CreateLabel(go.transform, "Lbl", label, Vector2.zero, size - new Vector2(10f, 8f), 17, FontStyle.Bold, Color.white);
            scr.Buttons.Add(new ScreenButton { Rect = rt, Label = label.Replace("\n", " "), OnClick = onClick });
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

        private static void PlayClip(AudioClip clip, Vector3 pos, float vol)
        {
            if (clip != null) AudioSource.PlayClipAtPoint(clip, pos, vol);
        }

        private static void EnsureAudioClips()
        {
            if (_bellDingClip != null) return;
            const int sr = 22050;

            // 1. Clochette de guichet en laiton ("DING!" harmonique cristallin)
            {
                int n = (int)(sr * 0.85f);
                float[] data = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    float env = Mathf.Exp(-t * 5.2f);
                    data[i] = env * (0.55f * Mathf.Sin(2f * Mathf.PI * 1980f * t)
                                   + 0.28f * Mathf.Sin(2f * Mathf.PI * 3960f * t)
                                   + 0.14f * Mathf.Sin(2f * Mathf.PI * 5240f * t));
                }
                _bellDingClip = AudioClip.Create("BankBellDing", n, 1, sr, false);
                _bellDingClip.SetData(data, 0);
            }

            // 2. Tri de pieces metalliques (Monnayeur 1.5s)
            {
                int n = (int)(sr * 1.45f);
                float[] data = new float[n];
                System.Random rng = new System.Random(42);
                for (int c = 0; c < 18; c++)
                {
                    int start = (int)((c / 18f) * n * 0.90f);
                    float f1 = 2600f + (float)rng.NextDouble() * 1900f;
                    float f2 = f1 * 1.41f;
                    int len = Mathf.Min((int)(sr * 0.08f), n - start);
                    for (int k = 0; k < len; k++)
                    {
                        float t = k / (float)sr;
                        float e = Mathf.Exp(-t * 36f) * 0.35f;
                        data[start + k] = Mathf.Clamp(data[start + k] + e * (Mathf.Sin(2f * Mathf.PI * f1 * t) + 0.6f * Mathf.Sin(2f * Mathf.PI * f2 * t)), -0.9f, 0.9f);
                    }
                }
                _coinSortClip = AudioClip.Create("BankCoinSort", n, 1, sr, false);
                _coinSortClip.SetData(data, 0);
            }

            // 3. Distributeur de billets ATM (moteur rouleaux + cliquetis)
            {
                int n = (int)(sr * 0.72f);
                float[] data = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    float env = Mathf.Sin(Mathf.PI * t / 0.72f);
                    float pulse = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 26f * t);
                    data[i] = env * pulse * 0.30f * (Mathf.Sin(2f * Mathf.PI * 220f * t) + 0.45f * Mathf.Sin(2f * Mathf.PI * 660f * t));
                }
                _cashDispenseClip = AudioClip.Create("BankCashDispense", n, 1, sr, false);
                _cashDispenseClip.SetData(data, 0);
            }

            // 4. Scanner optique de cheque (moteur avaleur + bip validation)
            {
                int n = (int)(sr * 0.55f);
                float[] data = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    if (t < 0.35f)
                        data[i] = 0.22f * Mathf.Sin(2f * Mathf.PI * (340f + 160f * t) * t);
                    else
                        data[i] = Mathf.Exp(-(t - 0.35f) * 18f) * 0.42f * Mathf.Sin(2f * Mathf.PI * 1480f * t);
                }
                _chequeScanClip = AudioClip.Create("BankChequeScan", n, 1, sr, false);
                _chequeScanClip.SetData(data, 0);
            }

            // 5. Clic UI & Erreur
            {
                int n = (int)(sr * 0.08f);
                float[] data = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    data[i] = Mathf.Exp(-t * 48f) * 0.40f * Mathf.Sin(2f * Mathf.PI * 1120f * t);
                }
                _uiClickClip = AudioClip.Create("BankUiClick", n, 1, sr, false);
                _uiClickClip.SetData(data, 0);
            }
            {
                int n = (int)(sr * 0.22f);
                float[] data = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    data[i] = Mathf.Exp(-t * 10f) * 0.38f * Mathf.Sin(2f * Mathf.PI * 240f * t);
                }
                _errorBeepClip = AudioClip.Create("BankErrorBeep", n, 1, sr, false);
                _errorBeepClip.SetData(data, 0);
            }
        }
    }
}

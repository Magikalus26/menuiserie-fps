using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    public enum AtmOSState
    {
        VEILLE = 0,
        PIN_ENTRY = 1,
        MAIN_MENU = 2,
        CUSTOM_AMOUNT = 3,
        BALANCE_HISTORY = 4,
        DEPOSIT_CASH = 5,
        SAVINGS_TRANSFER = 6,
        DISPENSING = 7
    }

    public enum MonnayeurOSState
    {
        IDLE = 0,
        HOPPER_OPEN = 1,
        COUNTING = 2,
        READY_VALIDATE = 3
    }

    public enum ChequeOSState
    {
        WAIT_CHEQUE = 0,
        ENTER_AMOUNT = 1,
        VALIDATED = 2
    }

    /// <summary>
    /// Veritables petits OS bancaires 100 % diegetiques pilotes par boutons physiques individuels :
    /// - ATM : veille -> insertion Carte_Bancaire_Joueur -> saisie PIN 4 chiffres (ATM_Key_0..9 + VAL) ->
    ///   menu 8 boutons lateraux (G1..G4, D1..D4) -> retrait billets physiques recuperables + ejection carte.
    /// - Monnayeur : bouton physique OUVRIR TREMIE -> volet inox motorise -> depot pieces + comptage temps reel ->
    ///   boutons physiques VALIDER / ANNULER.
    /// - Borne Cheques : insertion cheque physique dans Cheque_Fente_Avaleur -> saisie montant au pave numerique
    ///   (Cheque_Key_0..9 + Cheque_Btn_Corriger/Valider) -> encaissement + impression recu.
    /// - Guichet : Sonnette physique, Passe-Documents coulissant, TPE physique + Ecran Conseiller (Prets Pro & Releve).
    /// Optimisation iPhone 16e : chaque ecran est desactive individuellement au-dela de 6.5 m et plafonne a 20 FPS.
    /// </summary>
    public class BankAutomatesOS : MonoBehaviour
    {
        public static BankAutomatesOS Instance { get; private set; }

        [Header("References 3D — ATM")]
        public Transform atmScreenMesh;
        public Transform atmCardReader;
        public Transform atmCashFlap;

        [Header("References 3D — Monnayeur")]
        public Transform monnayeurScreenMesh;
        public Transform monnayeurHopper;
        public Transform monnayeurFlap;

        [Header("References 3D — Borne Cheques")]
        public Transform chequeScreenMesh;
        public Transform chequeSlot;

        [Header("References 3D — Guichet")]
        public Transform guichetScreenMesh;
        public Transform guichetBell;
        public Transform guichetTray;

        [Header("Optimisation iPhone 16e (60 FPS Safari iOS WebGL)")]
        public float perMachineActiveDistance = 6.8f;
        public float activeRefreshFps = 20f;

        // Etats publics inspectables
        public AtmOSState AtmState { get; private set; } = AtmOSState.VEILLE;
        public MonnayeurOSState MonnayeurState { get; private set; } = MonnayeurOSState.IDLE;
        public ChequeOSState ChequeState { get; private set; } = ChequeOSState.WAIT_CHEQUE;
        public bool IsAdvisorActive { get; private set; }
        public bool IsTrayExtended { get; private set; }
        public int GuichetTab { get; private set; } // 0 = Prets Pro, 1 = Releve
        public string CurrentPinBuffer => _atmPinInput;
        public string CurrentAtmAmountBuffer => _atmAmountInput;
        public string CurrentChequeAmountBuffer => _chequeAmountInput;
        public int PendingMonnayeurCash => _monPendingCash;
        public int DispensedCashCount { get; private set; }
        public int CashedChequeCount { get; private set; }
        public BankCashBundleItem ActiveCashBundle => _activeCashBundle;
        public BankCardItem InsertedCard => _insertedCard;

        private struct ScreenClickButton
        {
            public RectTransform Rect;
            public string Label;
            public Action OnClick;
        }

        private class MachineScreen
        {
            public GameObject Root;
            public Transform Anchor;
            public readonly List<ScreenClickButton> Buttons = new List<ScreenClickButton>();
        }

        private MachineScreen _atmScr;
        private MachineScreen _monScr;
        private MachineScreen _chqScr;
        private MachineScreen _guiScr;

        // --- Etat interne ATM ---
        private bool _atmAwake;
        private string _atmPinInput = "";
        private string _atmAmountInput = "";
        private string _atmFeedback = "Inserez votre carte bancaire [E] sur le lecteur";
        private BankCardItem _insertedCard;
        private bool _cardEjectedWaitingPickup;
        private Vector3 _cardTargetWorldPos;
        private Quaternion _cardTargetWorldRot;
        private Quaternion _atmFlapClosedRot;
        private float _atmFlapOpenTimer;
        private BankCashBundleItem _activeCashBundle;
        private Vector3 _cashStartPos;
        private Vector3 _cashEndPos;
        private float _cashSlideT;

        // UI ATM
        private Text _atmTitleText;
        private Text _atmSubHeaderText;
        private GameObject _atmIdlePanel;
        private Text _atmIdleText;
        private GameObject _atmPinPanel;
        private Text _atmPinDotsText;
        private Text _atmPinHintText;
        private GameObject _atmMenuPanel;
        private readonly Text[] _atmLeftRows = new Text[4];
        private readonly Text[] _atmRightRows = new Text[4];
        private GameObject _atmInputPanel;
        private Text _atmInputPromptText;
        private Text _atmInputValueText;
        private GameObject _atmHistoryPanel;
        private Text _atmHistoryText;
        private Text _atmFooterText;

        // --- Etat interne Monnayeur ---
        private Quaternion _monFlapClosedRot;
        private int _monPendingCash;
        private float _monCountElapsed;
        private const float MonCountDuration = 1.50f;
        private string _monFeedback = "Appuyez sur OUVRIR TREMIE (bouton jaune)";
        private Text _monStateText;
        private Text _monCounterText;
        private Text _monInfoText;
        private Text _monFooterText;

        // --- Etat interne Borne Cheques ---
        private int _pendingChequeRealAmount;
        private string _pendingChequeIssuer = "";
        private string _pendingChequeTitle = "";
        private string _chequeAmountInput = "";
        private string _chequeFeedback = "Inserez un cheque physique dans la fente verte [E]";
        private BankChequeItem _swallowingCheque;
        private Vector3 _chqStartPos;
        private Vector3 _chqEndPos;
        private float _chqSwallowT;
        private Transform _chqReceiptTransform;
        private Vector3 _chqReceiptStart;
        private Vector3 _chqReceiptEnd;
        private float _chqReceiptT;
        private Text _chqStateText;
        private Text _chqInputText;
        private Text _chqHintText;
        private Text _chqFooterText;

        // --- Etat interne Guichet ---
        private Vector3 _trayRestLocalPos;
        private Vector3 _bellRestLocalPos;
        private float _bellPressTimer;
        private Text _guiHeaderText;
        private GameObject _guiLoansPanel;
        private GameObject _guiLedgerPanel;
        private Text _guiLoanSummaryText;
        private Text _guiLedgerText;
        private Text _guiFooterText;
        private Image _guiTabLoansImg;
        private Image _guiTabLedgerImg;
        private string _guiFeedback = "Appuyez sur la sonnette [E] pour appeler le conseiller";

        // Audio procedural leger
        private static AudioClip _keyBeepClip;
        private static AudioClip _confirmBeepClip;
        private static AudioClip _errorBeepClip;
        private static AudioClip _cardMotorClip;
        private static AudioClip _cashDispenseClip;
        private static AudioClip _coinSortClip;
        private static AudioClip _bellDingClip;
        private static AudioClip _flapServoClip;

        private Font _font;
        private float _refreshTimer;
        private bool _uiDirty = true;

        private void Awake()
        {
            Instance = this;
            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            EnsureAudioClips();
            AutoBindTransforms();

            if (atmCashFlap != null) _atmFlapClosedRot = atmCashFlap.localRotation;
            if (monnayeurFlap != null) _monFlapClosedRot = monnayeurFlap.localRotation;
            if (guichetTray != null) _trayRestLocalPos = guichetTray.localPosition;
            if (guichetBell != null) _bellRestLocalPos = guichetBell.localPosition;

            BuildAtmUI();
            BuildMonnayeurUI();
            BuildChequeUI();
            BuildGuichetUI();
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
            if (atmScreenMesh == null) atmScreenMesh = FindDeep(transform, "ATM_Ecran_UI");
            if (atmCardReader == null) atmCardReader = FindDeep(transform, "ATM_Lecteur_Carte");
            if (atmCashFlap == null) atmCashFlap = FindDeep(transform, "ATM_Trappe_Billets");
            if (monnayeurScreenMesh == null) monnayeurScreenMesh = FindDeep(transform, "Monnayeur_Ecran_UI");
            if (monnayeurHopper == null) monnayeurHopper = FindDeep(transform, "Monnayeur_Tremie");
            if (monnayeurFlap == null) monnayeurFlap = FindDeep(transform, "Monnayeur_Volet_Tremie");
            if (chequeScreenMesh == null) chequeScreenMesh = FindDeep(transform, "BorneCheque_Ecran_UI");
            if (chequeSlot == null) chequeSlot = FindDeep(transform, "Cheque_Fente_Avaleur");
            if (guichetScreenMesh == null) guichetScreenMesh = FindDeep(transform, "Guichet_Ecran_UI");
            if (guichetBell == null) guichetBell = FindDeep(transform, "Guichet_Sonnette");
            if (guichetTray == null) guichetTray = FindDeep(transform, "Guichet_Passe_Documents");
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            UpdateMechanicalAnimations(dt);

            // Culling distance individuel par machine (60 FPS iPhone 16e Safari iOS WebGL!)
            Camera cam = Camera.main;
            float maxSqr = perMachineActiveDistance * perMachineActiveDistance;
            bool anyActive = false;
            anyActive |= UpdateScreenDistanceCulling(_atmScr, cam, maxSqr);
            anyActive |= UpdateScreenDistanceCulling(_monScr, cam, maxSqr);
            anyActive |= UpdateScreenDistanceCulling(_chqScr, cam, maxSqr);
            anyActive |= UpdateScreenDistanceCulling(_guiScr, cam, maxSqr);

            if (!anyActive) return;

            // Plafond strict 20 FPS pour rafraichir les ecrans UI actifs
            _refreshTimer -= dt;
            if (_refreshTimer <= 0f && (_uiDirty || MonnayeurState == MonnayeurOSState.COUNTING))
            {
                _refreshTimer = 1f / Mathf.Max(5f, activeRefreshFps);
                _uiDirty = false;
                RefreshAllUI();
            }
        }

        private bool UpdateScreenDistanceCulling(MachineScreen scr, Camera cam, float maxSqr)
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

        private void UpdateMechanicalAnimations(float dt)
        {
            // 1. Carte bancaire dans la fente ATM (insertion / ejection fluide)
            if (_insertedCard != null && _insertedCard.isInsertedInAtm)
            {
                _insertedCard.transform.position = Vector3.Lerp(_insertedCard.transform.position, _cardTargetWorldPos, dt * 10f);
                _insertedCard.transform.rotation = Quaternion.Slerp(_insertedCard.transform.rotation, _cardTargetWorldRot, dt * 10f);
            }

            // 2. Clapet motorise ATM_Trappe_Billets & sortie liasse recuperable
            if (atmCashFlap != null)
            {
                if (_atmFlapOpenTimer > 0f) _atmFlapOpenTimer -= dt;
                bool keepOpen = _atmFlapOpenTimer > 0f || _activeCashBundle != null;
                Quaternion target = keepOpen ? _atmFlapClosedRot * Quaternion.Euler(-58f, 0f, 0f) : _atmFlapClosedRot;
                atmCashFlap.localRotation = Quaternion.Lerp(atmCashFlap.localRotation, target, dt * 10f);
            }
            if (_activeCashBundle != null && _cashSlideT < 1f)
            {
                _cashSlideT = Mathf.Min(1f, _cashSlideT + dt * 1.4f);
                _activeCashBundle.transform.position = Vector3.Lerp(_cashStartPos, _cashEndPos, Mathf.SmoothStep(0f, 1f, _cashSlideT));
            }

            // 3. Volet inox motorise du Monnayeur (Monnayeur_Volet_Tremie) + comptage pieces
            if (monnayeurFlap != null)
            {
                bool flapOpen = MonnayeurState == MonnayeurOSState.HOPPER_OPEN || MonnayeurState == MonnayeurOSState.COUNTING;
                Quaternion target = flapOpen ? _monFlapClosedRot * Quaternion.Euler(0f, 0f, -68f) : _monFlapClosedRot;
                monnayeurFlap.localRotation = Quaternion.Lerp(monnayeurFlap.localRotation, target, dt * 9f);
            }
            if (MonnayeurState == MonnayeurOSState.COUNTING)
            {
                _monCountElapsed += dt;
                if (_monCountElapsed >= MonCountDuration)
                {
                    MonnayeurState = MonnayeurOSState.READY_VALIDATE;
                    _monFeedback = $"COMPTE : {_monPendingCash} EUR — Appuyez sur VALIDER (vert) !";
                    PlaySound(_confirmBeepClip, monnayeurScreenMesh, 0.8f);
                    _uiDirty = true;
                }
            }

            // 4. Avalement physique du cheque dans Cheque_Fente_Avaleur + sortie recu
            if (_swallowingCheque != null)
            {
                _chqSwallowT += dt * 1.8f;
                _swallowingCheque.transform.position = Vector3.Lerp(_chqStartPos, _chqEndPos, Mathf.Clamp01(_chqSwallowT));
                if (_chqSwallowT >= 1f)
                {
                    Destroy(_swallowingCheque.gameObject);
                    _swallowingCheque = null;
                }
            }
            if (_chqReceiptTransform != null)
            {
                _chqReceiptT += dt * 1.4f;
                if (_chqReceiptT <= 1f)
                    _chqReceiptTransform.position = Vector3.Lerp(_chqReceiptStart, _chqReceiptEnd, Mathf.SmoothStep(0f, 1f, _chqReceiptT));
                else if (_chqReceiptT > 5.0f)
                {
                    Destroy(_chqReceiptTransform.gameObject);
                    _chqReceiptTransform = null;
                }
            }

            // 5. Passe-documents coulissant + sonnette physique au Guichet
            if (guichetTray != null)
            {
                Vector3 targetTray = _trayRestLocalPos + (IsTrayExtended ? new Vector3(0f, 0f, -0.18f) : Vector3.zero);
                guichetTray.localPosition = Vector3.Lerp(guichetTray.localPosition, targetTray, dt * 8f);
            }
            if (guichetBell != null)
            {
                if (_bellPressTimer > 0f) _bellPressTimer -= dt;
                Vector3 targetBell = _bellRestLocalPos + (_bellPressTimer > 0f ? new Vector3(0f, -0.012f, 0f) : Vector3.zero);
                guichetBell.localPosition = Vector3.Lerp(guichetBell.localPosition, targetBell, dt * 20f);
            }
        }

        // =====================================================================
        // LIBELLES DE SURVOL & DISPATCH DES BOUTONS PHYSIQUES
        // =====================================================================

        public string GetPhysicalButtonLabel(string id, FPSInteractionController fps, bool hasHit, Vector3 hitPt)
        {
            if (id.StartsWith("ATM_Key_"))
            {
                string k = id.Substring("ATM_Key_".Length);
                if (k == "Valider") return "ATM : VALIDER (VERT) [E]";
                if (k == "Corriger") return "ATM : CORRIGER (JAUNE) [E]";
                if (k == "Annuler") return "ATM : ANNULER (ROUGE) [E]";
                return $"ATM : TOUCHE [{k}] [E]";
            }
            if (id.StartsWith("ATM_Btn_"))
            {
                string code = id.Substring("ATM_Btn_".Length);
                return $"ATM [{code}] : {GetAtmSideButtonContextLabel(code)} [E]";
            }
            if (id == "ATM_Lecteur_Carte")
            {
                if (_insertedCard != null && _cardEjectedWaitingPickup)
                    return "RECUPERER CARTE BANCAIRE [E]";
                if (_insertedCard != null)
                    return "CARTE INSEREE DANS LE LECTEUR";
                BankCardItem held = GetHeldCard(fps);
                return held != null ? "INSERER CARTE BANCAIRE [E]" : "LECTEUR CARTE (TENEZ VOTRE CARTE EN MAIN)";
            }
            if (id == "ATM_Ecran_UI")
            {
                return AtmState == AtmOSState.VEILLE
                    ? "ATM — INSEREZ CARTE OU APPUYEZ SUR G1-D4 [E]"
                    : "UTILISEZ LES BOUTONS LATERAUX & PAVE PHYSIQUE";
            }

            // Monnayeur
            if (id == "Monnayeur_Btn_OuvrirTremie") return "MONNAYEUR : OUVRIR TREMIE [E]";
            if (id == "Monnayeur_Btn_Valider") return "MONNAYEUR : VALIDER DEPOT (VERT) [E]";
            if (id == "Monnayeur_Btn_Annuler") return "MONNAYEUR : ANNULER (ROUGE) [E]";
            if (id == "Monnayeur_Tremie")
            {
                if (MonnayeurState != MonnayeurOSState.HOPPER_OPEN)
                    return "TREMIE FERMEE — APPUYEZ SUR OUVRIR TREMIE";
                int cash = CareerProgressionManager.Instance != null ? CareerProgressionManager.Instance.cash : 0;
                return cash > 0 ? $"VERSER {cash} EUR DANS LA TREMIE [E]" : "PORTEFEUILLE VIDE";
            }

            // Borne Cheques
            if (id == "Cheque_Fente_Avaleur")
            {
                BankChequeItem chq = GetHeldCheque(fps);
                if (chq != null) return $"INSERER CHEQUE {chq.amountEur} EUR ({chq.chequeTitle}) [E]";
                return "AVALEUR CHEQUES — TENEZ UN CHEQUE EN MAIN [E]";
            }
            if (id.StartsWith("Cheque_Key_")) return $"BORNE CHEQUE : CHIFFRE [{id.Substring("Cheque_Key_".Length)}] [E]";
            if (id == "Cheque_Btn_Valider") return "BORNE CHEQUE : VALIDER MONTANT (VERT) [E]";
            if (id == "Cheque_Btn_Corriger") return "BORNE CHEQUE : CORRIGER (JAUNE) [E]";

            // Guichet
            if (id == "Guichet_Sonnette") return "SONNER LE CONSEILLER [E]";
            if (id == "Guichet_Passe_Documents") return IsTrayExtended ? "RENTRER PASSE-DOCUMENTS [E]" : "FAIRE COULISSER PASSE-DOCUMENTS [E]";
            if (id == "Guichet_TPE_Key_Valider") return "TPE GUICHET : REMBOURSER 250 EUR (VERT) [E]";
            if (id == "Guichet_TPE_Key_Annuler") return "TPE GUICHET : ANNULER / EDITER CARTE (ROUGE) [E]";
            if (id == "Guichet_Ecran_UI")
            {
                if (!IsAdvisorActive) return "SONNEZ POUR ACTIVER LE GUICHET [E]";
                if (hasHit && TryFindScreenClickButton(_guiScr, hitPt, out ScreenClickButton btn))
                    return $"GUICHET : {btn.Label} [E]";
                return "ECRAN CONSEILLER BANCAIRE [E]";
            }

            return id;
        }

        private string GetAtmSideButtonContextLabel(string code)
        {
            if (AtmState == AtmOSState.VEILLE) return "REVEILLER L'ECRAN";
            if (AtmState == AtmOSState.MAIN_MENU)
            {
                switch (code)
                {
                    case "G1": return "RETRAIT 50 EUR";
                    case "G2": return "RETRAIT 500 EUR";
                    case "G3": return "SOLDE & HISTORIQUE";
                    case "G4": return "VIREMENT EPARGNE";
                    case "D1": return "RETRAIT 100 EUR";
                    case "D2": return "AUTRE MONTANT";
                    case "D3": return "DEPOT ESPECES";
                    case "D4": return "EJECTER CARTE / QUITTER";
                }
            }
            if (code == "D4") return "RETOUR / QUITTER";
            if (AtmState == AtmOSState.SAVINGS_TRANSFER)
            {
                if (code == "G1") return "VERS EPARGNE 100 EUR";
                if (code == "D1") return "VERS COURANT 100 EUR";
            }
            return "SELECTION";
        }

        public bool HandlePhysicalButtonPress(string id, FPSInteractionController player, bool hasHit, Vector3 hitPt, Vector3 soundPos)
        {
            // --- 1. ATM ---
            if (id == "ATM_Lecteur_Carte")
                return HandleAtmCardReaderInteract(player);

            if (id == "ATM_Ecran_UI")
            {
                if (AtmState == AtmOSState.VEILLE) { WakeAtmScreen(); return true; }
                return false;
            }

            if (id.StartsWith("ATM_Key_"))
            {
                HandleAtmKeypad(id.Substring("ATM_Key_".Length), soundPos);
                return true;
            }

            if (id.StartsWith("ATM_Btn_"))
            {
                HandleAtmSideButton(id.Substring("ATM_Btn_".Length), soundPos);
                return true;
            }

            // --- 2. MONNAYEUR ---
            if (id == "Monnayeur_Btn_OuvrirTremie")
            {
                OpenMonnayeurHopper();
                return true;
            }
            if (id == "Monnayeur_Tremie")
            {
                PourCashIntoMonnayeur();
                return true;
            }
            if (id == "Monnayeur_Btn_Valider")
            {
                ValidateMonnayeurDeposit();
                return true;
            }
            if (id == "Monnayeur_Btn_Annuler")
            {
                CancelMonnayeurDeposit();
                return true;
            }

            // --- 3. BORNE CHEQUES ---
            if (id == "Cheque_Fente_Avaleur")
                return TryInsertChequeIntoFeeder(player);

            if (id.StartsWith("Cheque_Key_"))
            {
                HandleChequeDigit(id.Substring("Cheque_Key_".Length), soundPos);
                return true;
            }
            if (id == "Cheque_Btn_Corriger")
            {
                HandleChequeCorrect(soundPos);
                return true;
            }
            if (id == "Cheque_Btn_Valider")
            {
                HandleChequeValidate(soundPos);
                return true;
            }

            // --- 4. GUICHET ---
            if (id == "Guichet_Sonnette")
            {
                RingAdvisorBell();
                return true;
            }
            if (id == "Guichet_Passe_Documents")
            {
                IsTrayExtended = !IsTrayExtended;
                PlaySound(_flapServoClip, guichetTray, 0.7f);
                _guiFeedback = IsTrayExtended ? "Passe-documents ouvert !" : "Passe-documents ferme.";
                _uiDirty = true;
                RefreshAllUI();
                return true;
            }
            if (id == "Guichet_TPE_Key_Valider")
            {
                DoGuichetRepay(250);
                return true;
            }
            if (id == "Guichet_TPE_Key_Annuler")
            {
                PlaySound(_keyBeepClip, guichetTray, 0.7f);
                _guiFeedback = "TPE reinitialise — Pret.";
                _uiDirty = true;
                RefreshAllUI();
                return true;
            }
            if (id == "Guichet_Ecran_UI")
            {
                if (!IsAdvisorActive) { RingAdvisorBell(); return true; }
                if (hasHit && TryClickScreenButton(_guiScr, hitPt)) return true;
                return false;
            }

            return false;
        }

        // =====================================================================
        // LOGIQUE ATM REELLE (CARTE -> PIN 4 CHIFFRES -> MENU 8 BOUTONS -> BILLETS)
        // =====================================================================

        public void WakeAtmScreen()
        {
            _atmAwake = true;
            _atmFeedback = "Bienvenue ! Inserez votre Carte_Bancaire_Joueur [E]";
            PlaySound(_keyBeepClip, atmScreenMesh, 0.7f);
            _uiDirty = true;
            RefreshAllUI();
        }

        public bool HandleAtmCardReaderInteract(FPSInteractionController player)
        {
            // Recuperation de la carte ejectee
            if (_insertedCard != null && _cardEjectedWaitingPickup)
                return _insertedCard.Interact(player, null, "default");

            if (_insertedCard != null)
            {
                PlaySound(_errorBeepClip, atmCardReader, 0.6f);
                return true;
            }

            BankCardItem heldCard = GetHeldCard(player);
            if (heldCard == null)
            {
                _atmAwake = true;
                _atmFeedback = "Tenez votre Carte Bancaire en main (Guichet / Caravane) !";
                PlaySound(_errorBeepClip, atmCardReader, 0.75f);
                _uiDirty = true;
                RefreshAllUI();
                return true;
            }

            // Insere physiquement la carte dans la fente !
            player?.ReleaseIfHolding(heldCard.gameObject);
            InsertCardDirect(heldCard);
            return true;
        }

        public void InsertCardDirect(BankCardItem card)
        {
            if (card == null) return;
            _insertedCard = card;
            _cardEjectedWaitingPickup = false;
            card.isInsertedInAtm = true;
            card.transform.SetParent(transform, true);

            Rigidbody rb = card.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.linearVelocity = Vector3.zero;
            }

            Vector3 outDir = -transform.forward;
            Vector3 slotPos = atmCardReader != null ? atmCardReader.position : transform.position;
            card.transform.position = slotPos + outDir * 0.08f;
            _cardTargetWorldRot = Quaternion.LookRotation(outDir, Vector3.up);
            card.transform.rotation = _cardTargetWorldRot;
            // Carte avalee presque entierement dans la fente
            _cardTargetWorldPos = slotPos - outDir * 0.015f;

            _atmAwake = true;
            _atmPinInput = "";
            AtmState = AtmOSState.PIN_ENTRY;
            _atmFeedback = "Tapez votre code PIN (4 chiffres) sur le pave + VAL (vert)";
            PlaySound(_cardMotorClip, atmCardReader, 0.85f);
            _uiDirty = true;
            RefreshAllUI();
        }

        public bool CanRetrieveEjectedCard(BankCardItem card)
        {
            return card != null && card == _insertedCard && _cardEjectedWaitingPickup;
        }

        public void OnCardRetrievedByPlayer(BankCardItem card)
        {
            if (card != _insertedCard) return;
            _insertedCard = null;
            _cardEjectedWaitingPickup = false;
            AtmState = AtmOSState.VEILLE;
            _atmPinInput = "";
            _atmAmountInput = "";
            _atmFeedback = "Merci de votre visite ! Inserez votre carte [E]";
            _uiDirty = true;
            RefreshAllUI();
        }

        public void EjectCard(string message = "Carte ejectee ! Recuperez votre carte [E]")
        {
            AtmState = AtmOSState.VEILLE;
            _atmPinInput = "";
            _atmAmountInput = "";
            _atmFeedback = message;
            if (_insertedCard != null)
            {
                _cardEjectedWaitingPickup = true;
                Vector3 outDir = -transform.forward;
                Vector3 slotPos = atmCardReader != null ? atmCardReader.position : transform.position;
                _cardTargetWorldPos = slotPos + outDir * 0.075f;
                PlaySound(_cardMotorClip, atmCardReader, 0.85f);
            }
            _uiDirty = true;
            RefreshAllUI();
        }

        private void HandleAtmKeypad(string key, Vector3 soundPos)
        {
            if (AtmState == AtmOSState.VEILLE)
            {
                WakeAtmScreen();
                return;
            }

            if (key == "Annuler")
            {
                PlaySound(_errorBeepClip, atmScreenMesh, 0.7f);
                if (AtmState == AtmOSState.PIN_ENTRY || AtmState == AtmOSState.MAIN_MENU)
                    EjectCard("Operation annulee — Recuperez votre carte [E]");
                else
                {
                    AtmState = AtmOSState.MAIN_MENU;
                    _atmAmountInput = "";
                    _atmFeedback = "Retour au menu principal";
                }
                _uiDirty = true;
                RefreshAllUI();
                return;
            }

            if (key == "Corriger")
            {
                PlaySound(_keyBeepClip, atmScreenMesh, 0.7f);
                if (AtmState == AtmOSState.PIN_ENTRY && _atmPinInput.Length > 0)
                    _atmPinInput = _atmPinInput.Substring(0, _atmPinInput.Length - 1);
                else if ((AtmState == AtmOSState.CUSTOM_AMOUNT || AtmState == AtmOSState.DEPOSIT_CASH) && _atmAmountInput.Length > 0)
                    _atmAmountInput = _atmAmountInput.Substring(0, _atmAmountInput.Length - 1);
                _uiDirty = true;
                RefreshAllUI();
                return;
            }

            if (key == "Valider")
            {
                if (AtmState == AtmOSState.PIN_ENTRY)
                {
                    if (_atmPinInput.Length == 4)
                    {
                        AtmState = AtmOSState.MAIN_MENU;
                        _atmFeedback = "Code PIN accepte ! Choisissez avec G1-G4 / D1-D4";
                        PlaySound(_confirmBeepClip, atmScreenMesh, 0.85f);
                    }
                    else
                    {
                        _atmFeedback = $"Entrez exactement 4 chiffres ({_atmPinInput.Length}/4)";
                        PlaySound(_errorBeepClip, atmScreenMesh, 0.75f);
                    }
                }
                else if (AtmState == AtmOSState.CUSTOM_AMOUNT)
                {
                    if (int.TryParse(_atmAmountInput, out int amt) && amt > 0)
                        ExecuteAtmWithdrawal(amt);
                    else
                    {
                        _atmFeedback = "Saisissez un montant valide > 0 EUR";
                        PlaySound(_errorBeepClip, atmScreenMesh, 0.75f);
                    }
                }
                else if (AtmState == AtmOSState.DEPOSIT_CASH)
                {
                    CareerProgressionManager c = CareerProgressionManager.Instance;
                    int amt = string.IsNullOrEmpty(_atmAmountInput)
                        ? (c != null ? c.cash : 0)
                        : (int.TryParse(_atmAmountInput, out int parsed) ? parsed : 0);
                    if (c != null && amt > 0 && c.DepositToBank(amt))
                    {
                        SaveGameManager.Instance?.SaveGame();
                        AtmState = AtmOSState.MAIN_MENU;
                        _atmAmountInput = "";
                        _atmFeedback = $"DEPOT VALIDE : +{amt} EUR credite !";
                        PlaySound(_confirmBeepClip, atmScreenMesh, 0.85f);
                    }
                    else
                    {
                        _atmFeedback = "Especes insuffisantes en portefeuille";
                        PlaySound(_errorBeepClip, atmScreenMesh, 0.75f);
                    }
                }
                _uiDirty = true;
                RefreshAllUI();
                return;
            }

            // Touche chiffre 0..9
            if (key.Length == 1 && char.IsDigit(key[0]))
            {
                PlaySound(_keyBeepClip, atmScreenMesh, 0.78f);
                if (AtmState == AtmOSState.PIN_ENTRY && _atmPinInput.Length < 4)
                {
                    _atmPinInput += key;
                    _atmFeedback = _atmPinInput.Length == 4 ? "Appuyez sur VAL (touche verte) !" : $"Code PIN : {_atmPinInput.Length}/4 chiffres";
                }
                else if ((AtmState == AtmOSState.CUSTOM_AMOUNT || AtmState == AtmOSState.DEPOSIT_CASH) && _atmAmountInput.Length < 5)
                {
                    _atmAmountInput += key;
                }
                _uiDirty = true;
                RefreshAllUI();
            }
        }

        private void HandleAtmSideButton(string code, Vector3 soundPos)
        {
            PlaySound(_keyBeepClip, atmScreenMesh, 0.75f);
            if (AtmState == AtmOSState.VEILLE)
            {
                WakeAtmScreen();
                return;
            }
            if (AtmState == AtmOSState.PIN_ENTRY)
            {
                if (code == "D4") EjectCard("Session fermee — Recuperez votre carte [E]");
                else _atmFeedback = "Saisissez d'abord votre code PIN (4 chiffres + VAL)";
                _uiDirty = true;
                RefreshAllUI();
                return;
            }

            if (AtmState == AtmOSState.MAIN_MENU)
            {
                switch (code)
                {
                    case "G1": ExecuteAtmWithdrawal(50); return;
                    case "D1": ExecuteAtmWithdrawal(100); return;
                    case "G2": ExecuteAtmWithdrawal(500); return;
                    case "D2":
                        AtmState = AtmOSState.CUSTOM_AMOUNT;
                        _atmAmountInput = "";
                        _atmFeedback = "Tapez le montant souhaite au pave numerique + VAL";
                        break;
                    case "G3":
                        AtmState = AtmOSState.BALANCE_HISTORY;
                        _atmFeedback = "Consultation du solde — D4 pour retour menu";
                        QuestProgressTracker.Instance?.NotifyBankAtmBalanceChecked();
                        break;
                    case "D3":
                        AtmState = AtmOSState.DEPOSIT_CASH;
                        _atmAmountInput = "";
                        _atmFeedback = "Tapez le montant a deposer (ou VAL pour tout deposer)";
                        break;
                    case "G4":
                        AtmState = AtmOSState.SAVINGS_TRANSFER;
                        _atmFeedback = "G1 : -> Epargne 100 EUR  |  D1 : <- Epargne 100 EUR";
                        break;
                    case "D4":
                        EjectCard("Carte ejectee ! Recuperez votre carte [E]");
                        return;
                }
                _uiDirty = true;
                RefreshAllUI();
                return;
            }

            if (AtmState == AtmOSState.SAVINGS_TRANSFER)
            {
                CareerProgressionManager c = CareerProgressionManager.Instance;
                if (code == "G1")
                {
                    if (c != null && c.TransferCheckingToSavings(100))
                    {
                        SaveGameManager.Instance?.SaveGame();
                        _atmFeedback = "Virement +100 EUR vers Epargne valide !";
                        PlaySound(_confirmBeepClip, atmScreenMesh, 0.8f);
                    }
                    else { _atmFeedback = "Solde courant insuffisant (< 100 EUR)"; PlaySound(_errorBeepClip, atmScreenMesh, 0.7f); }
                }
                else if (code == "D1")
                {
                    if (c != null && c.TransferSavingsToChecking(100))
                    {
                        SaveGameManager.Instance?.SaveGame();
                        _atmFeedback = "Virement +100 EUR vers Compte Courant valide !";
                        PlaySound(_confirmBeepClip, atmScreenMesh, 0.8f);
                    }
                    else { _atmFeedback = "Solde epargne insuffisant (< 100 EUR)"; PlaySound(_errorBeepClip, atmScreenMesh, 0.7f); }
                }
                else if (code == "D4")
                {
                    AtmState = AtmOSState.MAIN_MENU;
                    _atmFeedback = "Menu principal";
                }
                _uiDirty = true;
                RefreshAllUI();
                return;
            }

            // Sous-ecrans : D4 ramene toujours au menu principal
            if (code == "D4")
            {
                AtmState = AtmOSState.MAIN_MENU;
                _atmAmountInput = "";
                _atmFeedback = "Menu principal";
                _uiDirty = true;
                RefreshAllUI();
            }
        }

        private void ExecuteAtmWithdrawal(int amount)
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            if (c == null || amount <= 0 || !c.TrySpendBank(amount))
            {
                _atmFeedback = $"SOLDE BANCAIRE INSUFFISANT (Demande : {amount} EUR)";
                PlaySound(_errorBeepClip, atmScreenMesh, 0.8f);
                _uiDirty = true;
                RefreshAllUI();
                return;
            }

            c.RecordBankTransaction($"-{amount} EUR Retrait DAB");
            SaveGameManager.Instance?.SaveGame();
            DispensedCashCount++;

            // Ouvre le clapet motorise + sort une liasse physique recuperable (qui creditera le cash au clic E!)
            _atmFlapOpenTimer = 3.0f;
            if (_activeCashBundle != null)
            {
                // Si une ancienne liasse n'a pas ete ramassee, on la credite proprement avant la nouvelle
                c.AddCash(_activeCashBundle.amountEur);
                Destroy(_activeCashBundle.gameObject);
                _activeCashBundle = null;
            }

            Vector3 outDir = -transform.forward;
            Vector3 flapPos = atmCashFlap != null ? atmCashFlap.position : transform.position;
            _cashStartPos = flapPos - Vector3.up * 0.045f - outDir * 0.03f;
            _cashEndPos = flapPos - Vector3.up * 0.045f + outDir * 0.13f;
            _activeCashBundle = BankCashBundleItem.SpawnCashBundle(_cashStartPos, Quaternion.LookRotation(outDir, Vector3.up), amount);
            _cashSlideT = 0f;

            PlaySound(_cashDispenseClip, atmCashFlap, 0.92f);

            // Ejecte la carte bancaire apres la distribution des billets !
            EjectCard($"RETRAIT {amount} EUR OK — Prenez vos billets & votre carte [E] !");
        }

        public void OnCashBundleCollected(BankCashBundleItem bundle)
        {
            if (bundle == _activeCashBundle) _activeCashBundle = null;
            _atmFeedback = $"Billets recuperes (+{bundle.amountEur} EUR en especes) !";
            _uiDirty = true;
            RefreshAllUI();
        }

        // =====================================================================
        // LOGIQUE MONNAYEUR (OUVRIR TREMIE -> DEPOSER -> COMPTAGE -> VALIDER/ANNULER)
        // =====================================================================

        public void OpenMonnayeurHopper()
        {
            if (MonnayeurState == MonnayeurOSState.COUNTING) return;
            MonnayeurState = MonnayeurOSState.HOPPER_OPEN;
            _monFeedback = "Tremie ouverte ! Visez la tremie inox [E] pour verser vos especes";
            PlaySound(_flapServoClip, monnayeurFlap, 0.85f);
            _uiDirty = true;
            RefreshAllUI();
        }

        public void PourCashIntoMonnayeur()
        {
            if (MonnayeurState != MonnayeurOSState.HOPPER_OPEN)
            {
                _monFeedback = "Appuyez d'abord sur le bouton physique OUVRIR TREMIE !";
                PlaySound(_errorBeepClip, monnayeurScreenMesh, 0.75f);
                _uiDirty = true;
                RefreshAllUI();
                return;
            }
            CareerProgressionManager c = CareerProgressionManager.Instance;
            if (c == null || c.cash <= 0)
            {
                _monFeedback = "Votre portefeuille especes est vide !";
                PlaySound(_errorBeepClip, monnayeurScreenMesh, 0.75f);
                _uiDirty = true;
                RefreshAllUI();
                return;
            }

            _monPendingCash += c.cash;
            c.TrySpendCash(c.cash);
            _monCountElapsed = 0f;
            MonnayeurState = MonnayeurOSState.COUNTING;
            _monFeedback = "TRI & COMPTAGE DES PIECES EN COURS...";
            PlaySound(_coinSortClip, monnayeurHopper, 0.95f);
            _uiDirty = true;
            RefreshAllUI();
        }

        public void ValidateMonnayeurDeposit()
        {
            if (MonnayeurState == MonnayeurOSState.READY_VALIDATE && _monPendingCash > 0)
            {
                int amt = _monPendingCash;
                _monPendingCash = 0;
                CareerProgressionManager c = CareerProgressionManager.Instance;
                if (c != null)
                {
                    c.bankBalance += amt;
                    c.RecordBankTransaction($"+{amt} EUR Depot Monnayeur");
                    SaveGameManager.Instance?.SaveGame();
                    c.RefreshDiegeticDisplays();
                }
                MonnayeurState = MonnayeurOSState.IDLE;
                _monFeedback = $"CREDITE : +{amt} EUR sur votre compte bancaire !";
                PlaySound(_confirmBeepClip, monnayeurScreenMesh, 0.9f);
            }
            else
            {
                _monFeedback = "Ouvrez la tremie puis versez des especes avant de valider";
                PlaySound(_errorBeepClip, monnayeurScreenMesh, 0.7f);
            }
            _uiDirty = true;
            RefreshAllUI();
        }

        public void CancelMonnayeurDeposit()
        {
            if (_monPendingCash > 0)
            {
                CareerProgressionManager.Instance?.AddCash(_monPendingCash);
                _monFeedback = $"ANNULE : {_monPendingCash} EUR rendus dans le bac !";
                _monPendingCash = 0;
            }
            else
            {
                _monFeedback = "Operation annulee — Tremie fermee";
            }
            MonnayeurState = MonnayeurOSState.IDLE;
            PlaySound(_flapServoClip, monnayeurFlap, 0.8f);
            _uiDirty = true;
            RefreshAllUI();
        }

        // =====================================================================
        // LOGIQUE BORNE CHEQUES (AVALEUR -> SAISIE MONTANT AU PAVE -> VALIDER -> RECU)
        // =====================================================================

        public bool TryInsertChequeIntoFeeder(FPSInteractionController player)
        {
            if (ChequeState == ChequeOSState.ENTER_AMOUNT)
            {
                _chequeFeedback = "Tapez d'abord le montant du cheque deja insere + VAL !";
                PlaySound(_errorBeepClip, chequeSlot, 0.7f);
                _uiDirty = true;
                RefreshAllUI();
                return true;
            }

            BankChequeItem held = GetHeldCheque(player);
            if (held == null || held.isCashed)
            {
                _chequeFeedback = "Tenez un cheque physique en main [E] puis inserez-le ici";
                PlaySound(_errorBeepClip, chequeSlot, 0.7f);
                _uiDirty = true;
                RefreshAllUI();
                return true;
            }

            player?.ReleaseIfHolding(held.gameObject);
            InsertChequeDirect(held);
            return true;
        }

        public void InsertChequeDirect(BankChequeItem cheque)
        {
            if (cheque == null || cheque.isCashed) return;
            cheque.isCashed = true;
            Rigidbody rb = cheque.GetComponent<Rigidbody>();
            if (rb != null) { rb.isKinematic = true; rb.linearVelocity = Vector3.zero; }
            Collider col = cheque.GetComponent<Collider>();
            if (col != null) col.enabled = false;

            Vector3 outDir = -transform.right;
            Vector3 slotPos = chequeSlot != null ? chequeSlot.position : transform.position;
            _chqStartPos = slotPos + outDir * 0.14f;
            _chqEndPos = slotPos - outDir * 0.08f;
            cheque.transform.position = _chqStartPos;
            cheque.transform.rotation = Quaternion.LookRotation(outDir, Vector3.up);
            _swallowingCheque = cheque;
            _chqSwallowT = 0f;

            _pendingChequeRealAmount = cheque.amountEur;
            _pendingChequeIssuer = cheque.issuerName;
            _pendingChequeTitle = cheque.chequeTitle;
            _chequeAmountInput = "";
            ChequeState = ChequeOSState.ENTER_AMOUNT;
            _chequeFeedback = $"Cheque avale ({_pendingChequeRealAmount} EUR) — Tapez le montant + VAL !";
            PlaySound(_cardMotorClip, chequeSlot, 0.85f);
            _uiDirty = true;
            RefreshAllUI();
        }

        private void HandleChequeDigit(string digit, Vector3 soundPos)
        {
            PlaySound(_keyBeepClip, chequeScreenMesh, 0.75f);
            if (ChequeState != ChequeOSState.ENTER_AMOUNT)
            {
                _chequeFeedback = "Inserez d'abord un cheque physique dans la fente verte [E]";
                _uiDirty = true;
                RefreshAllUI();
                return;
            }
            if (_chequeAmountInput.Length < 5)
                _chequeAmountInput += digit;
            _uiDirty = true;
            RefreshAllUI();
        }

        private void HandleChequeCorrect(Vector3 soundPos)
        {
            PlaySound(_keyBeepClip, chequeScreenMesh, 0.75f);
            if (_chequeAmountInput.Length > 0)
                _chequeAmountInput = _chequeAmountInput.Substring(0, _chequeAmountInput.Length - 1);
            _uiDirty = true;
            RefreshAllUI();
        }

        private void HandleChequeValidate(Vector3 soundPos)
        {
            if (ChequeState != ChequeOSState.ENTER_AMOUNT)
            {
                _chequeFeedback = "Aucun cheque insere dans l'avaleur";
                PlaySound(_errorBeepClip, chequeScreenMesh, 0.7f);
                _uiDirty = true;
                RefreshAllUI();
                return;
            }

            if (!int.TryParse(_chequeAmountInput, out int typed) || typed != _pendingChequeRealAmount)
            {
                _chequeFeedback = $"MONTANT INCORRECT ! Saisissez exactement {_pendingChequeRealAmount} EUR + VAL";
                PlaySound(_errorBeepClip, chequeScreenMesh, 0.8f);
                _uiDirty = true;
                RefreshAllUI();
                return;
            }

            CareerProgressionManager.Instance?.CreditBankFromCheque(_pendingChequeRealAmount, _pendingChequeIssuer);
            SaveGameManager.Instance?.SaveGame();
            CashedChequeCount++;
            ChequeState = ChequeOSState.VALIDATED;
            _chequeFeedback = $"ENCAISSE : +{_pendingChequeRealAmount} EUR ({_pendingChequeTitle}) — Recu imprime !";
            SpawnChequeReceipt();
            PlaySound(_confirmBeepClip, chequeScreenMesh, 0.9f);
            _uiDirty = true;
            RefreshAllUI();
        }

        private void SpawnChequeReceipt()
        {
            if (chequeScreenMesh == null) return;
            if (_chqReceiptTransform != null) Destroy(_chqReceiptTransform.gameObject);
            GameObject rec = GameObject.CreatePrimitive(PrimitiveType.Cube);
            rec.name = "Recu_Cheque_Imprime";
            Collider c = rec.GetComponent<Collider>();
            if (c != null) Destroy(c);
            rec.transform.localScale = new Vector3(0.09f, 0.13f, 0.004f);

            Vector3 outDir = -transform.right;
            rec.transform.rotation = Quaternion.LookRotation(-outDir, Vector3.up);
            _chqReceiptStart = chequeScreenMesh.position + outDir * 0.01f + transform.forward * 0.36f;
            _chqReceiptEnd = _chqReceiptStart + outDir * 0.09f - Vector3.up * 0.05f;
            rec.transform.position = _chqReceiptStart;
            _chqReceiptTransform = rec.transform;
            _chqReceiptT = 0f;
        }

        // =====================================================================
        // LOGIQUE GUICHET CONSEILLER (SONNETTE, PRETS PRO, RELEVE, TPE)
        // =====================================================================

        public void RingAdvisorBell()
        {
            _bellPressTimer = 0.22f;
            IsAdvisorActive = true;
            _guiFeedback = "Conseiller present — Prets Pro, Remboursements & Releve actifs !";
            PlaySound(_bellDingClip, guichetBell, 0.95f);
            _uiDirty = true;
            RefreshAllUI();
        }

        public void DoGuichetLoan(int amount)
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            if (c != null && c.TakeLoan(amount, creditToBank: true))
            {
                SaveGameManager.Instance?.SaveGame();
                _guiFeedback = $"PRET PRO ACCORDE : +{amount} EUR credite sur compte bancaire !";
                PlaySound(_confirmBeepClip, guichetScreenMesh, 0.85f);
            }
            else
            {
                _guiFeedback = $"PLAFOND ATTEINT (Max {CareerProgressionManager.MaxProfessionalLoanDebt} EUR)";
                PlaySound(_errorBeepClip, guichetScreenMesh, 0.75f);
            }
            _uiDirty = true;
            RefreshAllUI();
        }

        public void DoGuichetRepay(int amount)
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            int amt = amount < 0 && c != null ? c.loanDebt : amount;
            if (c != null && amt > 0 && c.RepayLoan(amt))
            {
                SaveGameManager.Instance?.SaveGame();
                _guiFeedback = $"REMBOURSEMENT OK — Dette restante : {c.loanDebt} EUR";
                PlaySound(_confirmBeepClip, guichetScreenMesh, 0.85f);
            }
            else
            {
                _guiFeedback = c != null && c.loanDebt == 0 ? "Aucune dette en cours" : "Fonds insuffisants";
                PlaySound(_errorBeepClip, guichetScreenMesh, 0.75f);
            }
            _uiDirty = true;
            RefreshAllUI();
        }

        public void SetGuichetTab(int tab)
        {
            GuichetTab = tab;
            if (_guiLoansPanel != null) _guiLoansPanel.SetActive(tab == 0);
            if (_guiLedgerPanel != null) _guiLedgerPanel.SetActive(tab == 1);
            PlaySound(_keyBeepClip, guichetScreenMesh, 0.65f);
            _uiDirty = true;
            RefreshAllUI();
        }

        // =====================================================================
        // CONSTRUCTION DES 4 ECRANS WORLD SPACE CANVAS (ZERO isReadable!)
        // =====================================================================

        private MachineScreen CreateMachineCanvas(Transform quad, string name, float canvasW, float canvasH, Color bgCol, Vector3 outwardWorld)
        {
            if (quad == null) return null;
            MeshFilter mf = quad.GetComponent<MeshFilter>();
            if (mf == null || mf.sharedMesh == null) return null;

            Bounds lb = mf.sharedMesh.bounds;
            Vector3 worldCenter = quad.TransformPoint(lb.center);
            Vector3 outN = outwardWorld.normalized;
            Vector3 s = Vector3.Scale(lb.size, quad.lossyScale);
            float quadH = Mathf.Max(0.22f, Mathf.Abs(s.y));
            float quadW = Mathf.Max(0.32f, Mathf.Max(Mathf.Abs(s.x), Mathf.Abs(s.z)));

            GameObject go = new GameObject(name);
            go.transform.SetParent(transform, true);
            go.transform.position = worldCenter + outN * 0.008f;
            go.transform.rotation = Quaternion.LookRotation(-outN, Vector3.up);
            go.transform.localScale = new Vector3(quadW / canvasW, quadH / canvasH, 0.001f);

            Canvas cv = go.AddComponent<Canvas>();
            cv.renderMode = RenderMode.WorldSpace;
            go.AddComponent<GraphicRaycaster>();
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(canvasW, canvasH);
            go.AddComponent<Image>().color = bgCol;

            return new MachineScreen { Root = go, Anchor = quad };
        }

        private void BuildAtmUI()
        {
            // 640x420 -> 1 pixel = 1 mm sur l'ecran 0.64m x 0.42m : alignement MILLIMETRIQUE avec ATM_Btn_G1..D4 !
            _atmScr = CreateMachineCanvas(atmScreenMesh, "Canvas_ATM_OS", 640f, 420f, new Color(0.04f, 0.10f, 0.20f, 1f), -transform.forward);
            if (_atmScr == null) return;
            Transform root = _atmScr.Root.transform;

            CreatePanel(root, "TopBar", new Vector2(0, 184), new Vector2(640, 52), new Color(0.08f, 0.24f, 0.48f, 1f));
            _atmTitleText = CreateLabel(root, "Title", "BANQUE DU VILLAGE — DAB 24/7", new Vector2(0, 184), new Vector2(610, 42), 21, FontStyle.Bold, new Color(0.98f, 0.86f, 0.42f));
            _atmSubHeaderText = CreateLabel(root, "Sub", "", new Vector2(0, 146), new Vector2(620, 24), 15, FontStyle.Bold, new Color(0.75f, 0.88f, 1.0f));

            // 1. Ecran Veille
            _atmIdlePanel = CreatePanel(root, "IdlePanel", new Vector2(0, -10), new Vector2(600, 260), new Color(0.06f, 0.14f, 0.26f, 0.92f));
            _atmIdleText = CreateLabel(_atmIdlePanel.transform, "IdleTxt", "", Vector2.zero, new Vector2(560, 220), 22, FontStyle.Bold, Color.white);

            // 2. Ecran Code PIN
            _atmPinPanel = CreatePanel(root, "PinPanel", new Vector2(0, -10), new Vector2(580, 250), new Color(0.07f, 0.15f, 0.28f, 0.96f));
            CreateLabel(_atmPinPanel.transform, "PinTitle", "IDENTIFICATION — CODE PIN", new Vector2(0, 82), new Vector2(540, 40), 22, FontStyle.Bold, new Color(0.98f, 0.86f, 0.42f));
            CreatePanel(_atmPinPanel.transform, "DotsBg", new Vector2(0, 14), new Vector2(360, 68), new Color(0.03f, 0.07f, 0.14f, 1f));
            _atmPinDotsText = CreateLabel(_atmPinPanel.transform, "Dots", "_  _  _  _", new Vector2(0, 14), new Vector2(340, 56), 34, FontStyle.Bold, new Color(0.32f, 0.96f, 0.56f));
            _atmPinHintText = CreateLabel(_atmPinPanel.transform, "Hint", "Tapez 4 chiffres sur le pave metallique\npuis appuyez sur VAL (touche verte)", new Vector2(0, -68), new Vector2(520, 62), 17, FontStyle.Normal, new Color(0.82f, 0.90f, 1.0f));

            // 3. Menu Principal aligne exactement sur les 8 boutons physiques G1..G4 et D1..D4 !
            // Hauteurs Y exactes correspondant aux boutons physiques : +102, +24, -54, -132 !
            _atmMenuPanel = new GameObject("MenuPanel");
            _atmMenuPanel.transform.SetParent(root, false);
            RectTransform mpRt = _atmMenuPanel.AddComponent<RectTransform>();
            mpRt.sizeDelta = new Vector2(640, 420);
            float[] rowYs = { 102f, 24f, -54f, -132f };
            for (int i = 0; i < 4; i++)
            {
                GameObject lp = CreatePanel(_atmMenuPanel.transform, $"RowG{i + 1}", new Vector2(-164f, rowYs[i]), new Vector2(296f, 56f), new Color(0.11f, 0.30f, 0.56f, 1f));
                _atmLeftRows[i] = CreateLabel(lp.transform, "T", "", Vector2.zero, new Vector2(276f, 48f), 17, FontStyle.Bold, Color.white, TextAnchor.MiddleLeft);

                Color rCol = i == 3 ? new Color(0.64f, 0.18f, 0.16f, 1f) : new Color(0.11f, 0.30f, 0.56f, 1f);
                GameObject rp = CreatePanel(_atmMenuPanel.transform, $"RowD{i + 1}", new Vector2( 164f, rowYs[i]), new Vector2(296f, 56f), rCol);
                _atmRightRows[i] = CreateLabel(rp.transform, "T", "", Vector2.zero, new Vector2(276f, 48f), 17, FontStyle.Bold, Color.white, TextAnchor.MiddleRight);
            }

            // 4. Saisie Montant (Autre montant / Depot)
            _atmInputPanel = CreatePanel(root, "InputPanel", new Vector2(0, -10), new Vector2(580, 250), new Color(0.07f, 0.15f, 0.28f, 0.96f));
            _atmInputPromptText = CreateLabel(_atmInputPanel.transform, "Prompt", "", new Vector2(0, 76), new Vector2(540, 52), 20, FontStyle.Bold, new Color(0.98f, 0.86f, 0.42f));
            CreatePanel(_atmInputPanel.transform, "ValBg", new Vector2(0, 6), new Vector2(360, 68), new Color(0.03f, 0.07f, 0.14f, 1f));
            _atmInputValueText = CreateLabel(_atmInputPanel.transform, "Val", "0 EUR", new Vector2(0, 6), new Vector2(340, 56), 32, FontStyle.Bold, new Color(0.32f, 0.96f, 0.56f));
            CreateLabel(_atmInputPanel.transform, "SubHint", "Pave numerique 0-9 | COR = Effacer | VAL = Confirmer | D4 = Retour", new Vector2(0, -76), new Vector2(540, 48), 15, FontStyle.Normal, new Color(0.80f, 0.88f, 0.98f));

            // 5. Solde & Historique
            _atmHistoryPanel = CreatePanel(root, "HistoryPanel", new Vector2(0, -10), new Vector2(600, 250), new Color(0.06f, 0.13f, 0.24f, 0.96f));
            _atmHistoryText = CreateLabel(_atmHistoryPanel.transform, "HistTxt", "", Vector2.zero, new Vector2(566, 224), 16, FontStyle.Normal, Color.white, TextAnchor.UpperLeft);

            CreatePanel(root, "Footer", new Vector2(0, -190), new Vector2(640, 40), new Color(0.02f, 0.06f, 0.12f, 1f));
            _atmFooterText = CreateLabel(root, "FootTxt", _atmFeedback, new Vector2(0, -190), new Vector2(620, 34), 15, FontStyle.Bold, new Color(0.45f, 0.95f, 0.62f));
        }

        private void BuildMonnayeurUI()
        {
            _monScr = CreateMachineCanvas(monnayeurScreenMesh, "Canvas_Monnayeur_OS", 620f, 380f, new Color(0.05f, 0.12f, 0.18f, 1f), -transform.right);
            if (_monScr == null) return;
            Transform root = _monScr.Root.transform;

            CreatePanel(root, "Top", new Vector2(0, 162), new Vector2(620, 56), new Color(0.09f, 0.34f, 0.44f, 1f));
            CreateLabel(root, "Title", "MONNAYEUR AUTOMATIQUE", new Vector2(0, 162), new Vector2(580, 44), 22, FontStyle.Bold, Color.white);

            _monStateText = CreateLabel(root, "State", "", new Vector2(0, 102), new Vector2(580, 38), 19, FontStyle.Bold, new Color(0.98f, 0.86f, 0.42f));
            CreatePanel(root, "CntBg", new Vector2(0, 26), new Vector2(540, 88), new Color(0.03f, 0.08f, 0.13f, 1f));
            _monCounterText = CreateLabel(root, "Cnt", "0 EUR", new Vector2(0, 26), new Vector2(510, 74), 34, FontStyle.Bold, new Color(0.32f, 0.96f, 0.56f));
            _monInfoText = CreateLabel(root, "Info", "", new Vector2(0, -56), new Vector2(580, 54), 17, FontStyle.Normal, new Color(0.84f, 0.92f, 1.0f));

            // Legende visuelle au-dessus des 3 boutons physiques dessous
            CreatePanel(root, "LegL", new Vector2(-196, -116), new Vector2(180, 38), new Color(0.76f, 0.58f, 0.10f, 1f));
            CreateLabel(root, "LegLT", "▼ OUVRIR TREMIE", new Vector2(-196, -116), new Vector2(174, 34), 15, FontStyle.Bold, Color.white);
            CreatePanel(root, "LegC", new Vector2(0, -116), new Vector2(180, 38), new Color(0.14f, 0.58f, 0.28f, 1f));
            CreateLabel(root, "LegCT", "▼ VALIDER DEPOT", new Vector2(0, -116), new Vector2(174, 34), 15, FontStyle.Bold, Color.white);
            CreatePanel(root, "LegR", new Vector2(196, -116), new Vector2(180, 38), new Color(0.74f, 0.18f, 0.16f, 1f));
            CreateLabel(root, "LegRT", "▼ ANNULER", new Vector2(196, -116), new Vector2(174, 34), 15, FontStyle.Bold, Color.white);

            CreatePanel(root, "Foot", new Vector2(0, -168), new Vector2(620, 44), new Color(0.03f, 0.07f, 0.11f, 1f));
            _monFooterText = CreateLabel(root, "FootTxt", _monFeedback, new Vector2(0, -168), new Vector2(600, 38), 15, FontStyle.Bold, new Color(0.72f, 0.94f, 1.0f));
        }

        private void BuildChequeUI()
        {
            _chqScr = CreateMachineCanvas(chequeScreenMesh, "Canvas_BorneCheque_OS", 580f, 380f, new Color(0.07f, 0.10f, 0.16f, 1f), -transform.right);
            if (_chqScr == null) return;
            Transform root = _chqScr.Root.transform;

            CreatePanel(root, "Top", new Vector2(0, 162), new Vector2(580, 56), new Color(0.14f, 0.28f, 0.48f, 1f));
            CreateLabel(root, "Title", "BORNE VERSEMENT DE CHEQUES", new Vector2(0, 162), new Vector2(550, 44), 21, FontStyle.Bold, new Color(0.98f, 0.88f, 0.46f));

            _chqStateText = CreateLabel(root, "State", "", new Vector2(0, 96), new Vector2(540, 46), 18, FontStyle.Bold, Color.white);
            CreatePanel(root, "AmtBg", new Vector2(0, 18), new Vector2(460, 82), new Color(0.03f, 0.06f, 0.11f, 1f));
            _chqInputText = CreateLabel(root, "Amt", "EN ATTENTE", new Vector2(0, 18), new Vector2(440, 68), 32, FontStyle.Bold, new Color(0.32f, 0.96f, 0.56f));
            _chqHintText = CreateLabel(root, "Hint", "", new Vector2(0, -74), new Vector2(540, 74), 16, FontStyle.Normal, new Color(0.84f, 0.90f, 0.98f));

            CreatePanel(root, "Foot", new Vector2(0, -168), new Vector2(580, 44), new Color(0.03f, 0.05f, 0.10f, 1f));
            _chqFooterText = CreateLabel(root, "FootTxt", _chequeFeedback, new Vector2(0, -168), new Vector2(560, 38), 15, FontStyle.Bold, new Color(0.46f, 0.95f, 0.64f));
        }

        private void BuildGuichetUI()
        {
            _guiScr = CreateMachineCanvas(guichetScreenMesh, "Canvas_Guichet_OS", 660f, 400f, new Color(0.06f, 0.09f, 0.15f, 1f), -transform.forward);
            if (_guiScr == null) return;
            Transform root = _guiScr.Root.transform;

            CreatePanel(root, "TopBar", new Vector2(0, 174), new Vector2(660, 52), new Color(0.12f, 0.22f, 0.38f, 1f));
            _guiHeaderText = CreateLabel(root, "Title", "GUICHET CONSEILLER", new Vector2(0, 174), new Vector2(630, 42), 20, FontStyle.Bold, new Color(0.98f, 0.86f, 0.42f));

            _guiTabLoansImg = CreateScreenBtn(_guiScr, root, "Tab_Loans", "PRETS PRO (CNC / MAISONS)", new Vector2(-162, 120), new Vector2(310, 44), new Color(0.14f, 0.48f, 0.82f), () => SetGuichetTab(0));
            _guiTabLedgerImg = CreateScreenBtn(_guiScr, root, "Tab_Ledger", "RELEVE COMPLET", new Vector2(162, 120), new Vector2(310, 44), new Color(0.18f, 0.24f, 0.34f), () => SetGuichetTab(1));

            _guiLoansPanel = new GameObject("LoansPanel");
            _guiLoansPanel.transform.SetParent(root, false);
            RectTransform lpRt = _guiLoansPanel.AddComponent<RectTransform>();
            lpRt.sizeDelta = new Vector2(640, 240);
            lpRt.anchoredPosition = new Vector2(0, -16);
            CreatePanel(_guiLoansPanel.transform, "SumBg", new Vector2(0, 74), new Vector2(620, 54), new Color(0.10f, 0.16f, 0.26f, 1f));
            _guiLoanSummaryText = CreateLabel(_guiLoansPanel.transform, "SumTxt", "", new Vector2(0, 74), new Vector2(600, 46), 17, FontStyle.Bold, Color.white);

            CreateScreenBtn(_guiScr, _guiLoansPanel.transform, "Btn_L500",  "PRET +500 EUR",  new Vector2(-206, 6), new Vector2(196, 62), new Color(0.78f, 0.56f, 0.14f), () => DoGuichetLoan(500));
            CreateScreenBtn(_guiScr, _guiLoansPanel.transform, "Btn_L1500", "PRET +1500 EUR", new Vector2(   0, 6), new Vector2(196, 62), new Color(0.78f, 0.56f, 0.14f), () => DoGuichetLoan(1500));
            CreateScreenBtn(_guiScr, _guiLoansPanel.transform, "Btn_L3000", "PRET +3000 EUR", new Vector2( 206, 6), new Vector2(196, 62), new Color(0.78f, 0.56f, 0.14f), () => DoGuichetLoan(3000));

            CreateScreenBtn(_guiScr, _guiLoansPanel.transform, "Btn_R250",  "REMB. 250 EUR",  new Vector2(-206, -68), new Vector2(196, 62), new Color(0.14f, 0.58f, 0.34f), () => DoGuichetRepay(250));
            CreateScreenBtn(_guiScr, _guiLoansPanel.transform, "Btn_R1000", "REMB. 1000 EUR", new Vector2(   0, -68), new Vector2(196, 62), new Color(0.14f, 0.58f, 0.34f), () => DoGuichetRepay(1000));
            CreateScreenBtn(_guiScr, _guiLoansPanel.transform, "Btn_RAll",  "SOLDER DETTE",   new Vector2( 206, -68), new Vector2(196, 62), new Color(0.12f, 0.66f, 0.40f), () => DoGuichetRepay(-1));

            _guiLedgerPanel = new GameObject("LedgerPanel");
            _guiLedgerPanel.transform.SetParent(root, false);
            RectTransform lgRt = _guiLedgerPanel.AddComponent<RectTransform>();
            lgRt.sizeDelta = new Vector2(640, 240);
            lgRt.anchoredPosition = new Vector2(0, -16);
            CreatePanel(_guiLedgerPanel.transform, "LgBg", new Vector2(0, 0), new Vector2(620, 214), new Color(0.09f, 0.14f, 0.22f, 1f));
            _guiLedgerText = CreateLabel(_guiLedgerPanel.transform, "LgTxt", "", new Vector2(0, 0), new Vector2(594, 198), 16, FontStyle.Normal, new Color(0.90f, 0.95f, 1.0f), TextAnchor.UpperLeft);
            _guiLedgerPanel.SetActive(false);

            CreatePanel(root, "Foot", new Vector2(0, -176), new Vector2(660, 46), new Color(0.03f, 0.06f, 0.11f, 1f));
            _guiFooterText = CreateLabel(root, "Stat", _guiFeedback, new Vector2(0, -176), new Vector2(636, 40), 16, FontStyle.Bold, new Color(0.45f, 0.94f, 0.62f));
        }

        private void RefreshAllUI()
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            int cash = c != null ? c.cash : 0;
            int bank = c != null ? c.bankBalance : 0;
            int sav = c != null ? c.savingsBalance : 0;
            int debt = c != null ? c.loanDebt : 0;

            // --- 1. ATM UI ---
            if (_atmScr != null)
            {
                if (_atmSubHeaderText != null)
                    _atmSubHeaderText.text = AtmState == AtmOSState.VEILLE
                        ? "DISTRIBUTEUR AUTOMATIQUE — SERVICE 24H/24"
                        : $"COURANT : {bank} EUR  |  EPARGNE : {sav} EUR  |  ESPECES : {cash} EUR";

                bool isIdle = AtmState == AtmOSState.VEILLE;
                bool isPin = AtmState == AtmOSState.PIN_ENTRY;
                bool isMenu = AtmState == AtmOSState.MAIN_MENU || AtmState == AtmOSState.SAVINGS_TRANSFER;
                bool isInput = AtmState == AtmOSState.CUSTOM_AMOUNT || AtmState == AtmOSState.DEPOSIT_CASH;
                bool isHist = AtmState == AtmOSState.BALANCE_HISTORY;

                if (_atmIdlePanel != null) _atmIdlePanel.SetActive(isIdle);
                if (_atmPinPanel != null) _atmPinPanel.SetActive(isPin);
                if (_atmMenuPanel != null) _atmMenuPanel.SetActive(isMenu);
                if (_atmInputPanel != null) _atmInputPanel.SetActive(isInput);
                if (_atmHistoryPanel != null) _atmHistoryPanel.SetActive(isHist);

                if (isIdle && _atmIdleText != null)
                {
                    _atmIdleText.text = _cardEjectedWaitingPickup
                        ? "CARTE EJECTEE !\n\nRecuperez votre carte dans le lecteur [E]\net vos billets dans la trappe !"
                        : (_atmAwake
                            ? "BIENVENUE A LA BANQUE DU VILLAGE\n\nInserez votre Carte Bancaire [E]\ndans le lecteur a droite (LED verte)"
                            : "BIENVENUE\n\nInserez votre carte bancaire [E]\n(ou appuyez sur un bouton lateral)");
                }
                if (isPin && _atmPinDotsText != null)
                {
                    StringBuilder dots = new StringBuilder();
                    for (int i = 0; i < 4; i++)
                    {
                        if (i > 0) dots.Append("   ");
                        dots.Append(i < _atmPinInput.Length ? "*" : "_");
                    }
                    _atmPinDotsText.text = dots.ToString();
                }
                if (isMenu)
                {
                    if (AtmState == AtmOSState.MAIN_MENU)
                    {
                        _atmLeftRows[0].text  = "◄  G1  RETRAIT 50 EUR";
                        _atmLeftRows[1].text  = "◄  G2  RETRAIT 500 EUR";
                        _atmLeftRows[2].text  = "◄  G3  SOLDE & HISTORIQUE";
                        _atmLeftRows[3].text  = "◄  G4  VIREMENT EPARGNE";
                        _atmRightRows[0].text = "RETRAIT 100 EUR  D1  ►";
                        _atmRightRows[1].text = "AUTRE MONTANT  D2  ►";
                        _atmRightRows[2].text = "DEPOT ESPECES  D3  ►";
                        _atmRightRows[3].text = "EJECTER CARTE  D4  ►";
                    }
                    else
                    {
                        _atmLeftRows[0].text  = "◄  G1  VERS EPARGNE 100 EUR";
                        _atmLeftRows[1].text  = $"   COURANT : {bank} EUR";
                        _atmLeftRows[2].text  = $"   EPARGNE : {sav} EUR";
                        _atmLeftRows[3].text  = "";
                        _atmRightRows[0].text = "VERS COURANT 100 EUR  D1  ►";
                        _atmRightRows[1].text = "";
                        _atmRightRows[2].text = "";
                        _atmRightRows[3].text = "RETOUR MENU  D4  ►";
                    }
                }
                if (isInput)
                {
                    _atmInputPromptText.text = AtmState == AtmOSState.CUSTOM_AMOUNT
                        ? "RETRAIT — AUTRE MONTANT"
                        : $"DEPOT ESPECES (Portefeuille : {cash} EUR)";
                    _atmInputValueText.text = string.IsNullOrEmpty(_atmAmountInput)
                        ? (AtmState == AtmOSState.DEPOSIT_CASH ? $"TOUT ({cash} EUR)" : "0 EUR")
                        : $"{_atmAmountInput} EUR";
                }
                if (isHist && _atmHistoryText != null && c != null)
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine($"COURANT : {bank} EUR  |  EPARGNE : {sav} EUR  |  PRET : {debt} EUR");
                    sb.AppendLine("----------------------------------------------------");
                    int max = Mathf.Min(7, c.bankTransactionHistory.Count);
                    for (int i = 0; i < max; i++) sb.AppendLine("• " + c.bankTransactionHistory[i]);
                    sb.AppendLine("\n[D4] Retour au menu principal");
                    _atmHistoryText.text = sb.ToString();
                }
                if (_atmFooterText != null) _atmFooterText.text = _atmFeedback;
            }

            // --- 2. MONNAYEUR UI ---
            if (_monScr != null)
            {
                if (_monStateText != null)
                {
                    _monStateText.text = MonnayeurState switch
                    {
                        MonnayeurOSState.IDLE => "PRET — OUVREZ LA TREMIE",
                        MonnayeurOSState.HOPPER_OPEN => "TREMIE OUVERTE — VERSEZ VOS ESPECES [E]",
                        MonnayeurOSState.COUNTING => "TRI & COMPTAGE EN COURS...",
                        _ => "COMPTAGE TERMINE — APPUYEZ SUR VALIDER !"
                    };
                }
                if (_monCounterText != null)
                {
                    if (MonnayeurState == MonnayeurOSState.COUNTING)
                    {
                        int shown = Mathf.RoundToInt(_monPendingCash * Mathf.Clamp01(_monCountElapsed / MonCountDuration));
                        _monCounterText.text = $"+{shown} / {_monPendingCash} EUR";
                    }
                    else if (_monPendingCash > 0)
                        _monCounterText.text = $"{_monPendingCash} EUR A CREDITER";
                    else
                        _monCounterText.text = $"PORTEFEUILLE : {cash} EUR";
                }
                if (_monInfoText != null)
                    _monInfoText.text = $"Compte bancaire actuel : {bank} EUR";
                if (_monFooterText != null)
                    _monFooterText.text = _monFeedback;
            }

            // --- 3. BORNE CHEQUES UI ---
            if (_chqScr != null)
            {
                if (_chqStateText != null)
                {
                    _chqStateText.text = ChequeState switch
                    {
                        ChequeOSState.WAIT_CHEQUE => $"EN ATTENTE D'UN CHEQUE (Compte : {bank} EUR)",
                        ChequeOSState.ENTER_AMOUNT => $"CHEQUE DETECTE : {_pendingChequeTitle} ({_pendingChequeRealAmount} EUR)",
                        _ => $"CHEQUE ENCAISSE ! Total cheques : {CashedChequeCount}"
                    };
                }
                if (_chqInputText != null)
                {
                    _chqInputText.text = ChequeState == ChequeOSState.ENTER_AMOUNT
                        ? (string.IsNullOrEmpty(_chequeAmountInput) ? "TAPEZ MONTANT..." : $"{_chequeAmountInput} EUR")
                        : (ChequeState == ChequeOSState.VALIDATED ? $"+{_pendingChequeRealAmount} EUR VALIDE" : "INSEREZ CHEQUE [E]");
                }
                if (_chqHintText != null)
                {
                    _chqHintText.text = ChequeState == ChequeOSState.ENTER_AMOUNT
                        ? "Utilisez le pave numerique physique (0-9)\nJaune = CORRIGER  |  Vert = VALIDER"
                        : "1. Prenez un cheque physique en main [E]\n2. Inserez-le dans la fente avaleuse lumineuse [E]";
                }
                if (_chqFooterText != null) _chqFooterText.text = _chequeFeedback;
            }

            // --- 4. GUICHET UI ---
            if (_guiScr != null)
            {
                if (_guiHeaderText != null)
                    _guiHeaderText.text = IsAdvisorActive
                        ? "CONSEILLER BANCAIRE ACTIF — BANQUE DU VILLAGE"
                        : "GUICHET EN VEILLE — APPUYEZ SUR LA SONNETTE [E]";
                if (_guiTabLoansImg != null)
                    _guiTabLoansImg.color = GuichetTab == 0 ? new Color(0.14f, 0.50f, 0.84f) : new Color(0.18f, 0.24f, 0.34f);
                if (_guiTabLedgerImg != null)
                    _guiTabLedgerImg.color = GuichetTab == 1 ? new Color(0.14f, 0.50f, 0.84f) : new Color(0.18f, 0.24f, 0.34f);
                if (_guiLoanSummaryText != null)
                    _guiLoanSummaryText.text = $"DETTE : {debt} / {CareerProgressionManager.MaxProfessionalLoanDebt} EUR  |  BANQUE : {bank} EUR";
                if (_guiLedgerText != null && c != null)
                {
                    StringBuilder sb = new StringBuilder();
                    sb.AppendLine($"COURANT : {bank} EUR  |  EPARGNE : {sav} EUR  |  DETTE : {debt} EUR");
                    sb.AppendLine("------------------------------------------------------");
                    int max = Mathf.Min(7, c.bankTransactionHistory.Count);
                    for (int i = 0; i < max; i++) sb.AppendLine("• " + c.bankTransactionHistory[i]);
                    _guiLedgerText.text = sb.ToString();
                }
                if (_guiFooterText != null) _guiFooterText.text = _guiFeedback;
            }
        }

        // =====================================================================
        // HELPERS RAYCAST, UI & AUDIO PROCEDURAL
        // =====================================================================

        private bool TryFindScreenClickButton(MachineScreen scr, Vector3 hitPt, out ScreenClickButton matched)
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

        private bool TryClickScreenButton(MachineScreen scr, Vector3 hitPt)
        {
            if (TryFindScreenClickButton(scr, hitPt, out ScreenClickButton btn))
            {
                btn.OnClick?.Invoke();
                return true;
            }
            return false;
        }

        private static BankCardItem GetHeldCard(FPSInteractionController fps)
        {
            if (fps == null || fps.HeldObject == null) return null;
            return fps.HeldObject.GetComponentInParent<BankCardItem>();
        }

        private static BankChequeItem GetHeldCheque(FPSInteractionController fps)
        {
            if (fps == null || fps.HeldObject == null) return null;
            return fps.HeldObject.GetComponentInParent<BankChequeItem>();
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

        private Image CreateScreenBtn(MachineScreen scr, Transform parent, string name, string label, Vector2 pos, Vector2 size, Color col, Action onClick)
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
            CreateLabel(go.transform, "Lbl", label, Vector2.zero, size - new Vector2(8f, 6f), 17, FontStyle.Bold, Color.white);
            scr.Buttons.Add(new ScreenClickButton { Rect = rt, Label = label, OnClick = onClick });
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

        private void PlaySound(AudioClip clip, Transform anchor, float vol)
        {
            if (clip != null)
                AudioSource.PlayClipAtPoint(clip, anchor != null ? anchor.position : transform.position, vol);
        }

        private static void EnsureAudioClips()
        {
            if (_keyBeepClip != null) return;
            const int sr = 22050;

            _keyBeepClip     = MakeTone("BankKeyBeep",     sr, 0.065f, 1380f, 52f, 0.36f);
            _confirmBeepClip = MakeTone("BankConfirmBeep", sr, 0.16f,  1760f, 20f, 0.42f);
            _errorBeepClip   = MakeTone("BankErrorBeep",   sr, 0.24f,   240f, 10f, 0.40f);
            _flapServoClip   = MakeTone("BankFlapServo",   sr, 0.28f,   310f,  8f, 0.24f);

            // Moteur lecteur carte / avaleur cheque
            {
                int n = (int)(sr * 0.42f);
                float[] d = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    d[i] = Mathf.Sin(Mathf.PI * t / 0.42f) * 0.24f * Mathf.Sin(2f * Mathf.PI * (360f + 220f * t) * t);
                }
                _cardMotorClip = AudioClip.Create("BankCardMotor", n, 1, sr, false);
                _cardMotorClip.SetData(d, 0);
            }
            // Distribution billets ATM
            {
                int n = (int)(sr * 0.72f);
                float[] d = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    float env = Mathf.Sin(Mathf.PI * t / 0.72f);
                    float pulse = 0.5f + 0.5f * Mathf.Sin(2f * Mathf.PI * 28f * t);
                    d[i] = env * pulse * 0.30f * (Mathf.Sin(2f * Mathf.PI * 220f * t) + 0.45f * Mathf.Sin(2f * Mathf.PI * 660f * t));
                }
                _cashDispenseClip = AudioClip.Create("BankCashDispense2", n, 1, sr, false);
                _cashDispenseClip.SetData(d, 0);
            }
            // Tri de pieces metalliques Monnayeur
            {
                int n = (int)(sr * 1.40f);
                float[] d = new float[n];
                System.Random rng = new System.Random(101);
                for (int c = 0; c < 18; c++)
                {
                    int start = (int)((c / 18f) * n * 0.88f);
                    float f1 = 2700f + (float)rng.NextDouble() * 1900f;
                    int len = Mathf.Min((int)(sr * 0.08f), n - start);
                    for (int k = 0; k < len; k++)
                    {
                        float t = k / (float)sr;
                        float e = Mathf.Exp(-t * 36f) * 0.34f;
                        d[start + k] = Mathf.Clamp(d[start + k] + e * (Mathf.Sin(2f * Mathf.PI * f1 * t) + 0.5f * Mathf.Sin(2f * Mathf.PI * f1 * 1.41f * t)), -0.9f, 0.9f);
                    }
                }
                _coinSortClip = AudioClip.Create("BankCoinSort2", n, 1, sr, false);
                _coinSortClip.SetData(d, 0);
            }
            // Clochette laiton Guichet
            {
                int n = (int)(sr * 0.82f);
                float[] d = new float[n];
                for (int i = 0; i < n; i++)
                {
                    float t = i / (float)sr;
                    float env = Mathf.Exp(-t * 5.2f);
                    d[i] = env * (0.55f * Mathf.Sin(2f * Mathf.PI * 1980f * t) + 0.28f * Mathf.Sin(2f * Mathf.PI * 3960f * t));
                }
                _bellDingClip = AudioClip.Create("BankBellDing2", n, 1, sr, false);
                _bellDingClip.SetData(d, 0);
            }
        }

        private static AudioClip MakeTone(string name, int sr, float dur, float freq, float decay, float amp)
        {
            int n = (int)(sr * dur);
            float[] d = new float[n];
            for (int i = 0; i < n; i++)
            {
                float t = i / (float)sr;
                d[i] = Mathf.Exp(-t * decay) * amp * Mathf.Sin(2f * Mathf.PI * freq * t);
            }
            AudioClip clip = AudioClip.Create(name, n, 1, sr, false);
            clip.SetData(d, 0);
            return clip;
        }
    }
}

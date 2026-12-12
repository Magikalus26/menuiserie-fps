using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    public enum TraficIgnitionState
    {
        Off = 0,
        Acc = 1,
        EngineRunning = 2
    }

    /// <summary>
    /// Controleur complet du Renault Trafic 2026 (style Fortnite PBR) :
    /// - 6 ouvrants individuels animes (conducteur, passager, coulissante, arriere G/D 90/165 deg, capot moteur).
    /// - Sequence d'allumage realiste par carte mains-libres (Carte_Demarrage_Trafic -> Trafic_Lecteur_Carte -> ACC -> Trafic_Bouton_StartStop).
    /// - Vue cockpit FPS avec regard libre (Souris / Fleches / Tactile), interaction E / clic sur l'ecran OS et organes du tableau de bord.
    /// - Conduite fluide (ZQSD/WASD, Manette DualSense, iPhone 16e), volant, levier de vitesse, frein a main, 4 roues et combine numerique animes.
    /// - Soute arrimee pour le transport de bois et meubles.
    /// </summary>
    public class TraficVehicleController : MonoBehaviour
    {
        public static TraficVehicleController ActiveVehicle { get; private set; }

        [Header("Ouvrants 3D (charnieres & rails)")]
        public Transform doorDriver;    // Trafic_Porte_Conducteur
        public Transform doorPassenger; // Trafic_Porte_Passager
        public Transform doorSliding;   // Trafic_Porte_Laterale_Coulissante
        public Transform doorRearLeft;  // Trafic_Porte_Arriere_G
        public Transform doorRearRight; // Trafic_Porte_Arriere_D
        public Transform hood;          // Trafic_Capot_Moteur

        [Header("Organes Habitacle & Roues")]
        public Transform steeringWheel;  // Trafic_Volant
        public Transform cardReader;     // Trafic_Lecteur_Carte
        public Renderer cardReaderLed;   // Trafic_Lecteur_LED
        public Transform startStopBtn;   // Trafic_Bouton_StartStop
        public Renderer startStopLed;    // Trafic_StartStop_LED
        public Transform gearLever;      // Trafic_Levier_Vitesse
        public Transform handbrakeLever; // Trafic_Frein_Main
        public Transform clusterPanel;   // Trafic_Compteur_Cluster
        public Renderer ambientLedStrip; // Trafic_LED_Ambiance
        public Transform wheelFL;        // Roue_AVG
        public Transform wheelFR;        // Roue_AVD
        public Transform wheelRL;        // Roue_ARG
        public Transform wheelRR;        // Roue_ARD

        [Header("Ancrages & OS Embarque")]
        public Transform driverEyePoint;
        public Transform cockpitCameraAnchor;
        public Transform thirdPersonCameraAnchor;
        public Transform exitPoint;
        public Transform cargoBayOrigin;
        public TraficInfotainmentOS infotainmentOS;
        public TraficEmbeddedOS embeddedOS;
        public TraficScreenRaycastInput screenInput;
        public TextMesh vanStatusText;

        [Header("Parametres de conduite")]
        public int purchasePrice = 600;
        [SerializeField] private float maxForwardSpeed = 15.0f;
        [SerializeField] private float maxReverseSpeed = 5.5f;
        [SerializeField] private float acceleration = 11.5f;
        [SerializeField] private float braking = 19.0f;
        [SerializeField] private float steerSpeed = 62f;

        // Etats publics
        public TraficIgnitionState IgnitionState { get; private set; } = TraficIgnitionState.Off;
        public bool IsCardInserted => _insertedKeyCard != null;
        public bool IsEngineRunning => IgnitionState == TraficIgnitionState.EngineRunning;
        public bool IsPlayerSeated { get; private set; }
        public bool IsDriving => IsPlayerSeated;
        public bool IsThirdPersonView { get; private set; }
        public float CurrentSpeedKmh => Mathf.Abs(_currentSpeed) * 3.6f;
        public string CurrentGearLabel => !IsEngineRunning ? "P" : (_currentSpeed < -0.25f ? "R" : (_currentSpeed > 0.25f ? "D" : "N"));
        public float FuelBatteryLevel { get; private set; } = 0.88f;
        public float OdometerKm { get; private set; } = 12.4f;
        public int SecuredCargoCount => _securedCargo.Count;
        public string CockpitStatusHint { get; private set; } = "";

        // Etats individuels des 6 ouvrants
        public bool IsDriverDoorOpen { get; private set; }
        public bool IsPassengerDoorOpen { get; private set; }
        public bool IsSlidingDoorOpen { get; private set; }
        public int RearLeftDoorStage { get; private set; }  // 0=Ferme, 1=90 deg, 2=165 deg
        public int RearRightDoorStage { get; private set; } // 0=Ferme, 1=90 deg, 2=165 deg
        public bool IsHoodOpen { get; private set; }

        // Entrees tactiles iPhone 16e
        public float TouchThrottle { get; set; }
        public float TouchSteer { get; set; }
        private Vector2 _pendingTouchCockpitLook;

        // Etats internes
        private FPSInteractionController _driver;
        private Camera _mainCamera;
        private Transform _savedCameraParent;
        private TraficKeyCardItem _insertedKeyCard;
        private float _currentSpeed;
        private float _currentSteerAngle;
        private float _cockpitYaw;
        private float _cockpitPitch;
        private float _startButtonPressTimer;
        private float _clusterRefreshTimer;
        private string _clusterWarningText = "";
        private float _clusterWarningTimer;

        // Poses de repos pour animations fluides
        private Quaternion _driverDoorClosedRot, _passDoorClosedRot, _rearLClosedRot, _rearRClosedRot, _hoodClosedRot;
        private Vector3 _slidingDoorClosedPos, _startBtnRestPos;
        private Quaternion _steeringBaseRot, _gearBaseRot, _handbrakeBaseRot, _wheelFLBaseRot, _wheelFRBaseRot;
        private float _driverDoorLerp, _passDoorLerp, _slidingDoorLerp, _rearLAngle, _rearRAngle, _hoodLerp;

        private AudioSource _engineAudio;
        private readonly List<GameObject> _securedCargo = new List<GameObject>();

        // Cluster numerique World Space sur Trafic_Compteur_Cluster
        private Canvas _clusterCanvas;
        private Text _clusterSpeedText;
        private Text _clusterGearText;
        private Text _clusterStateText;
        private Image _clusterFuelFill;
        private Image _clusterBg;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private void Awake()
        {
            if (doorDriver == null) doorDriver = FindDeepChild(transform, "Trafic_Porte_Conducteur");
            if (doorPassenger == null) doorPassenger = FindDeepChild(transform, "Trafic_Porte_Passager");
            if (doorSliding == null) doorSliding = FindDeepChild(transform, "Trafic_Porte_Laterale_Coulissante");
            if (doorRearLeft == null) doorRearLeft = FindDeepChild(transform, "Trafic_Porte_Arriere_G");
            if (doorRearRight == null) doorRearRight = FindDeepChild(transform, "Trafic_Porte_Arriere_D");
            if (hood == null) hood = FindDeepChild(transform, "Trafic_Capot_Moteur");

            if (steeringWheel == null) steeringWheel = FindDeepChild(transform, "Trafic_Volant");
            if (cardReader == null) cardReader = FindDeepChild(transform, "Trafic_Lecteur_Carte");
            if (cardReaderLed == null)
            {
                Transform ledT = FindDeepChild(transform, "Trafic_Lecteur_LED");
                if (ledT != null) cardReaderLed = ledT.GetComponent<Renderer>();
            }
            if (startStopBtn == null) startStopBtn = FindDeepChild(transform, "Trafic_Bouton_StartStop");
            if (startStopLed == null)
            {
                Transform ssT = FindDeepChild(transform, "Trafic_StartStop_LED");
                if (ssT != null) startStopLed = ssT.GetComponent<Renderer>();
            }
            if (driverEyePoint == null) driverEyePoint = FindDeepChild(transform, "DriverEyePoint");
            if (driverEyePoint == null) driverEyePoint = cockpitCameraAnchor;
            if (gearLever == null) gearLever = FindDeepChild(transform, "Trafic_Levier_Vitesse");
            if (handbrakeLever == null) handbrakeLever = FindDeepChild(transform, "Trafic_Frein_Main");
            if (clusterPanel == null) clusterPanel = FindDeepChild(transform, "Trafic_Compteur_Cluster");
            if (ambientLedStrip == null)
            {
                Transform ambT = FindDeepChild(transform, "Trafic_LED_Ambiance");
                if (ambT != null) ambientLedStrip = ambT.GetComponent<Renderer>();
            }

            if (wheelFL == null) wheelFL = FindDeepChild(transform, "Roue_AVG");
            if (wheelFR == null) wheelFR = FindDeepChild(transform, "Roue_AVD");
            if (wheelRL == null) wheelRL = FindDeepChild(transform, "Roue_ARG");
            if (wheelRR == null) wheelRR = FindDeepChild(transform, "Roue_ARD");

            if (doorDriver != null) _driverDoorClosedRot = doorDriver.localRotation;
            if (doorPassenger != null) _passDoorClosedRot = doorPassenger.localRotation;
            if (doorSliding != null) _slidingDoorClosedPos = doorSliding.localPosition;
            if (doorRearLeft != null) _rearLClosedRot = doorRearLeft.localRotation;
            if (doorRearRight != null) _rearRClosedRot = doorRearRight.localRotation;
            if (hood != null) _hoodClosedRot = hood.localRotation;

            if (steeringWheel != null) _steeringBaseRot = steeringWheel.localRotation;
            if (startStopBtn != null) _startBtnRestPos = startStopBtn.localPosition;
            if (gearLever != null) _gearBaseRot = gearLever.localRotation;
            if (handbrakeLever != null) _handbrakeBaseRot = handbrakeLever.localRotation;
            if (wheelFL != null) _wheelFLBaseRot = wheelFL.localRotation;
            if (wheelFR != null) _wheelFRBaseRot = wheelFR.localRotation;

            if (infotainmentOS == null)
                infotainmentOS = GetComponent<TraficInfotainmentOS>();
            if (embeddedOS == null)
                embeddedOS = GetComponent<TraficEmbeddedOS>();
            if (screenInput == null)
                screenInput = GetComponentInChildren<TraficScreenRaycastInput>(true);

            _engineAudio = gameObject.AddComponent<AudioSource>();
            _engineAudio.spatialBlend = 0.85f;
            _engineAudio.loop = true;
            _engineAudio.volume = 0.28f;
            _engineAudio.playOnAwake = false;

            BuildDigitalClusterCanvas();
            UpdateDiegeticIgnitionLeds();
        }

        private void Start()
        {
            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged += RefreshVanLabel;
            RefreshVanLabel();
        }

        private void OnDestroy()
        {
            if (ActiveVehicle == this) ActiveVehicle = null;
            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged -= RefreshVanLabel;
        }

        public void AddTouchCockpitLookDelta(Vector2 delta)
        {
            _pendingTouchCockpitLook += delta;
        }

        public string GetPartActionLabel(string partId)
        {
            switch (partId)
            {
                case "door_driver":
                    if (IsPlayerSeated) return "DESCENDRE DU VEHICULE (E / A)";
                    return IsDriverDoorOpen ? "FERMER PORTE CONDUCTEUR (E)" : "OUVRIR PORTE CONDUCTEUR (E)";
                case "door_passenger": return IsPassengerDoorOpen ? "FERMER PORTE PASSAGER (E)" : "OUVRIR PORTE PASSAGER (E)";
                case "door_sliding": return IsSlidingDoorOpen ? "FERMER PORTE LATERALE (E)" : "OUVRIR PORTE LATERALE (E)";
                case "door_rear_left":
                    return RearLeftDoorStage == 0 ? "OUVRIR PORTE AR. GAUCHE 90° (E)"
                         : (RearLeftDoorStage == 1 ? "OUVRIR PORTE AR. GAUCHE 155° (E)" : "FERMER PORTE AR. GAUCHE (E)");
                case "door_rear_right":
                    return RearRightDoorStage == 0 ? "OUVRIR PORTE AR. DROITE 90° (E)"
                         : (RearRightDoorStage == 1 ? "OUVRIR PORTE AR. DROITE 155° (E)" : "FERMER PORTE AR. DROITE (E)");
                case "hood": return IsHoodOpen ? "FERMER CAPOT MOTEUR (E)" : "OUVRIR CAPOT MOTEUR (E)";
                case "seat_driver": return IsPlayerSeated ? "DESCENDRE (A)" : "S'ASSEOIR AU VOLANT (E)";
                case "card_reader":
                    if (IsCardInserted) return "EJECTER CARTE TRAFIC (E)";
                    FPSInteractionController fps = _driver != null ? _driver : FindAnyObjectByType<FPSInteractionController>();
                    return (fps != null && fps.HeldKeyCard != null) ? "INSERER CARTE DEMARRAGE (E)" : "LECTEUR CARTE (PRENDRE CARTE)";
                case "start_stop":
                    if (IsEngineRunning) return "COUPER MOTEUR (E)";
                    return IsCardInserted ? "DEMARRER MOTEUR START/STOP (E)" : "START/STOP (INSERER CARTE)";
                case "cargo":
                    FPSInteractionController p = FindAnyObjectByType<FPSInteractionController>();
                    if (p != null && p.HeldObject != null) return $"CHARGER SOUTE ({_securedCargo.Count}/8)";
                    return _securedCargo.Count > 0 ? $"DECHARGER SOUTE ({_securedCargo.Count})" : "SOUTE VIDE";
                default: return "RENAULT TRAFIC 2026";
            }
        }

        public bool InteractWithPart(FPSInteractionController player, string partId)
        {
            if (player == null) player = _driver != null ? _driver : FindAnyObjectByType<FPSInteractionController>();

            switch (partId)
            {
                case "door_driver":
                    if (IsPlayerSeated)
                    {
                        IsDriverDoorOpen = true;
                        ExitVehicle();
                        return true;
                    }
                    IsDriverDoorOpen = !IsDriverDoorOpen;
                    PlayDoorSound(doorDriver != null ? doorDriver.position : transform.position);
                    return true;

                case "door_passenger":
                    IsPassengerDoorOpen = !IsPassengerDoorOpen;
                    PlayDoorSound(doorPassenger != null ? doorPassenger.position : transform.position);
                    return true;

                case "door_sliding":
                    IsSlidingDoorOpen = !IsSlidingDoorOpen;
                    PlayDoorSound(doorSliding != null ? doorSliding.position : transform.position);
                    return true;

                case "door_rear_left":
                    RearLeftDoorStage = (RearLeftDoorStage + 1) % 3;
                    PlayDoorSound(doorRearLeft != null ? doorRearLeft.position : transform.position);
                    return true;

                case "door_rear_right":
                    RearRightDoorStage = (RearRightDoorStage + 1) % 3;
                    PlayDoorSound(doorRearRight != null ? doorRearRight.position : transform.position);
                    return true;

                case "hood":
                    IsHoodOpen = !IsHoodOpen;
                    PlayDoorSound(hood != null ? hood.position : transform.position);
                    return true;

                case "seat_driver":
                    if (IsPlayerSeated) ExitVehicle();
                    else EnterCockpit(player);
                    return true;

                case "card_reader":
                    return HandleCardReaderInteraction(player);

                case "start_stop":
                    return HandleStartStopPress();

                case "cargo":
                    if (RearLeftDoorStage == 0 && RearRightDoorStage == 0)
                    {
                        RearLeftDoorStage = 1;
                        RearRightDoorStage = 1;
                    }
                    if (player != null && player.HeldObject != null)
                        return LoadHeldItemIntoCargo(player);
                    if (_securedCargo.Count > 0)
                        return UnloadLastCargoItem();
                    return true;
            }
            return false;
        }

        private bool HandleCardReaderInteraction(FPSInteractionController player)
        {
            if (player == null) return false;

            // Ejection de la carte dans la main du joueur
            if (IsCardInserted)
            {
                if (player.HasAnythingInHand)
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.45f);
                    return false;
                }

                TraficKeyCardItem card = _insertedKeyCard;
                _insertedKeyCard = null;
                StopEngineImmediate();
                IgnitionState = TraficIgnitionState.Off;
                UpdateDiegeticIgnitionLeds();
                infotainmentOS?.SetAccPower(false);
                embeddedOS?.SetAccPower(false);
                player.TakeKeyCardDirectly(card);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, cardReader != null ? cardReader.position : transform.position, 0.7f);
                RefreshVanLabel();
                return true;
            }

            // Insertion de la carte tenue en main dans la fente Trafic_Lecteur_Carte
            if (player.HeldKeyCard != null)
            {
                TraficKeyCardItem card = player.ReleaseKeyCardForSlot();
                if (card == null) return false;
                _insertedKeyCard = card;
                card.InsertIntoSlot(cardReader != null ? cardReader : transform);

                IgnitionState = TraficIgnitionState.Acc;
                UpdateDiegeticIgnitionLeds();
                infotainmentOS?.SetAccPower(true);
                embeddedOS?.SetAccPower(true);

                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CardInsertClip, cardReader != null ? cardReader.position : transform.position, 0.85f);
                RefreshVanLabel();
                return true;
            }

            // Aucune carte en main
            _clusterWarningText = "INSERER CARTE";
            _clusterWarningTimer = 2.0f;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, cardReader != null ? cardReader.position : transform.position, 0.55f);
            return false;
        }

        public bool HandleStartStopPress()
        {
            _startButtonPressTimer = 0.20f;
            Vector3 btnPos = startStopBtn != null ? startStopBtn.position : transform.position;

            if (!IsCardInserted)
            {
                _clusterWarningText = "CARTE REQUISE";
                _clusterWarningTimer = 2.2f;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, btnPos, 0.65f);
                return false;
            }

            if (IgnitionState == TraficIgnitionState.Acc)
            {
                IgnitionState = TraficIgnitionState.EngineRunning;
                QuestProgressTracker.Instance?.NotifyTraficEngineStarted();
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.EngineStarterClip, btnPos, 0.85f);
                if (_engineAudio != null)
                {
                    _engineAudio.clip = WorkshopAudioSynthesizer.EngineIdleLoopClip;
                    _engineAudio.pitch = 0.92f;
                    _engineAudio.Play();
                }
                RefreshVanLabel();
                return true;
            }

            if (IgnitionState == TraficIgnitionState.EngineRunning)
            {
                StopEngineImmediate();
                IgnitionState = TraficIgnitionState.Acc;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, btnPos, 0.75f);
                RefreshVanLabel();
                return true;
            }

            return false;
        }

        private void StopEngineImmediate()
        {
            _currentSpeed = 0f;
            if (_engineAudio != null && _engineAudio.isPlaying)
                _engineAudio.Stop();
        }

        public void EnterCockpit(FPSInteractionController player)
        {
            if (IsPlayerSeated || player == null) return;

            if (player.HeldObject != null) player.ReleaseHeldObject();

            _driver = player;
            _mainCamera = player.playerCamera != null ? player.playerCamera : Camera.main;
            _savedCameraParent = _mainCamera != null ? _mainCamera.transform.parent : null;

            player.SetGameplayEnabled(false);
            CharacterController cc = player.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;

            IsPlayerSeated = true;
            ActiveVehicle = this;
            _cockpitYaw = 0f;
            _cockpitPitch = 6f;
            TouchThrottle = 0f;
            TouchSteer = 0f;
            _pendingTouchCockpitLook = Vector2.zero;

            // Ferme automatiquement la porte conducteur si ouverte apres montee
            if (IsDriverDoorOpen)
            {
                IsDriverDoorOpen = false;
                PlayDoorSound(doorDriver != null ? doorDriver.position : transform.position);
            }

            ApplyCameraView();

            if (!player.TouchModeActive)
            {
                Cursor.lockState = CursorLockMode.Locked;
                Cursor.visible = false;
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.7f);
        }

        public void ExitVehicle()
        {
            if (!IsPlayerSeated) return;

            IsPlayerSeated = false;
            if (ActiveVehicle == this) ActiveVehicle = null;
            _currentSpeed = 0f;
            TouchThrottle = 0f;
            TouchSteer = 0f;

            if (_driver != null)
            {
                Vector3 outPos = exitPoint != null
                    ? exitPoint.position
                    : transform.position - transform.right * 1.75f + Vector3.up * 0.95f;
                _driver.transform.position = outPos;

                CharacterController cc = _driver.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = true;

                if (_mainCamera != null && _savedCameraParent != null)
                {
                    _mainCamera.transform.SetParent(_savedCameraParent, false);
                    _mainCamera.transform.localPosition = Vector3.zero;
                    _mainCamera.transform.localRotation = Quaternion.identity;
                }

                _driver.SetGameplayEnabled(true);
                _driver = null;
            }

            PlayDoorSound(doorDriver != null ? doorDriver.position : transform.position);
        }

        public void ToggleCameraView()
        {
            IsThirdPersonView = !IsThirdPersonView;
            if (IsPlayerSeated) ApplyCameraView();
        }

        private void ApplyCameraView()
        {
            if (_mainCamera == null) return;
            Transform eye = driverEyePoint != null ? driverEyePoint : cockpitCameraAnchor;
            Transform anchor = IsThirdPersonView && thirdPersonCameraAnchor != null
                ? thirdPersonCameraAnchor
                : eye;
            if (anchor == null) return;

            _mainCamera.transform.SetParent(anchor, false);
            _mainCamera.transform.localPosition = Vector3.zero;
            _mainCamera.transform.localRotation = IsThirdPersonView ? Quaternion.identity : Quaternion.Euler(_cockpitPitch, _cockpitYaw, 0f);
        }

        public bool LoadHeldItemIntoCargo(FPSInteractionController player)
        {
            if (player == null || player.HeldObject == null || _securedCargo.Count >= 8) return false;
            GameObject item = player.HeldObject;
            player.ReleaseHeldObject();

            Rigidbody rb = item.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            int idx = _securedCargo.Count;
            Transform bay = cargoBayOrigin != null ? cargoBayOrigin : transform;
            item.transform.SetParent(bay, false);
            item.transform.localPosition = new Vector3((idx % 2 == 0 ? -0.34f : 0.34f), 0.14f + (idx / 2) * 0.24f, -0.55f + (idx % 3) * 0.45f);
            item.transform.localRotation = Quaternion.identity;
            _securedCargo.Add(item);

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, bay.position, 0.7f);
            RefreshVanLabel();
            return true;
        }

        public bool UnloadLastCargoItem()
        {
            if (_securedCargo.Count == 0) return false;
            int last = _securedCargo.Count - 1;
            GameObject item = _securedCargo[last];
            _securedCargo.RemoveAt(last);
            if (item == null) return false;

            item.transform.SetParent(null, true);
            item.transform.position = transform.position - transform.forward * 2.95f + Vector3.up * 0.75f;
            Rigidbody rb = item.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = false;
                rb.useGravity = true;
                rb.linearVelocity = Vector3.zero;
            }
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, item.transform.position, 0.7f);
            RefreshVanLabel();
            return true;
        }

        public void SetAmbientLedColor(Color accent)
        {
            if (ambientLedStrip == null) return;
            MaterialPropertyBlock mpb = new MaterialPropertyBlock();
            ambientLedStrip.GetPropertyBlock(mpb);
            mpb.SetColor(BaseColorId, accent);
            mpb.SetColor(EmissionColorId, accent * 1.45f);
            ambientLedStrip.SetPropertyBlock(mpb);
        }

        /// <summary>
        /// Voyants LED diegetiques ultra clairs (zero HUD flottant) :
        /// - Sans carte : Trafic_Lecteur_Carte clignote doucement en ORANGE, Start/Stop eteint.
        /// - Carte inseree (ACC) : Lecteur VERT FIXE, bouton Start/Stop clignote en VERT VIF.
        /// - Moteur demarre : Lecteur & Start/Stop VERT FIXE.
        /// </summary>
        private void UpdateDiegeticIgnitionLeds()
        {
            float pulse = 0.35f + 0.65f * (0.5f + 0.5f * Mathf.Sin(Time.time * 5.5f));

            if (cardReaderLed != null)
            {
                Color c;
                float em;
                if (IgnitionState == TraficIgnitionState.Off)
                {
                    c = new Color(1.0f, 0.46f, 0.04f); // Orange clignotant doux
                    em = 1.6f * pulse;
                }
                else
                {
                    c = new Color(0.10f, 0.96f, 0.34f); // Vert fixe
                    em = 1.9f;
                }
                MaterialPropertyBlock mpb = new MaterialPropertyBlock();
                cardReaderLed.GetPropertyBlock(mpb);
                mpb.SetColor(BaseColorId, c);
                mpb.SetColor(EmissionColorId, c * em);
                cardReaderLed.SetPropertyBlock(mpb);
            }

            if (startStopLed != null)
            {
                Color c;
                float em;
                if (IgnitionState == TraficIgnitionState.Off)
                {
                    c = new Color(0.22f, 0.24f, 0.26f);
                    em = 0.05f;
                }
                else if (IgnitionState == TraficIgnitionState.Acc)
                {
                    c = new Color(0.12f, 0.98f, 0.36f); // Vert clignotant vif pret a demarrer !
                    em = 2.2f * pulse;
                }
                else
                {
                    c = new Color(0.10f, 0.92f, 0.34f); // Vert fixe moteur en marche
                    em = 1.6f;
                }
                MaterialPropertyBlock mpb = new MaterialPropertyBlock();
                startStopLed.GetPropertyBlock(mpb);
                mpb.SetColor(BaseColorId, c);
                mpb.SetColor(EmissionColorId, c * em);
                startStopLed.SetPropertyBlock(mpb);
            }
        }

        private void Update()
        {
            AnimateAllDoorsAndControls(Time.deltaTime);
            UpdateDiegeticIgnitionLeds();
            UpdateDigitalClusterThrottled(Time.deltaTime);

            if (!IsPlayerSeated) return;

            // Quitter le vehicule (A / F / DualSense Carre ou Rond) ou changer camera (C / DualSense Triangle)
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (FPSInteractionController.IsCloseOrDropKeyPressed() || kb.fKey.wasPressedThisFrame)
                {
                    ExitVehicle();
                    return;
                }
                if (kb.cKey.wasPressedThisFrame)
                    ToggleCameraView();
            }
            if (Gamepad.current != null)
            {
                if (Gamepad.current.buttonWest.wasPressedThisFrame || Gamepad.current.buttonEast.wasPressedThisFrame)
                {
                    ExitVehicle();
                    return;
                }
                if (Gamepad.current.buttonNorth.wasPressedThisFrame)
                    ToggleCameraView();
            }

            HandleCockpitHeadLook(Time.deltaTime);
            HandleCockpitInteractions();

            if (IsEngineRunning)
                DriveTick(Time.deltaTime);
            else
                _currentSpeed = Mathf.MoveTowards(_currentSpeed, 0f, 12f * Time.deltaTime);
        }

        private void HandleCockpitHeadLook(float dt)
        {
            if (_mainCamera == null || IsThirdPersonView) return;

            float yaw = 0f;
            float pitch = 0f;
            float mouseSens = _driver != null ? _driver.mouseSensitivity : 0.14f;
            float kbSens = _driver != null ? _driver.keyboardLookSpeed : 115f;

            if ((_driver == null || !_driver.TouchModeActive) && Mouse.current != null && Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 md = Mouse.current.delta.ReadValue();
                yaw += md.x * mouseSens;
                pitch += md.y * mouseSens;
            }

            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.leftArrowKey.isPressed) yaw -= kbSens * dt;
                if (kb.rightArrowKey.isPressed) yaw += kbSens * dt;
                if (kb.upArrowKey.isPressed) pitch += kbSens * dt;
                if (kb.downArrowKey.isPressed) pitch -= kbSens * dt;
            }

            if (_pendingTouchCockpitLook.sqrMagnitude > 0.0001f)
            {
                yaw += _pendingTouchCockpitLook.x * mouseSens * 1.45f;
                pitch += _pendingTouchCockpitLook.y * mouseSens * 1.45f;
                _pendingTouchCockpitLook = Vector2.zero;
            }

            if (Gamepad.current != null)
            {
                Vector2 rs = Gamepad.current.rightStick.ReadValue();
                if (rs.magnitude > 0.15f)
                {
                    yaw += rs.x * 135f * dt;
                    pitch += rs.y * 135f * dt;
                }
            }

            _cockpitYaw = Mathf.Clamp(_cockpitYaw + yaw, -110f, 110f);
            _cockpitPitch = Mathf.Clamp(_cockpitPitch - pitch, -85f, 85f);
            _mainCamera.transform.localRotation = Quaternion.Euler(_cockpitPitch, _cockpitYaw, 0f);
        }

        private void HandleCockpitInteractions()
        {
            if (_mainCamera == null || IsThirdPersonView) return;

            Ray centerRay = new Ray(_mainCamera.transform.position, _mainCamera.transform.forward);
            CockpitStatusHint = "";

            if (Physics.Raycast(centerRay, out RaycastHit hit, 2.3f, ~0, QueryTriggerInteraction.Collide))
            {
                if (hit.collider.GetComponentInParent<TraficKeyCardItem>() is TraficKeyCardItem kc && !kc.IsHeldInHand && !kc.IsInsertedInVehicle)
                    CockpitStatusHint = "PRENDRE CARTE DEMARRAGE (E)";
                else if (screenInput != null && screenInput.MatchesCollider(hit.collider))
                    CockpitStatusHint = screenInput.GetHoveredLabel(centerRay, 2.5f) ?? "ECRAN OS (E / CLIC)";
                else if (infotainmentOS != null && infotainmentOS.IsScreenCollider(hit.collider))
                    CockpitStatusHint = infotainmentOS.IsPoweredOn ? "ECRAN OS (E / CLIC)" : "ECRAN ETEINT (INSERER CARTE)";
                else if (hit.collider.GetComponentInParent<TraficPartInteractable>() is TraficPartInteractable part)
                    CockpitStatusHint = GetPartActionLabel(part.partId);
            }

            bool activate = false;
            bool isTouch = _driver != null && _driver.TouchModeActive;
            Ray clickRay = centerRay;
            if (!isTouch && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame)
            {
                activate = true;
                if (Cursor.lockState != CursorLockMode.Locked)
                    clickRay = _mainCamera.ScreenPointToRay(Mouse.current.position.ReadValue());
            }
            if (Keyboard.current != null && Keyboard.current.eKey.wasPressedThisFrame) activate = true;
            if (Gamepad.current != null && Gamepad.current.buttonSouth.wasPressedThisFrame) activate = true;

            if (activate)
                TriggerCockpitRayInteraction(clickRay);
        }

        public bool TriggerCockpitScreenTap(Vector2 screenPos)
        {
            if (_mainCamera == null) return false;
            Ray ray = _mainCamera.ScreenPointToRay(screenPos);
            return TriggerCockpitRayInteraction(ray);
        }

        private bool TriggerCockpitRayInteraction(Ray ray)
        {
            if (screenInput != null && screenInput.TryClickRay(ray, 2.6f))
                return true;

            if (infotainmentOS != null && infotainmentOS.TryClickScreenRay(ray))
                return true;

            if (Physics.Raycast(ray, out RaycastHit hit, 2.4f, ~0, QueryTriggerInteraction.Collide))
            {
                // Permet de prendre la Carte_Demarrage_Trafic posee sur la console / siege passager directement depuis le siege conducteur !
                TraficKeyCardItem keyCard = hit.collider.GetComponentInParent<TraficKeyCardItem>();
                if (keyCard != null && !keyCard.IsHeldInHand && !keyCard.IsInsertedInVehicle && _driver != null)
                    return _driver.TryPickUpKeyCard(keyCard);

                TraficPartInteractable part = hit.collider.GetComponentInParent<TraficPartInteractable>();
                if (part != null && part.partId != "seat_driver")
                    return InteractWithPart(_driver, part.partId);
            }
            return false;
        }

        private void DriveTick(float dt)
        {
            float throttle = TouchThrottle;
            float steer = TouchSteer;

            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.wKey.isPressed) throttle += 1f;
                if (kb.sKey.isPressed) throttle -= 1f;
                if (kb.dKey.isPressed) steer += 1f;
                if (kb.aKey.isPressed) steer -= 1f;
            }
            if (Gamepad.current != null)
            {
                throttle += Gamepad.current.rightTrigger.ReadValue();
                throttle -= Gamepad.current.leftTrigger.ReadValue();
                float sx = Gamepad.current.leftStick.ReadValue().x;
                if (Mathf.Abs(sx) > 0.15f) steer += sx;
            }

            throttle = Mathf.Clamp(throttle, -1f, 1f);
            steer = Mathf.Clamp(steer, -1f, 1f);

            if (Mathf.Abs(throttle) > 0.05f)
            {
                float accel = (throttle * _currentSpeed < 0f) ? braking : acceleration;
                _currentSpeed += throttle * accel * dt;
                _currentSpeed = Mathf.Clamp(_currentSpeed, -maxReverseSpeed, maxForwardSpeed);
                FuelBatteryLevel = Mathf.Max(0.12f, FuelBatteryLevel - Mathf.Abs(_currentSpeed) * 0.00018f * dt);
                OdometerKm += Mathf.Abs(_currentSpeed) * dt / 1000f;
            }
            else
            {
                _currentSpeed = Mathf.MoveTowards(_currentSpeed, 0f, 9.5f * dt);
            }

            if (Mathf.Abs(_currentSpeed) > 0.1f)
            {
                float dirSign = Mathf.Sign(_currentSpeed);
                float turnFactor = Mathf.Clamp01(Mathf.Abs(_currentSpeed) / 3.2f);
                transform.Rotate(Vector3.up, steer * steerSpeed * turnFactor * dirSign * dt, Space.World);
            }

            Vector3 flatForward = Vector3.ProjectOnPlane(transform.forward, Vector3.up);
            if (flatForward.sqrMagnitude < 0.001f) flatForward = Vector3.forward;
            flatForward.Normalize();

            Vector3 nextPos = transform.position + flatForward * (_currentSpeed * dt);
            nextPos.x = Mathf.Clamp(nextPos.x, -166f, 166f);
            nextPos.z = Mathf.Clamp(nextPos.z, -166f, 166f);

            // Suivi fluide du relief sculpte, routes en pente (Maisons 4 & 5) et Pont_Village_Riviere
            if (TrySampleGround(nextPos, transform.position.y, out float groundY, out Vector3 groundNormal))
            {
                // Evite de grimper un mur vertical (> 0.65m d'un coup)
                if (groundY - transform.position.y > 0.65f)
                {
                    nextPos.x = transform.position.x;
                    nextPos.z = transform.position.z;
                    _currentSpeed *= -0.15f;
                }
                else
                {
                    nextPos.y = Mathf.Lerp(transform.position.y, groundY, Mathf.Clamp01(dt * 18f));
                }

                // Inclinaison douce pitch/roll du fourgon sur les routes en pente
                Vector3 targetUp = Vector3.Slerp(transform.up, groundNormal, Mathf.Clamp01(dt * 7.5f));
                Vector3 fwdOnSlope = Vector3.ProjectOnPlane(flatForward, targetUp);
                if (fwdOnSlope.sqrMagnitude > 0.001f)
                    transform.rotation = Quaternion.LookRotation(fwdOnSlope.normalized, targetUp);
            }
            else
            {
                nextPos.y = Mathf.Max(0f, transform.position.y);
            }
            transform.position = nextPos;

            _currentSteerAngle = Mathf.Lerp(_currentSteerAngle, steer * 30f, dt * 10f);
            if (steeringWheel != null)
                steeringWheel.localRotation = _steeringBaseRot * Quaternion.Euler(0f, 0f, -_currentSteerAngle * 4.2f);

            float wheelSpinDeg = (_currentSpeed / 0.355f) * Mathf.Rad2Deg * dt;
            if (wheelFL != null) wheelFL.localRotation = _wheelFLBaseRot * Quaternion.Euler(0f, _currentSteerAngle, 0f);
            if (wheelFR != null) wheelFR.localRotation = _wheelFRBaseRot * Quaternion.Euler(0f, _currentSteerAngle, 0f);
            if (wheelRL != null) wheelRL.Rotate(Vector3.right, wheelSpinDeg, Space.Self);
            if (wheelRR != null) wheelRR.Rotate(Vector3.right, wheelSpinDeg, Space.Self);

            if (_engineAudio != null && _engineAudio.isPlaying)
                _engineAudio.pitch = Mathf.Lerp(0.88f, 1.55f, Mathf.Abs(_currentSpeed) / maxForwardSpeed);
        }

        private readonly RaycastHit[] _groundHits = new RaycastHit[16];

        /// <summary>
        /// Echantillonne la hauteur et la normale du terrain/route/pont sous le Renault Trafic (zero allocation GC).
        /// </summary>
        public bool TrySampleGround(Vector3 worldPos, float refY, out float groundY, out Vector3 groundNormal)
        {
            groundY = refY;
            groundNormal = Vector3.up;

            // 1 point central + 2 points avant/arriere pour lisser le pitch sur les pentes
            Vector3 origin = new Vector3(worldPos.x, refY + 2.4f, worldPos.z);
            int count = Physics.RaycastNonAlloc(origin, Vector3.down, _groundHits, 6.0f, ~0, QueryTriggerInteraction.Ignore);
            float bestY = float.NegativeInfinity;
            Vector3 bestN = Vector3.up;
            bool found = false;

            for (int i = 0; i < count; i++)
            {
                Collider col = _groundHits[i].collider;
                if (col == null) continue;
                // Ignore les propres colliders du fourgon et du joueur/cargaison
                if (col.transform.IsChildOf(transform) || col.transform == transform) continue;
                if (col.GetComponentInParent<CharacterController>() != null) continue;

                float hy = _groundHits[i].point.y;
                if (hy > refY + 1.15f) continue; // Ignore plafonds / toits de garage au-dessus du fourgon !
                if (hy > bestY)
                {
                    bestY = hy;
                    bestN = _groundHits[i].normal;
                    found = true;
                }
            }

            if (!found) return false;
            groundY = bestY;
            // Limite l'inclinaison visuelle a 18 deg pour une conduite confortable en cockpit
            groundNormal = Vector3.RotateTowards(Vector3.up, bestN.normalized, 18f * Mathf.Deg2Rad, 0f);
            return true;
        }

        private void AnimateAllDoorsAndControls(float dt)
        {
            float spd = dt * 6.5f;

            // 1. Porte Conducteur (gauche x=-0.95, charniere avant z=+1.35) -> +70 deg = EXTERIEUR GAUCHE (-X) !
            _driverDoorLerp = Mathf.MoveTowards(_driverDoorLerp, IsDriverDoorOpen ? 1f : 0f, spd * 0.55f);
            if (doorDriver != null)
                doorDriver.localRotation = _driverDoorClosedRot * Quaternion.Euler(0f, SmoothStep(_driverDoorLerp) * 70f, 0f);

            // 2. Porte Passager (droite x=+0.95, charniere avant z=+1.35) -> -70 deg = EXTERIEUR DROITE (+X) !
            _passDoorLerp = Mathf.MoveTowards(_passDoorLerp, IsPassengerDoorOpen ? 1f : 0f, spd * 0.55f);
            if (doorPassenger != null)
                doorPassenger.localRotation = _passDoorClosedRot * Quaternion.Euler(0f, -SmoothStep(_passDoorLerp) * 70f, 0f);

            // 3. Porte Laterale Coulissante (droite x=+0.95) -> glisse vers l'exterieur (+X) puis vers l'arriere (-Z) !
            _slidingDoorLerp = Mathf.MoveTowards(_slidingDoorLerp, IsSlidingDoorOpen ? 1f : 0f, spd * 0.45f);
            if (doorSliding != null)
            {
                float popOut = Mathf.Clamp01(_slidingDoorLerp / 0.25f) * 0.11f;
                float slideBack = Mathf.Clamp01((_slidingDoorLerp - 0.20f) / 0.80f) * -1.04f;
                doorSliding.localPosition = _slidingDoorClosedPos + new Vector3(popOut, 0f, slideBack);
            }

            // 4 & 5. Portes Arriere Battantes G & D -> +90/+155 deg (G) et -90/-155 deg (D) = EXTERIEUR ARRIERE (-Z) !
            float targetL = RearLeftDoorStage == 0 ? 0f : (RearLeftDoorStage == 1 ? 90f : 155f);
            float targetR = RearRightDoorStage == 0 ? 0f : (RearRightDoorStage == 1 ? -90f : -155f);
            _rearLAngle = Mathf.Lerp(_rearLAngle, targetL, dt * 6.5f);
            _rearRAngle = Mathf.Lerp(_rearRAngle, targetR, dt * 6.5f);
            if (doorRearLeft != null) doorRearLeft.localRotation = _rearLClosedRot * Quaternion.Euler(0f, _rearLAngle, 0f);
            if (doorRearRight != null) doorRearRight.localRotation = _rearRClosedRot * Quaternion.Euler(0f, _rearRAngle, 0f);

            // 6. Capot Moteur (charniere arriere)
            _hoodLerp = Mathf.MoveTowards(_hoodLerp, IsHoodOpen ? 1f : 0f, spd * 0.45f);
            if (hood != null)
                hood.localRotation = _hoodClosedRot * Quaternion.Euler(-SmoothStep(_hoodLerp) * 54f, 0f, 0f);

            // 7. Bouton Start/Stop (translation -3 mm au clic)
            if (_startButtonPressTimer > 0f)
                _startButtonPressTimer = Mathf.Max(0f, _startButtonPressTimer - dt);
            if (startStopBtn != null)
            {
                float pushZ = _startButtonPressTimer > 0f ? 0.003f : 0f;
                startStopBtn.localPosition = _startBtnRestPos + new Vector3(0f, 0f, pushZ);
            }

            // 8. Levier de vitesse & Frein a main articules
            if (gearLever != null)
            {
                float gearPitch = !IsEngineRunning ? -14f : (_currentSpeed < -0.25f ? -6f : 14f);
                gearLever.localRotation = Quaternion.Lerp(gearLever.localRotation, _gearBaseRot * Quaternion.Euler(gearPitch, 0f, 0f), dt * 8f);
            }
            if (handbrakeLever != null)
            {
                float hbAngle = IsEngineRunning ? -22f : 0f;
                handbrakeLever.localRotation = Quaternion.Lerp(handbrakeLever.localRotation, _handbrakeBaseRot * Quaternion.Euler(hbAngle, 0f, 0f), dt * 8f);
            }
        }

        private void BuildDigitalClusterCanvas()
        {
            if (clusterPanel == null) return;

            GameObject go = new GameObject("Trafic_Cluster_Canvas");
            go.transform.SetParent(clusterPanel, false);
            go.transform.localPosition = new Vector3(0f, 0f, -0.005f);
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = Vector3.one * 0.0005f;

            _clusterCanvas = go.AddComponent<Canvas>();
            _clusterCanvas.renderMode = RenderMode.WorldSpace;
            RectTransform rt = go.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(600f, 210f);

            _clusterBg = go.AddComponent<Image>();
            _clusterBg.color = new Color(0.04f, 0.06f, 0.10f, 1f);

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");

            _clusterSpeedText = CreateClusterText(go.transform, "Speed", "0", new Vector2(0f, 18f), new Vector2(260f, 110f), 74, Color.white, font);
            CreateClusterText(go.transform, "Unit", "km/h", new Vector2(0f, -40f), new Vector2(140f, 36f), 22, new Color(0.65f, 0.78f, 0.92f), font);
            _clusterGearText = CreateClusterText(go.transform, "Gear", "P", new Vector2(-210f, 10f), new Vector2(120f, 96f), 62, new Color(0.98f, 0.72f, 0.14f), font);
            _clusterStateText = CreateClusterText(go.transform, "State", "OFF", new Vector2(190f, 32f), new Vector2(200f, 52f), 24, new Color(0.42f, 0.92f, 0.56f), font);

            // Jauge Batterie / Carburant
            GameObject barBg = new GameObject("FuelBg");
            barBg.transform.SetParent(go.transform, false);
            RectTransform bRt = barBg.AddComponent<RectTransform>();
            bRt.anchoredPosition = new Vector2(190f, -26f);
            bRt.sizeDelta = new Vector2(170f, 24f);
            barBg.AddComponent<Image>().color = new Color(0.18f, 0.22f, 0.28f, 1f);

            GameObject barFill = new GameObject("FuelFill");
            barFill.transform.SetParent(barBg.transform, false);
            RectTransform fRt = barFill.AddComponent<RectTransform>();
            fRt.anchorMin = Vector2.zero;
            fRt.anchorMax = new Vector2(1f, 1f);
            fRt.offsetMin = new Vector2(3f, 3f);
            fRt.offsetMax = new Vector2(-3f, -3f);
            _clusterFuelFill = barFill.AddComponent<Image>();
            _clusterFuelFill.color = new Color(0.16f, 0.85f, 0.48f, 1f);

            _clusterCanvas.gameObject.SetActive(false);
        }

        private void UpdateDigitalClusterThrottled(float dt)
        {
            if (_clusterCanvas == null) return;
            if (_clusterWarningTimer > 0f) _clusterWarningTimer -= dt;

            bool shouldShow = IgnitionState != TraficIgnitionState.Off || _clusterWarningTimer > 0f;
            if (!IsPlayerSeated && _driver == null)
            {
                Camera cam = Camera.main;
                if (cam != null && Vector3.SqrMagnitude(cam.transform.position - transform.position) > 81f)
                    shouldShow = false;
            }

            if (_clusterCanvas.gameObject.activeSelf != shouldShow)
                _clusterCanvas.gameObject.SetActive(shouldShow);
            if (!shouldShow) return;

            _clusterRefreshTimer -= dt;
            if (_clusterRefreshTimer > 0f) return;
            _clusterRefreshTimer = 1f / 20f; // 20 FPS plafond iPhone 16e

            if (_clusterSpeedText != null) _clusterSpeedText.text = Mathf.RoundToInt(CurrentSpeedKmh).ToString();
            if (_clusterGearText != null) _clusterGearText.text = CurrentGearLabel;
            if (_clusterStateText != null)
            {
                _clusterStateText.text = _clusterWarningTimer > 0f
                    ? _clusterWarningText
                    : (IsEngineRunning ? "READY • ECO" : "ACC ON");
            }
            if (_clusterFuelFill != null)
            {
                _clusterFuelFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(FuelBatteryLevel), 1f);
                if (embeddedOS != null)
                    _clusterFuelFill.color = embeddedOS.CurrentAccentColor;
                else if (infotainmentOS != null)
                    _clusterFuelFill.color = infotainmentOS.CurrentAccentColor;
            }
        }

        public void RefreshVanLabel()
        {
            if (vanStatusText == null) return;
            string ign = IsEngineRunning ? "MOTEUR ON" : (IsCardInserted ? "ACC (CARTE OK)" : "CARTE REQUISE");
            vanStatusText.text = $"RENAULT TRAFIC 2026\n{ign} | SOUTE {_securedCargo.Count}/8";
        }

        private static Text CreateClusterText(Transform parent, string name, string content, Vector2 pos, Vector2 size, int fontSize, Color col, Font font)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            Text t = go.AddComponent<Text>();
            t.font = font;
            t.text = content;
            t.fontSize = fontSize;
            t.fontStyle = FontStyle.Bold;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = col;
            t.raycastTarget = false;
            return t;
        }

        private static void PlayDoorSound(Vector3 pos)
        {
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip, pos, 0.8f);
        }

        private static float SmoothStep(float t) => t * t * (3f - 2f * t);

        private static Transform FindDeepChild(Transform parent, string name)
        {
            foreach (Transform c in parent)
            {
                if (c.name == name) return c;
                Transform f = FindDeepChild(c, name);
                if (f != null) return f;
            }
            return null;
        }
    }
}

using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MenuiserieFPS
{
    /// <summary>
    /// Controleur du fourgon utilitaire Renault Trafic blanc (Utilitaire_Trafic) :
    /// - Achetable (600 EUR) a la mairie ou directement sur le parking.
    /// - Portes arriere battantes (Porte_Arriere_G / Porte_Arriere_D) ouvrantes.
    /// - Soute plate avec arrimage magnetique automatique (planches, poutres, meubles finis restent fixes en roulant).
    /// - Conduite fluide (vue cockpit FPS ou 3e personne), volant & 4 roues animes.
    /// - Compatible Clavier ZQSD/WASD, Manette PS5 DualSense et controles tactiles iPhone 16e.
    /// </summary>
    public class VanController : MonoBehaviour
    {
        public static VanController ActiveDrivingVan { get; private set; }

        [Header("Sous-pieces Blender")]
        public Transform rearDoorLeft;   // Porte_Arriere_G
        public Transform rearDoorRight;  // Porte_Arriere_D
        public Transform steeringWheel;  // Volant_Utilitaire
        public Transform wheelFL;        // Roue_AVG
        public Transform wheelFR;        // Roue_AVD
        public Transform wheelRL;        // Roue_ARG
        public Transform wheelRR;        // Roue_ARD

        [Header("Ancrages Camera, Conducteur & Soute")]
        public Transform cockpitCameraAnchor;
        public Transform thirdPersonCameraAnchor;
        public Transform exitPoint;
        public Transform cargoBayOrigin;
        public TextMesh vanStatusText;

        [Header("Parametres de conduite")]
        public int purchasePrice = 600;
        [SerializeField] private float maxForwardSpeed = 14.5f;
        [SerializeField] private float maxReverseSpeed = 5.5f;
        [SerializeField] private float acceleration = 11f;
        [SerializeField] private float braking = 18f;
        [SerializeField] private float steerSpeed = 62f;

        public bool RearDoorsOpen { get; private set; }
        public bool IsDriving { get; private set; }
        public bool IsThirdPersonView { get; private set; }
        public int SecuredCargoCount => _securedCargo.Count;

        // Entrees tactiles injectees par MobileTouchControls (iPhone 16e)
        public float TouchThrottle { get; set; }
        public float TouchSteer { get; set; }

        private FPSInteractionController _driver;
        private Camera _mainCamera;
        private Transform _savedCameraParent;
        private float _currentSpeed;
        private float _currentSteerAngle;
        private float _doorOpenLerp;
        private Quaternion _doorLClosedRot;
        private Quaternion _doorRClosedRot;
        private Quaternion _steeringBaseRot;
        private Quaternion _wheelFLBaseRot;
        private Quaternion _wheelFRBaseRot;
        private AudioSource _engineAudio;

        private readonly List<GameObject> _securedCargo = new List<GameObject>();

        private void Awake()
        {
            if (rearDoorLeft == null) rearDoorLeft = FindDeepChild(transform, "Porte_Arriere_G");
            if (rearDoorRight == null) rearDoorRight = FindDeepChild(transform, "Porte_Arriere_D");
            if (steeringWheel == null) steeringWheel = FindDeepChild(transform, "Volant_Utilitaire");
            if (wheelFL == null) wheelFL = FindDeepChild(transform, "Roue_AVG");
            if (wheelFR == null) wheelFR = FindDeepChild(transform, "Roue_AVD");
            if (wheelRL == null) wheelRL = FindDeepChild(transform, "Roue_ARG");
            if (wheelRR == null) wheelRR = FindDeepChild(transform, "Roue_ARD");

            if (rearDoorLeft != null) _doorLClosedRot = rearDoorLeft.localRotation;
            if (rearDoorRight != null) _doorRClosedRot = rearDoorRight.localRotation;
            if (steeringWheel != null) _steeringBaseRot = steeringWheel.localRotation;
            if (wheelFL != null) _wheelFLBaseRot = wheelFL.localRotation;
            if (wheelFR != null) _wheelFRBaseRot = wheelFR.localRotation;

            _engineAudio = gameObject.AddComponent<AudioSource>();
            _engineAudio.spatialBlend = 0.85f;
            _engineAudio.loop = true;
            _engineAudio.volume = 0.25f;
            _engineAudio.playOnAwake = false;
        }

        private void Start()
        {
            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged += RefreshVanLabel;
            RefreshVanLabel();
        }

        private void OnDestroy()
        {
            if (ActiveDrivingVan == this) ActiveDrivingVan = null;
            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged -= RefreshVanLabel;
        }

        public string GetInteractionLabel(string actionType)
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            bool owned = c == null || c.ownsVan;

            if (!owned)
                return $"ACHETER FOURGON ({purchasePrice} EUR)";

            if (actionType == "doors")
                return RearDoorsOpen ? "FERMER PORTES ARRIERE" : "OUVRIR PORTES ARRIERE";

            if (actionType == "cargo")
            {
                FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
                if (fps != null && fps.HeldObject != null)
                    return $"CHARGER DANS SOUTE ({_securedCargo.Count}/8)";
                if (_securedCargo.Count > 0)
                    return $"DECHARGER ({_securedCargo.Count} COLIS)";
                return "SOUTE VIDE";
            }

            return "CONDUIRE FOURGON";
        }

        public bool HandlePlayerInteraction(FPSInteractionController player, string actionType)
        {
            if (player == null) return false;
            CareerProgressionManager c = CareerProgressionManager.Instance;

            if (c != null && !c.ownsVan)
            {
                if (c.BuyVan(purchasePrice))
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.9f);
                    RefreshVanLabel();
                }
                else
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.75f);
                }
                return true;
            }

            if (actionType == "doors")
            {
                ToggleRearDoors();
                return true;
            }

            if (actionType == "cargo")
            {
                if (!RearDoorsOpen) ToggleRearDoors();
                if (player.HeldObject != null)
                    return LoadHeldItemIntoCargo(player);
                if (_securedCargo.Count > 0)
                    return UnloadLastCargoItem();
                return true;
            }

            if (actionType == "drive")
            {
                EnterVan(player);
                return true;
            }

            return false;
        }

        public void ToggleRearDoors()
        {
            RearDoorsOpen = !RearDoorsOpen;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.7f);
            RefreshVanLabel();
        }

        public bool LoadHeldItemIntoCargo(FPSInteractionController player)
        {
            if (player == null || player.HeldObject == null || _securedCargo.Count >= 8)
                return false;

            GameObject item = player.HeldObject;
            player.ReleaseIfHolding(item);
            return SecureCargoObject(item);
        }

        public bool SecureCargoObject(GameObject item)
        {
            if (item == null || _securedCargo.Count >= 8 || _securedCargo.Contains(item))
                return false;

            Rigidbody rb = item.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.isKinematic = true;
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }

            int idx = _securedCargo.Count;
            _securedCargo.Add(item);

            Transform anchor = cargoBayOrigin != null ? cargoBayOrigin : transform;
            item.transform.SetParent(anchor, false);
            int col = idx % 2;
            int row = (idx / 2) % 2;
            int layer = idx / 4;
            item.transform.localPosition = new Vector3(col == 0 ? -0.36f : 0.36f, 0.14f + layer * 0.24f, row == 0 ? -0.55f : 0.45f);
            item.transform.localRotation = Quaternion.identity;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, item.transform.position, 0.75f);
            RefreshVanLabel();
            return true;
        }

        public bool UnloadLastCargoItem()
        {
            if (_securedCargo.Count == 0) return false;
            int last = _securedCargo.Count - 1;
            GameObject item = _securedCargo[last];
            _securedCargo.RemoveAt(last);

            if (item != null)
            {
                item.transform.SetParent(null, true);
                Vector3 dropPos = transform.position - transform.forward * 3.1f + Vector3.up * 0.9f;
                item.transform.position = dropPos;
                Rigidbody rb = item.GetComponent<Rigidbody>();
                if (rb != null) rb.isKinematic = false;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, dropPos, 0.7f);
            }

            RefreshVanLabel();
            return true;
        }

        public void EnterVan(FPSInteractionController player)
        {
            if (IsDriving || player == null) return;

            if (player.HeldObject != null) player.ReleaseHeldObject();
            if (RearDoorsOpen) RearDoorsOpen = false;

            _driver = player;
            _mainCamera = player.playerCamera != null ? player.playerCamera : Camera.main;
            _savedCameraParent = _mainCamera != null ? _mainCamera.transform.parent : null;

            player.SetGameplayEnabled(false);
            CharacterController cc = player.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;

            IsDriving = true;
            ActiveDrivingVan = this;
            _currentSpeed = 0f;
            TouchThrottle = 0f;
            TouchSteer = 0f;

            ApplyCameraView();

            if (_engineAudio != null)
            {
                _engineAudio.clip = WorkshopAudioSynthesizer.SawLoopClip;
                _engineAudio.pitch = 0.35f;
                _engineAudio.Play();
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.8f);
        }

        public void ExitVan()
        {
            if (!IsDriving) return;

            IsDriving = false;
            if (ActiveDrivingVan == this) ActiveDrivingVan = null;
            _currentSpeed = 0f;
            TouchThrottle = 0f;
            TouchSteer = 0f;

            if (_engineAudio != null) _engineAudio.Stop();

            if (_driver != null)
            {
                Vector3 outPos = exitPoint != null
                    ? exitPoint.position
                    : transform.position - transform.right * 1.65f + Vector3.up * 0.95f;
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

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.7f);
        }

        public void ToggleCameraView()
        {
            IsThirdPersonView = !IsThirdPersonView;
            if (IsDriving) ApplyCameraView();
        }

        private void ApplyCameraView()
        {
            if (_mainCamera == null) return;
            Transform anchor = IsThirdPersonView && thirdPersonCameraAnchor != null
                ? thirdPersonCameraAnchor
                : cockpitCameraAnchor;
            if (anchor == null) return;

            _mainCamera.transform.SetParent(anchor, false);
            _mainCamera.transform.localPosition = Vector3.zero;
            _mainCamera.transform.localRotation = Quaternion.identity;
        }

        private void Update()
        {
            AnimateRearDoors();

            if (!IsDriving) return;

            // Quitter le fourgon (A / E / F / DualSense Carre) ou changer vue camera (C / DualSense Triangle)
            if (Keyboard.current != null)
            {
                if (FPSInteractionController.IsCloseOrDropKeyPressed()
                    || Keyboard.current.eKey.wasPressedThisFrame
                    || Keyboard.current.fKey.wasPressedThisFrame)
                {
                    ExitVan();
                    return;
                }
                if (Keyboard.current.cKey.wasPressedThisFrame)
                    ToggleCameraView();
            }
            if (Gamepad.current != null)
            {
                if (Gamepad.current.buttonWest.wasPressedThisFrame)
                {
                    ExitVan();
                    return;
                }
                if (Gamepad.current.buttonNorth.wasPressedThisFrame)
                    ToggleCameraView();
            }

            DriveTick(Time.deltaTime);
        }

        private void DriveTick(float dt)
        {
            float throttle = TouchThrottle;
            float steer = TouchSteer;

            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) throttle += 1f;
                if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) throttle -= 1f;
                if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) steer += 1f;
                if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) steer -= 1f;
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
            }
            else
            {
                _currentSpeed = Mathf.MoveTowards(_currentSpeed, 0f, 9f * dt);
            }

            // Direction & deplacement fluide borne au village 140m x 140m
            if (Mathf.Abs(_currentSpeed) > 0.1f)
            {
                float dirSign = Mathf.Sign(_currentSpeed);
                float turnFactor = Mathf.Clamp01(Mathf.Abs(_currentSpeed) / 3.5f);
                transform.Rotate(Vector3.up, steer * steerSpeed * turnFactor * dirSign * dt, Space.World);
            }

            Vector3 nextPos = transform.position + transform.forward * (_currentSpeed * dt);
            nextPos.x = Mathf.Clamp(nextPos.x, -68f, 68f);
            nextPos.z = Mathf.Clamp(nextPos.z, -68f, 68f);
            nextPos.y = 0f;
            transform.position = nextPos;

            // Animation volant & 4 roues
            _currentSteerAngle = Mathf.Lerp(_currentSteerAngle, steer * 30f, dt * 10f);
            if (steeringWheel != null)
                steeringWheel.localRotation = _steeringBaseRot * Quaternion.Euler(0f, 0f, -_currentSteerAngle * 3.5f);

            float wheelSpinDeg = (_currentSpeed / 0.36f) * Mathf.Rad2Deg * dt;
            if (wheelFL != null) wheelFL.localRotation = _wheelFLBaseRot * Quaternion.Euler(0f, _currentSteerAngle, 0f);
            if (wheelFR != null) wheelFR.localRotation = _wheelFRBaseRot * Quaternion.Euler(0f, _currentSteerAngle, 0f);
            if (wheelRL != null) wheelRL.Rotate(Vector3.right, wheelSpinDeg, Space.Self);
            if (wheelRR != null) wheelRR.Rotate(Vector3.right, wheelSpinDeg, Space.Self);

            if (_engineAudio != null && _engineAudio.isPlaying)
                _engineAudio.pitch = Mathf.Lerp(0.35f, 0.95f, Mathf.Abs(_currentSpeed) / maxForwardSpeed);
        }

        private void AnimateRearDoors()
        {
            float target = RearDoorsOpen ? 1f : 0f;
            if (Mathf.Abs(_doorOpenLerp - target) < 0.001f) return;
            _doorOpenLerp = Mathf.MoveTowards(_doorOpenLerp, target, Time.deltaTime * 3.2f);

            if (rearDoorLeft != null)
                rearDoorLeft.localRotation = _doorLClosedRot * Quaternion.Euler(0f, 115f * _doorOpenLerp, 0f);
            if (rearDoorRight != null)
                rearDoorRight.localRotation = _doorRClosedRot * Quaternion.Euler(0f, -115f * _doorOpenLerp, 0f);
        }

        public void RefreshVanLabel()
        {
            if (vanStatusText == null) return;
            CareerProgressionManager c = CareerProgressionManager.Instance;
            bool owned = c == null || c.ownsVan;
            vanStatusText.text = owned
                ? $"UTILITAIRE TRAFIC\nSOUTE : {_securedCargo.Count}/8"
                : $"UTILITAIRE TRAFIC\nA VENDRE : {purchasePrice} EUR";
        }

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

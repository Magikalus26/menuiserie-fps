using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Scie sur table fonctionnelle :
    /// - Cliquer sur Bouton_Marche_Arret allume/eteint la machine (rotation de Scie_Lame + son + vibration).
    /// - En mode Preset Guide : coupe automatiquement aux cotes exactes du catalogue (2 moities 0,60 m).
    /// - En mode Taille Libre Sur-Mesure : les curseurs/volants physiques (Scie_Curseur_Longueur, Scie_Volant_Angle)
    ///   reglent la longueur de coupe (0,25 m a 1,10 m) et l'angle de coupe (0 deg a 45 deg).
    /// </summary>
    public class TableSawMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        [Header("Sous-pieces de la machine")]
        public Transform sawBlade;
        public Transform powerButton;
        public Collider bladeTriggerZone;

        [Header("Reglages physiques (Mode Taille Libre)")]
        public Transform lengthSliderVisual;
        public Transform angleWheelVisual;
        public TextMesh settingsLabelMesh;

        [Header("Prefabs de sortie apres decoupe")]
        public GameObject demiPlanchePrefab;
        public GameObject demiPoutrePrefab;

        [Header("Parametres de fonctionnement")]
        [SerializeField] private float bladeSpinSpeed = 2400f;
        [SerializeField] private float splitLateralOffset = 0.24f;
        [SerializeField] private float splitOutwardImpulse = 0.65f;
        [SerializeField] private float vibrationAmplitude = 0.0012f;

        public bool IsRunning { get; private set; }

        private AudioSource _motorAudio;
        private Quaternion _buttonOffRot;
        private Quaternion _buttonOnRot;
        private Vector3 _bladeRestLocalPos;
        private Quaternion _bladeBaseRot;
        private Vector3 _sliderBaseLocalPos;
        private Quaternion _angleWheelBaseRot;
        private ParticleSystem _sawdustVfx;
        private readonly HashSet<WoodCraftPiece> _processedPieces = new HashSet<WoodCraftPiece>();

        private void Awake()
        {
            if (sawBlade == null)
                sawBlade = FindDeepChild(transform, "Scie_Lame");
            if (powerButton == null)
                powerButton = FindDeepChild(transform, "Bouton_Marche_Arret");

            if (powerButton != null)
            {
                _buttonOffRot = powerButton.localRotation;
                _buttonOnRot = _buttonOffRot * Quaternion.Euler(-22f, 0f, 0f);
                if (powerButton.GetComponent<TableSawSwitchProxy>() == null)
                {
                    TableSawSwitchProxy proxy = powerButton.gameObject.AddComponent<TableSawSwitchProxy>();
                    proxy.machine = this;
                }
                if (powerButton.GetComponent<DiegeticHighlight>() == null)
                {
                    powerButton.gameObject.AddComponent<DiegeticHighlight>();
                }
            }

            if (sawBlade != null)
            {
                _bladeRestLocalPos = sawBlade.localPosition;
                _bladeBaseRot = sawBlade.localRotation;
            }
            if (lengthSliderVisual != null)
                _sliderBaseLocalPos = lengthSliderVisual.localPosition;
            if (angleWheelVisual != null)
                _angleWheelBaseRot = angleWheelVisual.localRotation;

            _motorAudio = GetComponent<AudioSource>();
            if (_motorAudio == null)
            {
                _motorAudio = gameObject.AddComponent<AudioSource>();
                _motorAudio.spatialBlend = 1.0f;
                _motorAudio.loop = true;
                _motorAudio.playOnAwake = false;
                _motorAudio.volume = 0.50f;
                _motorAudio.maxDistance = 12f;
            }

            SetupSawdustParticles();
        }

        private void Start()
        {
            if (WoodCuttingSettings.Instance != null)
                WoodCuttingSettings.Instance.OnSettingsChanged += RefreshCuttingSettingsVisuals;
            RefreshCuttingSettingsVisuals();
        }

        private void OnDestroy()
        {
            if (WoodCuttingSettings.Instance != null)
                WoodCuttingSettings.Instance.OnSettingsChanged -= RefreshCuttingSettingsVisuals;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            WoodCuttingSettings settings = WoodCuttingSettings.Instance;
            bool freeMode = settings != null && settings.currentMode == WoodCuttingMode.TailleLibre;

            if (actionTag == "saw_length")
            {
                if (!freeMode) return "MODE PRESET (OPTIONS)";
                return $"LONGUEUR : {Mathf.RoundToInt(settings.freeCutLengthMeters * 100f)} cm";
            }
            if (actionTag == "saw_angle")
            {
                if (!freeMode) return "MODE PRESET (OPTIONS)";
                return $"ANGLE : {Mathf.RoundToInt(settings.freeCutAngleDegrees)}°";
            }
            return IsRunning ? "ARRETER SCIE" : "ALLUMER SCIE";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            WoodCuttingSettings settings = WoodCuttingSettings.Instance;
            bool freeMode = settings != null && settings.currentMode == WoodCuttingMode.TailleLibre;

            if (actionTag == "saw_length")
            {
                if (!freeMode)
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.5f);
                    return true;
                }
                settings.CycleCutLength();
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.65f);
                return true;
            }

            if (actionTag == "saw_angle")
            {
                if (!freeMode)
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.5f);
                    return true;
                }
                settings.CycleCutAngle();
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.65f);
                return true;
            }

            if (actionTag == "default")
            {
                TogglePower();
                return true;
            }

            return false;
        }

        public void RefreshCuttingSettingsVisuals()
        {
            WoodCuttingSettings settings = WoodCuttingSettings.Instance;
            bool freeMode = settings != null && settings.currentMode == WoodCuttingMode.TailleLibre;
            float angleDeg = freeMode ? settings.freeCutAngleDegrees : 0f;
            float lengthM = freeMode ? settings.freeCutLengthMeters : 0.60f;

            if (lengthSliderVisual != null)
            {
                float norm = Mathf.InverseLerp(0.25f, 1.10f, lengthM);
                lengthSliderVisual.localPosition = _sliderBaseLocalPos + new Vector3(Mathf.Lerp(-0.20f, 0.20f, norm), 0f, 0f);
            }
            if (angleWheelVisual != null)
            {
                angleWheelVisual.localRotation = _angleWheelBaseRot * Quaternion.Euler(0f, 0f, -angleDeg * 4f);
            }
            if (sawBlade != null && !IsRunning)
            {
                sawBlade.localRotation = _bladeBaseRot * Quaternion.Euler(0f, 0f, angleDeg);
            }
            if (settingsLabelMesh != null)
            {
                settingsLabelMesh.text = freeMode
                    ? $"SCIE (LIBRE)\nL:{Mathf.RoundToInt(lengthM * 100f)}cm | {Mathf.RoundToInt(angleDeg)}°"
                    : "SCIE SUR TABLE\nPRESET GUIDE";
            }
        }

        private void Update()
        {
            if (IsRunning && sawBlade != null)
            {
                sawBlade.Rotate(Vector3.right, -bladeSpinSpeed * Time.deltaTime, Space.Self);
                sawBlade.localPosition = _bladeRestLocalPos + Random.insideUnitSphere * vibrationAmplitude;
            }
            else if (sawBlade != null)
            {
                sawBlade.localPosition = _bladeRestLocalPos;
            }
        }

        public void TogglePower() => SetPower(!IsRunning);

        public void SetPower(bool running)
        {
            IsRunning = running;

            if (powerButton != null)
                powerButton.localRotation = IsRunning ? _buttonOnRot : _buttonOffRot;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                powerButton != null ? powerButton.position : transform.position, 0.8f);

            if (IsRunning)
            {
                _motorAudio.clip = WorkshopAudioSynthesizer.SawLoopClip;
                _motorAudio.Play();
            }
            else
            {
                _motorAudio.Stop();
                RefreshCuttingSettingsVisuals();
            }
        }

        public void HandleWoodEnteredBlade(WoodCraftPiece piece)
        {
            if (!IsRunning || piece == null || piece.IsSnapped) return;
            if (piece.pieceType != WoodPieceType.PlancheBrute
                && piece.pieceType != WoodPieceType.PoutreBrute
                && piece.pieceType != WoodPieceType.PlancheLongue
                && piece.pieceType != WoodPieceType.PoutreCarree)
                return;

            if (!_processedPieces.Add(piece)) return;

            bool isBeam = piece.pieceType == WoodPieceType.PoutreBrute || piece.pieceType == WoodPieceType.PoutreCarree;
            GameObject halfPrefab = isBeam ? demiPoutrePrefab : demiPlanchePrefab;
            if (halfPrefab == null) return;

            FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
            if (fps != null)
                fps.ReleaseIfHolding(piece.gameObject);

            Vector3 cutCenter = bladeTriggerZone != null
                ? bladeTriggerZone.bounds.center
                : (sawBlade != null ? sawBlade.position + Vector3.up * 0.08f : piece.transform.position);

            Vector3 splitAxis = transform.right;
            Quaternion spawnRot = transform.rotation;
            float spawnY = Mathf.Max(cutCenter.y + 0.03f, transform.position.y + 0.89f);

            Vector3 leftPos = new Vector3(cutCenter.x, spawnY, cutCenter.z) - splitAxis * splitLateralOffset;
            Vector3 rightPos = new Vector3(cutCenter.x, spawnY, cutCenter.z) + splitAxis * splitLateralOffset;

            WoodData srcData = piece.GetComponent<WoodData>();
            if (srcData != null && srcData.isMarkedForCut)
            {
                srcData.hasPrecisionCut = true;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, cutCenter, 0.5f);
            }

            WoodCuttingSettings settings = WoodCuttingSettings.Instance;
            bool freeMode = settings != null && settings.currentMode == WoodCuttingMode.TailleLibre;

            if (freeMode)
            {
                float primaryLen = Mathf.Clamp(settings.freeCutLengthMeters, 0.25f, 1.05f);
                float offcutLen = Mathf.Clamp(1.20f - primaryLen, 0.15f, 0.95f);
                float cutAngle = settings.freeCutAngleDegrees;

                SpawnHalfPiece(halfPrefab, leftPos, spawnRot, -splitAxis, srcData, customSized: true, lengthM: primaryLen, angleDeg: cutAngle);
                SpawnHalfPiece(halfPrefab, rightPos, spawnRot, splitAxis, srcData, customSized: true, lengthM: offcutLen, angleDeg: cutAngle);
            }
            else
            {
                SpawnHalfPiece(halfPrefab, leftPos, spawnRot, -splitAxis, srcData, customSized: false, lengthM: 0.60f, angleDeg: 0f);
                SpawnHalfPiece(halfPrefab, rightPos, spawnRot, splitAxis, srcData, customSized: false, lengthM: 0.60f, angleDeg: 0f);
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCutClip, cutCenter, 0.9f);
            QuestProgressTracker.Instance?.NotifyPlankCutOnSaw();
            if (_sawdustVfx != null)
            {
                _sawdustVfx.transform.position = cutCenter;
                _sawdustVfx.Play();
            }

            Destroy(piece.gameObject);
        }

        private void SpawnHalfPiece(
            GameObject prefab, Vector3 pos, Quaternion rot, Vector3 pushDir, WoodData srcData,
            bool customSized, float lengthM, float angleDeg)
        {
            GameObject half = Instantiate(prefab, pos, rot);
            half.name = customSized ? $"{prefab.name}_Libre" : prefab.name;

            if (customSized)
            {
                float scaleX = Mathf.Clamp(lengthM / 0.60f, 0.25f, 1.85f);
                Vector3 ls = half.transform.localScale;
                half.transform.localScale = new Vector3(ls.x * scaleX, ls.y, ls.z);
            }

            WoodData dstData = half.GetComponent<WoodData>() ?? half.AddComponent<WoodData>();
            if (srcData != null)
                dstData.CopyMetadataFrom(srcData);

            if (customSized)
            {
                dstData.isCustomSized = true;
                dstData.customLengthM = lengthM;
                dstData.customCutAngleDeg = angleDeg;
                if (angleDeg > 0.5f)
                    AddBevelCutIndicator(half.transform, angleDeg);
            }

            Rigidbody rb = half.GetComponent<Rigidbody>();
            if (rb != null)
                rb.AddForce((pushDir + Vector3.up * 0.35f).normalized * splitOutwardImpulse, ForceMode.Impulse);
        }

        private static void AddBevelCutIndicator(Transform piece, float angleDeg)
        {
            GameObject bevel = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bevel.name = "CutLine_BevelIndicator";
            Destroy(bevel.GetComponent<Collider>());
            bevel.transform.SetParent(piece, false);
            bevel.transform.localPosition = new Vector3(0.28f, 0.017f, 0f);
            bevel.transform.localRotation = Quaternion.Euler(0f, angleDeg, 0f);
            bevel.transform.localScale = new Vector3(0.012f, 0.003f, 0.14f);

            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            if (lit != null)
            {
                Material m = new Material(lit) { name = "Mat_BevelCut", enableInstancing = true };
                m.SetColor("_BaseColor", new Color(0.95f, 0.68f, 0.08f, 1f));
                bevel.GetComponent<Renderer>().sharedMaterial = m;
            }
        }

        private void SetupSawdustParticles()
        {
            GameObject vfxObj = new GameObject("SawdustBurstVFX");
            vfxObj.transform.SetParent(transform, false);
            vfxObj.transform.localPosition = new Vector3(0f, 0.90f, 0f);

            _sawdustVfx = vfxObj.AddComponent<ParticleSystem>();
            _sawdustVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _sawdustVfx.main;
            main.playOnAwake = false;
            main.loop = false;
            main.maxParticles = 30;
            main.duration = 0.25f;
            main.startLifetime = 0.45f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 2.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.025f);
            main.startColor = new Color(0.84f, 0.67f, 0.42f, 1f);
            main.gravityModifier = 1.2f;

            var emission = _sawdustVfx.emission;
            emission.rateOverTime = 0f;
            emission.SetBursts(new[] { new ParticleSystem.Burst(0f, 18) });

            var shape = _sawdustVfx.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 32f;
            shape.radius = 0.03f;

            ParticleSystemRenderer psr = vfxObj.GetComponent<ParticleSystemRenderer>();
            Shader shader = Shader.Find("Universal Render Pipeline/Particles/Unlit")
                         ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (shader != null)
            {
                Material mat = new Material(shader);
                mat.SetColor("_BaseColor", new Color(0.84f, 0.67f, 0.42f, 1f));
                psr.sharedMaterial = mat;
            }
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            foreach (Transform child in parent)
            {
                if (child.name == targetName) return child;
                Transform found = FindDeepChild(child, targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}

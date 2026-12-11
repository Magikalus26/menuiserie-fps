using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Scie sur table fonctionnelle :
    /// - Cliquer sur Bouton_Marche_Arret allume/eteint la machine (rotation de Scie_Lame + son + vibration).
    /// - Si la scie est allumee et qu'une Planche_Brute ou Poutre_Brute traverse le trigger de la lame,
    ///   detruit la piece brute et fait apparaitre deux Demi_Planche (ou Demi_Poutre) de part et d'autre de la lame.
    /// </summary>
    public class TableSawMachine : MonoBehaviour
    {
        [Header("Sous-pieces de la machine")]
        public Transform sawBlade;
        public Transform powerButton;
        public Collider bladeTriggerZone;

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
                _bladeRestLocalPos = sawBlade.localPosition;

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
            }
        }

        public void HandleWoodEnteredBlade(WoodCraftPiece piece)
        {
            if (!IsRunning || piece == null || piece.IsSnapped) return;
            if (piece.pieceType != WoodPieceType.PlancheBrute && piece.pieceType != WoodPieceType.PoutreBrute)
                return;

            if (!_processedPieces.Add(piece)) return;

            GameObject halfPrefab = piece.pieceType == WoodPieceType.PlancheBrute
                ? demiPlanchePrefab
                : demiPoutrePrefab;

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
            SpawnHalfPiece(halfPrefab, leftPos, spawnRot, -splitAxis, srcData);
            SpawnHalfPiece(halfPrefab, rightPos, spawnRot, splitAxis, srcData);

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCutClip, cutCenter, 0.9f);
            if (_sawdustVfx != null)
            {
                _sawdustVfx.transform.position = cutCenter;
                _sawdustVfx.Play();
            }

            Destroy(piece.gameObject);
        }

        private void SpawnHalfPiece(GameObject prefab, Vector3 pos, Quaternion rot, Vector3 pushDir, WoodData srcData)
        {
            GameObject half = Instantiate(prefab, pos, rot);
            half.name = prefab.name;

            if (srcData != null)
            {
                WoodData dstData = half.GetComponent<WoodData>() ?? half.AddComponent<WoodData>();
                dstData.CopyMetadataFrom(srcData);
            }

            Rigidbody rb = half.GetComponent<Rigidbody>();
            if (rb != null)
                rb.AddForce((pushDir + Vector3.up * 0.35f).normalized * splitOutwardImpulse, ForceMode.Impulse);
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

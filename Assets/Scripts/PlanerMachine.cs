using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Degauchisseuse-Raboteuse :
    /// - En mode Preset Guide : transforme un Bois_Massif_Brut en Planche_Longue (3 cm) ou Poutre_Carree (10 cm).
    /// - En mode Taille Libre Sur-Mesure : le volant physique (thicknessWheelVisual) permet de regler
    ///   l'epaisseur de rabotage de 1 cm a 10 cm pour produire des pieces sur-mesure.
    /// </summary>
    public class PlanerMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        [Header("Pieces mobiles & Prefabs de sortie")]
        public Transform cutterShaft; // Raboteuse_Arbre
        public Transform thicknessWheelVisual;
        public GameObject plancheLonguePrefab;
        public GameObject poutreCarreePrefab;
        public TextMesh modeLabelMesh;

        [Header("Parametres")]
        [SerializeField] private float shaftSpinSpeed = 2200f;
        [SerializeField] private float feedDuration = 1.6f;

        public bool OutputAsBeam { get; private set; } // false = Planche_Longue, true = Poutre_Carree
        public bool IsRunning { get; private set; }
        public bool IsPlaning { get; private set; }

        private WoodCraftPiece _activeRawPiece;
        private float _feedTimer;
        private Quaternion _wheelBaseRot;
        private AudioSource _audioSource;
        private ParticleSystem _shavingsVfx;

        private void Awake()
        {
            if (cutterShaft == null) cutterShaft = FindDeepChild(transform, "Raboteuse_Arbre");
            if (thicknessWheelVisual != null)
                _wheelBaseRot = thicknessWheelVisual.localRotation;

            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.spatialBlend = 1f;
            _audioSource.loop = true;
            _audioSource.volume = 0.45f;
            _audioSource.playOnAwake = false;

            SetupShavingsParticles();
        }

        private void Start()
        {
            if (WoodCuttingSettings.Instance != null)
                WoodCuttingSettings.Instance.OnSettingsChanged += UpdateModeLabel;
            UpdateModeLabel();
        }

        private void OnDestroy()
        {
            if (WoodCuttingSettings.Instance != null)
                WoodCuttingSettings.Instance.OnSettingsChanged -= UpdateModeLabel;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            WoodCuttingSettings settings = WoodCuttingSettings.Instance;
            bool freeMode = settings != null && settings.currentMode == WoodCuttingMode.TailleLibre;

            if (actionTag == "thickness")
            {
                if (!freeMode) return "MODE PRESET (OPTIONS)";
                return $"EPAISSEUR : {Mathf.RoundToInt(settings.freePlanerThicknessCm)} cm";
            }
            if (actionTag == "mode") return OutputAsBeam ? "SORTIE : POUTRE" : "SORTIE : PLANCHE";
            if (heldWood != null && heldWood.pieceType == WoodPieceType.BoisMassifBrut)
            {
                if (freeMode)
                    return $"RABOTER ({Mathf.RoundToInt(settings.freePlanerThicknessCm)} cm)";
                return OutputAsBeam ? "RABOTER -> POUTRE" : "RABOTER -> PLANCHE";
            }
            return IsRunning ? "ARRETER RABOT" : "ALLUMER RABOT";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "thickness")
            {
                WoodCuttingSettings settings = WoodCuttingSettings.Instance;
                if (settings != null && settings.currentMode == WoodCuttingMode.TailleLibre)
                {
                    settings.CyclePlanerThickness();
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.7f);
                }
                else
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.5f);
                }
                return true;
            }

            if (actionTag == "mode")
            {
                ToggleOutputMode();
                return true;
            }

            if (heldWood != null && heldWood.pieceType == WoodPieceType.BoisMassifBrut && !IsPlaning)
            {
                StartPlaning(player, heldWood);
                return true;
            }

            SetRunning(!IsRunning);
            return true;
        }

        public void ToggleOutputMode()
        {
            OutputAsBeam = !OutputAsBeam;
            UpdateModeLabel();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.7f);
        }

        public void SetRunning(bool running)
        {
            IsRunning = running;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.7f);
            if (IsRunning)
            {
                _audioSource.clip = WorkshopAudioSynthesizer.SawLoopClip;
                _audioSource.pitch = 0.85f;
                _audioSource.Play();
            }
            else if (!IsPlaning)
            {
                _audioSource.Stop();
            }
        }

        public void StartPlaning(FPSInteractionController player, WoodCraftPiece rawPiece)
        {
            if (rawPiece == null || IsPlaning) return;
            if (rawPiece.pieceType != WoodPieceType.BoisMassifBrut) return;

            player?.ReleaseIfHolding(rawPiece.gameObject);
            if (!IsRunning) SetRunning(true);

            IsPlaning = true;
            _activeRawPiece = rawPiece;
            _feedTimer = 0f;

            if (rawPiece.Rb != null)
            {
                rawPiece.Rb.isKinematic = true;
                rawPiece.Rb.linearVelocity = Vector3.zero;
            }

            if (_shavingsVfx != null) _shavingsVfx.Play();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCutClip, transform.position, 0.8f);
        }

        private void Update()
        {
            if ((IsRunning || IsPlaning) && cutterShaft != null)
            {
                cutterShaft.Rotate(Vector3.forward, shaftSpinSpeed * Time.deltaTime, Space.Self);
            }

            if (IsPlaning && _activeRawPiece != null)
            {
                float dustSpd = DustExtractorMachine.CurrentSpeedMultiplier;
                DustExtractorMachine.NotifyMachiningWork(Time.deltaTime);
                _feedTimer += Time.deltaTime * dustSpd;
                float t = Mathf.Clamp01(_feedTimer / feedDuration);
                Vector3 localPos = new Vector3(Mathf.Lerp(-0.50f, 0.50f, t), 0.91f, 0f);
                _activeRawPiece.transform.SetPositionAndRotation(transform.TransformPoint(localPos), transform.rotation);

                if (t >= 1f)
                    CompletePlaning();
            }
        }

        public void CompletePlaningImmediateForTest()
        {
            if (IsPlaning) CompletePlaning();
        }

        private void CompletePlaning()
        {
            IsPlaning = false;
            if (_shavingsVfx != null) _shavingsVfx.Stop(true, ParticleSystemStopBehavior.StopEmitting);

            GameObject outPrefab = OutputAsBeam ? poutreCarreePrefab : plancheLonguePrefab;
            if (_activeRawPiece != null && outPrefab != null)
            {
                WoodData srcData = _activeRawPiece.GetComponent<WoodData>();
                Vector3 outPos = transform.TransformPoint(new Vector3(0.45f, 0.94f, 0f));

                GameObject result = Instantiate(outPrefab, outPos, transform.rotation);
                result.name = outPrefab.name;

                WoodData dstData = result.GetComponent<WoodData>() ?? result.AddComponent<WoodData>();
                if (srcData != null) dstData.CopyMetadataFrom(srcData);
                dstData.AdvanceState(WoodState.Rabote);

                // En mode Taille Libre Sur-Mesure : applique l'epaisseur de rabotage (1 cm a 10 cm)
                WoodCuttingSettings settings = WoodCuttingSettings.Instance;
                if (settings != null && settings.currentMode == WoodCuttingMode.TailleLibre)
                {
                    float targetCm = Mathf.Clamp(settings.freePlanerThicknessCm, 1f, 10f);
                    float baseCm = OutputAsBeam ? 10f : 3f;
                    float scaleY = targetCm / baseCm;
                    Vector3 ls = result.transform.localScale;
                    result.transform.localScale = new Vector3(ls.x, ls.y * scaleY, ls.z);
                    dstData.isCustomSized = true;
                    dstData.customThicknessCm = targetCm;
                    result.name = $"{outPrefab.name}_{Mathf.RoundToInt(targetCm)}cm";
                }

                Destroy(_activeRawPiece.gameObject);
                _activeRawPiece = null;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, outPos, 0.8f);
            }
        }

        public void UpdateModeLabel()
        {
            WoodCuttingSettings settings = WoodCuttingSettings.Instance;
            bool freeMode = settings != null && settings.currentMode == WoodCuttingMode.TailleLibre;
            float thicknessCm = settings != null ? settings.freePlanerThicknessCm : 3f;

            if (thicknessWheelVisual != null)
            {
                thicknessWheelVisual.localRotation = _wheelBaseRot * Quaternion.Euler(0f, 0f, -thicknessCm * 36f);
            }

            if (modeLabelMesh != null)
            {
                if (freeMode)
                    modeLabelMesh.text = $"RABOTEUSE (LIBRE)\nEP : {Mathf.RoundToInt(thicknessCm)} cm";
                else
                    modeLabelMesh.text = OutputAsBeam ? "RABOTEUSE\n-> POUTRE" : "RABOTEUSE\n-> PLANCHE";
            }
        }

        private void SetupShavingsParticles()
        {
            GameObject go = new GameObject("Planer_ShavingsVFX");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0.88f, 0f);

            _shavingsVfx = go.AddComponent<ParticleSystem>();
            _shavingsVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _shavingsVfx.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = 28; // <= 30 max iPhone 16e
            main.startLifetime = 0.45f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.8f, 1.8f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.012f, 0.024f);
            main.startColor = new Color(0.82f, 0.64f, 0.38f, 1f);
            main.gravityModifier = 1.0f;

            var em = _shavingsVfx.emission;
            em.rateOverTime = 24f;

            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
            Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s != null)
            {
                Material m = new Material(s);
                m.SetColor("_BaseColor", new Color(0.82f, 0.64f, 0.38f, 1f));
                psr.sharedMaterial = m;
            }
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

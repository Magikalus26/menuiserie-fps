using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Degauchisseuse-Raboteuse universelle :
    /// - Transforme un Bois_Massif_Brut en 2 Planche_Longue calibrees ou 1 Poutre_Carree lisse.
    /// - Rabote et calibre aussi TOUTE piece de bois (PlancheBrute, PoutreBrute, PanneauLarge, etc.)
    ///   de n'importe quelle essence en ameliorant l'aspect lisse et la valeur marchande.
    /// </summary>
    public class PlanerMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static PlanerMachine Instance { get; private set; }

        [Header("Pieces mobiles & Prefabs de sortie")]
        public Transform cutterShaft; // Raboteuse_Arbre
        public Transform thicknessWheelVisual;
        public GameObject plancheLonguePrefab;
        public GameObject poutreCarreePrefab;
        public TextMesh modeLabelMesh;

        [Header("Parametres")]
        [SerializeField] private float shaftSpinSpeed = 2200f;
        [SerializeField] private float feedDuration = 1.4f;

        public bool OutputAsBeam { get; private set; }
        public bool IsRunning { get; private set; }
        public bool IsPlaning { get; private set; }
        public bool IsBlueprintGuided { get; private set; }

        private WoodCraftPiece _activeRawPiece;
        private float _feedTimer;
        private Quaternion _wheelBaseRot;
        private AudioSource _audioSource;
        private ParticleSystem _shavingsVfx;
        private GameObject _guideBar;

        private void Awake()
        {
            Instance = this;
            if (cutterShaft == null) cutterShaft = FindDeepChild(transform, "Raboteuse_Arbre");
            if (thicknessWheelVisual != null)
                _wheelBaseRot = thicknessWheelVisual.localRotation;

            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.spatialBlend = 1f;
            _audioSource.loop = true;
            _audioSource.volume = 0.45f;
            _audioSource.playOnAwake = false;

            SetupShavingsParticles();
            BuildGuideBar();
        }

        private void Start()
        {
            if (WoodCuttingSettings.Instance != null)
                WoodCuttingSettings.Instance.OnSettingsChanged += UpdateModeLabel;
            UpdateModeLabel();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (WoodCuttingSettings.Instance != null)
                WoodCuttingSettings.Instance.OnSettingsChanged -= UpdateModeLabel;
        }

        public void SetBlueprintGuidance(bool active, bool asBeam = false)
        {
            IsBlueprintGuided = active;
            if (active) OutputAsBeam = asBeam;
            if (_guideBar != null) _guideBar.SetActive(active);
            UpdateModeLabel();
        }

        private static bool IsPlaneable(WoodCraftPiece piece)
        {
            if (piece == null || piece.IsSnapped) return false;
            if (piece.Data != null && piece.Data.species == WoodSpecies.Verre) return false;
            return true;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            WoodCuttingSettings settings = WoodCuttingSettings.Instance;
            bool freeMode = settings != null && settings.currentMode == WoodCuttingMode.TailleLibre;

            if (actionTag == "thickness")
            {
                if (!freeMode) return "MODE PRESET (OPTIONS)";
                return $"EPAISSEUR : {Mathf.RoundToInt(settings.freePlanerThicknessCm)} cm [E]";
            }
            if (actionTag == "mode") return OutputAsBeam ? "SORTIE : POUTRE [E]" : "SORTIE : 2x PLANCHES [E]";
            if (heldWood != null && IsPlaneable(heldWood))
            {
                if (heldWood.pieceType == WoodPieceType.BoisMassifBrut)
                    return OutputAsBeam ? "RABOTER MASSIF -> POUTRE [E]" : "RABOTER MASSIF -> 2x PLANCHES [E]";
                return $"RABOTER & CALIBRER {heldWood.GetDisplayLabel().ToUpperInvariant()} [E]";
            }
            return IsRunning ? "ARRETER RABOTEUSE [E]" : "ALLUMER RABOTEUSE [E]";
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
                    ToggleOutputMode();
                }
                return true;
            }

            if (actionTag == "mode")
            {
                ToggleOutputMode();
                return true;
            }

            if (heldWood != null && IsPlaneable(heldWood) && !IsPlaning)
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
            if (rawPiece == null || IsPlaning || !IsPlaneable(rawPiece)) return;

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

            if (_activeRawPiece == null) return;

            WoodData srcData = _activeRawPiece.GetComponent<WoodData>();
            WoodCuttingSettings settings = WoodCuttingSettings.Instance;
            bool freeMode = settings != null && settings.currentMode == WoodCuttingMode.TailleLibre;

            if (_activeRawPiece.pieceType == WoodPieceType.BoisMassifBrut)
            {
                GameObject outPrefab = OutputAsBeam ? poutreCarreePrefab : plancheLonguePrefab;
                int count = OutputAsBeam ? 1 : 2; // Un bois massif donne 2 planches calibrees ou 1 poutre!
                if (outPrefab != null)
                {
                    for (int i = 0; i < count; i++)
                    {
                        Vector3 outPos = transform.TransformPoint(new Vector3(0.45f, 0.94f + i * 0.045f, (i - (count - 1) * 0.5f) * 0.16f));
                        GameObject result = Instantiate(outPrefab, outPos, transform.rotation);
                        result.name = $"{outPrefab.name}_Rabote_{i + 1}";

                        WoodData dstData = result.GetComponent<WoodData>();
                        if (dstData == null) dstData = result.AddComponent<WoodData>();
                        if (srcData != null) dstData.CopyMetadataFrom(srcData);
                        dstData.AdvanceState(WoodState.Rabote);
                        WoodCraftPiece outWcp = result.GetComponent<WoodCraftPiece>();
                        if (outWcp != null)
                        {
                            outWcp.MarkAsCraftedForCurrentStep();
                            RedCutGuideVisualizer.Instance?.NotifyCutValidatedOnWood(outWcp);
                        }

                        if (freeMode)
                        {
                            float targetCm = Mathf.Clamp(settings.freePlanerThicknessCm, 1f, 10f);
                            // Rabote les sommets sans JAMAIS ecraser transform.localScale (reste Vector3.one)
                            TrueMeshSlicer3D.ModifyVerticesInToolVolume(
                                result,
                                result.transform.position + Vector3.up * 0.04f,
                                Vector3.up,
                                WoodCarveToolAction.HandPlaneShave);
                            dstData.isCustomSized = true;
                            dstData.customThicknessCm = targetCm;
                        }
                    }
                    Destroy(_activeRawPiece.gameObject);
                }
            }
            else
            {
                // Toute autre planche/poutre/panneau est calibree & lissee sur ses sommets (localScale reste Vector3.one)!
                TrueMeshSlicer3D.ModifyVerticesInToolVolume(
                    _activeRawPiece.gameObject,
                    _activeRawPiece.transform.position + Vector3.up * 0.04f,
                    Vector3.up,
                    WoodCarveToolAction.HandPlaneShave);
                WoodData wd = srcData != null ? srcData : _activeRawPiece.gameObject.AddComponent<WoodData>();
                wd.AdvanceState(WoodState.Rabote);
                _activeRawPiece.MarkAsCraftedForCurrentStep();
                RedCutGuideVisualizer.Instance?.NotifyCutValidatedOnWood(_activeRawPiece);
                if (freeMode)
                {
                    wd.isCustomSized = true;
                    wd.customThicknessCm = Mathf.Clamp(settings.freePlanerThicknessCm, 1f, 10f);
                }
                if (_activeRawPiece.Rb != null) _activeRawPiece.Rb.isKinematic = false;
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.8f);
            BlueprintGuidanceSystem.Instance?.NotifyMachineStepPerformed("Raboteuse", OutputAsBeam ? WoodPieceType.PoutreCarree : WoodPieceType.PlancheLongue);
            _activeRawPiece = null;
        }

        public void UpdateModeLabel()
        {
            WoodCuttingSettings settings = WoodCuttingSettings.Instance;
            bool freeMode = settings != null && settings.currentMode == WoodCuttingMode.TailleLibre;
            float thicknessCm = settings != null ? settings.freePlanerThicknessCm : 3f;

            if (thicknessWheelVisual != null)
                thicknessWheelVisual.localRotation = _wheelBaseRot * Quaternion.Euler(0f, 0f, -thicknessCm * 36f);

            if (modeLabelMesh != null)
            {
                string tag = IsBlueprintGuided ? " [PLAN]" : "";
                if (freeMode)
                    modeLabelMesh.text = $"RABOTEUSE{tag}\nEP : {Mathf.RoundToInt(thicknessCm)} cm";
                else
                    modeLabelMesh.text = OutputAsBeam ? $"RABOTEUSE{tag}\n-> POUTRE" : $"RABOTEUSE{tag}\n-> 2x PLANCHES";
            }
        }

        private void BuildGuideBar()
        {
            _guideBar = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _guideBar.name = "PlanerBlueprintGuide";
            Destroy(_guideBar.GetComponent<Collider>());
            _guideBar.transform.SetParent(transform, false);
            _guideBar.transform.localPosition = new Vector3(0f, 0.92f, 0f);
            _guideBar.transform.localScale = new Vector3(1.10f, 0.006f, 0.28f);
            Shader s = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s != null)
            {
                Material m = new Material(s) { enableInstancing = true };
                m.SetColor("_BaseColor", new Color(0.20f, 0.95f, 0.55f, 0.55f));
                _guideBar.GetComponent<Renderer>().sharedMaterial = m;
            }
            _guideBar.SetActive(false);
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
            main.maxParticles = 28;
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

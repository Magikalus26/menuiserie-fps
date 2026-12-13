using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Fraiseuse CNC Multi-Axes 3 axes :
    /// Compatible toutes essences et panneaux (Pin, Chene, Hetre, Noyer, Erable, Bouleau,
    /// Bois exotique, Contreplaque, Verre). Usine Rainure, Tenon-Mortaise, Motif Courbe ou Plateau Moule
    /// avec gabarit lumineux sur le plateau.
    /// </summary>
    public class CNCMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static CNCMachine Instance { get; private set; }

        [Header("Axes mobiles CNC")]
        public Transform portiqueX;       // CNC_Portique_X
        public Transform chariotY;        // CNC_Chariot_Y
        public Transform brocheZ;         // CNC_Broche_Z
        public Transform fraise;          // CNC_Fraise
        public Transform boutonStart;     // CNC_Bouton_Start
        public Transform selecteurMotif;  // CNC_Selecteur_Motif

        [Header("Plateau & Affichage 3D diegetique")]
        public Transform workpieceMountPoint;
        public TextMesh motifLabelMesh;

        [Header("Parametres d'usinage")]
        [SerializeField] private float cycleDuration = 2.6f;
        [SerializeField] private float spindleSpinSpeed = 2800f;

        public CNCMotif SelectedMotif { get; private set; } = CNCMotif.Rainure;
        public bool IsMachining { get; private set; }
        public bool IsBlueprintGuided { get; private set; }
        public WoodCraftPiece MountedPiece { get; private set; }

        private Vector3 _portiqueRestPos;
        private Vector3 _chariotRestPos;
        private Vector3 _brocheRestPos;
        private Quaternion _selectorBaseRot;
        private float _cycleTimer;
        private AudioSource _audioSource;
        private ParticleSystem _chipVfx;
        private GameObject _cncGuidePlate;

        private void Awake()
        {
            Instance = this;
            if (portiqueX == null) portiqueX = FindDeepChild(transform, "CNC_Portique_X");
            if (chariotY == null) chariotY = FindDeepChild(transform, "CNC_Chariot_Y");
            if (brocheZ == null) brocheZ = FindDeepChild(transform, "CNC_Broche_Z");
            if (fraise == null) fraise = FindDeepChild(transform, "CNC_Fraise");
            if (boutonStart == null) boutonStart = FindDeepChild(transform, "CNC_Bouton_Start");
            if (selecteurMotif == null) selecteurMotif = FindDeepChild(transform, "CNC_Selecteur_Motif");

            if (portiqueX != null) _portiqueRestPos = portiqueX.localPosition;
            if (chariotY != null) _chariotRestPos = chariotY.localPosition;
            if (brocheZ != null) _brocheRestPos = brocheZ.localPosition;
            if (selecteurMotif != null) _selectorBaseRot = selecteurMotif.localRotation;

            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.spatialBlend = 1f;
            _audioSource.loop = true;
            _audioSource.volume = 0.42f;
            _audioSource.playOnAwake = false;

            SetupLightParticles();
            BuildGuidePlate();
        }

        private void Start()
        {
            if (WoodCuttingSettings.Instance != null)
                WoodCuttingSettings.Instance.OnSettingsChanged += UpdateMotifLabel;
            UpdateMotifLabel();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
            if (WoodCuttingSettings.Instance != null)
                WoodCuttingSettings.Instance.OnSettingsChanged -= UpdateMotifLabel;
        }

        public void SetBlueprintGuidance(bool active, CNCMotif motif = CNCMotif.Rainure)
        {
            IsBlueprintGuided = active;
            if (active) SelectedMotif = motif;
            if (_cncGuidePlate != null) _cncGuidePlate.SetActive(active);
            UpdateMotifLabel();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "motif") return $"MOTIF CNC : {GetMotifShortName(SelectedMotif)} [E]";
            if (actionTag == "start") return IsMachining ? "USINAGE CNC..." : $"LANCER CNC ({GetMotifShortName(SelectedMotif)}) [E]";
            if (heldWood != null && MountedPiece == null)
                return $"POSER & USINER ({GetMotifShortName(SelectedMotif)}) [E]";
            if (MountedPiece != null && !IsMachining) return "LANCER CNC [E]";
            return $"CNC 3 AXES ({GetMotifShortName(SelectedMotif)}) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "motif")
            {
                CycleMotif();
                return true;
            }

            if (heldWood != null && MountedPiece == null && !IsMachining)
            {
                if (MountPiece(player, heldWood))
                {
                    StartMachining();
                    return true;
                }
            }

            if (actionTag == "start" || MountedPiece != null)
            {
                if (!IsMachining && MountedPiece != null)
                {
                    StartMachining();
                    return true;
                }
            }

            CycleMotif();
            return true;
        }

        public void CycleMotif()
        {
            if (IsMachining) return;
            SelectedMotif = (CNCMotif)(((int)SelectedMotif + 1) % 4);
            if (selecteurMotif != null)
                selecteurMotif.localRotation = _selectorBaseRot * Quaternion.Euler(0f, 0f, -35f * (int)SelectedMotif);
            UpdateMotifLabel();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.7f);
        }

        public bool MountPiece(FPSInteractionController player, WoodCraftPiece piece)
        {
            if (piece == null || MountedPiece != null || piece.IsSnapped) return false;

            player?.ReleaseIfHolding(piece.gameObject);
            MountedPiece = piece;
            if (piece.Rb != null)
            {
                piece.Rb.isKinematic = true;
                piece.Rb.linearVelocity = Vector3.zero;
                piece.Rb.angularVelocity = Vector3.zero;
            }

            Vector3 mountPos = workpieceMountPoint != null
                ? workpieceMountPoint.position
                : transform.TransformPoint(new Vector3(0f, 0.89f, 0f));
            piece.transform.SetPositionAndRotation(mountPos, transform.rotation);

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, mountPos, 0.7f);
            return true;
        }

        public void StartMachining()
        {
            if (IsMachining || MountedPiece == null) return;
            IsMachining = true;
            _cycleTimer = 0f;

            _audioSource.clip = WorkshopAudioSynthesizer.DrillLoopClip;
            _audioSource.pitch = 1.35f;
            _audioSource.Play();

            if (_chipVfx != null) _chipVfx.Play();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.8f);
        }

        public void CompleteImmediateForTest()
        {
            if (IsMachining) FinishMachining();
        }

        private void Update()
        {
            if (!IsMachining) return;

            float dustSpd = DustExtractorMachine.CurrentSpeedMultiplier;
            DustExtractorMachine.NotifyMachiningWork(Time.deltaTime);
            _cycleTimer += Time.deltaTime * dustSpd;
            float t = Mathf.Clamp01(_cycleTimer / cycleDuration);

            float targetX = 0f;
            float targetZ = 0f;
            float plungeY = -0.10f;

            switch (SelectedMotif)
            {
                case CNCMotif.Rainure:
                    targetX = Mathf.Lerp(-0.30f, 0.30f, t);
                    targetZ = 0f;
                    break;
                case CNCMotif.Mortaise:
                case CNCMotif.PlateauMoule:
                    float seg = t * 4f;
                    if (seg < 1f) { targetX = Mathf.Lerp(-0.26f, 0.26f, seg); targetZ = -0.16f; }
                    else if (seg < 2f) { targetX = 0.26f; targetZ = Mathf.Lerp(-0.16f, 0.16f, seg - 1f); }
                    else if (seg < 3f) { targetX = Mathf.Lerp(0.26f, -0.26f, seg - 2f); targetZ = 0.16f; }
                    else { targetX = -0.26f; targetZ = Mathf.Lerp(0.16f, -0.16f, seg - 3f); }
                    break;
                case CNCMotif.DecoupeCourbe:
                    targetX = Mathf.Lerp(-0.32f, 0.32f, t);
                    targetZ = Mathf.Sin(t * Mathf.PI * 3f) * 0.18f;
                    break;
            }

            if (portiqueX != null)
                portiqueX.localPosition = _portiqueRestPos + new Vector3(targetX, 0f, 0f);
            if (chariotY != null)
                chariotY.localPosition = _chariotRestPos + new Vector3(0f, 0f, targetZ);
            if (brocheZ != null)
            {
                float zCurve = Mathf.Sin(t * Mathf.PI) > 0.08f ? plungeY : 0f;
                brocheZ.localPosition = _brocheRestPos + new Vector3(0f, zCurve, 0f);
            }
            if (fraise != null)
            {
                fraise.Rotate(Vector3.up, spindleSpinSpeed * Time.deltaTime, Space.Self);
                if (_chipVfx != null) _chipVfx.transform.position = fraise.position + Vector3.down * 0.05f;
            }

            if (t >= 1f)
                FinishMachining();
        }

        private void FinishMachining()
        {
            IsMachining = false;
            if (_audioSource != null) _audioSource.Stop();
            if (_chipVfx != null) _chipVfx.Stop(true, ParticleSystemStopBehavior.StopEmitting);

            if (portiqueX != null) portiqueX.localPosition = _portiqueRestPos;
            if (chariotY != null) chariotY.localPosition = _chariotRestPos;
            if (brocheZ != null) brocheZ.localPosition = _brocheRestPos;

            if (MountedPiece != null)
            {
                WoodData data = MountedPiece.GetComponent<WoodData>();
                if (data == null) data = MountedPiece.gameObject.AddComponent<WoodData>();
                data.MarkCncMachined(SelectedMotif);
                if (SelectedMotif == CNCMotif.PlateauMoule)
                {
                    MountedPiece.pieceType = WoodPieceType.PlateauMoule;
                    MountedPiece.shapedProfileTag = "PlateauMoule";
                }

                WoodCuttingSettings settings = WoodCuttingSettings.Instance;
                bool freeMode = settings != null && settings.currentMode == WoodCuttingMode.TailleLibre;
                float lengthScale = freeMode ? Mathf.Clamp(settings.freeCutLengthMeters / 0.60f, 0.45f, 1.5f) : 1f;
                float angleDeg = freeMode ? settings.freeCutAngleDegrees : 0f;
                if (freeMode)
                {
                    data.isCustomSized = true;
                    data.customLengthM = settings.freeCutLengthMeters;
                    data.customCutAngleDeg = angleDeg;
                }
                AddMachinedVisualGroove(MountedPiece.transform, SelectedMotif, lengthScale, angleDeg);
                RealWoodCarvingMesh carv = MountedPiece.GetComponent<RealWoodCarvingMesh>();
                if (carv == null) carv = MountedPiece.gameObject.AddComponent<RealWoodCarvingMesh>();
                carv.CarveAtWorldPoint(MountedPiece.transform.position, Vector3.up, WoodCarveToolAction.CncGroove);

                if (MountedPiece.Rb != null)
                    MountedPiece.Rb.isKinematic = false;

                BlueprintGuidanceSystem.Instance?.NotifyMachineStepPerformed("FraiseuseCNC", MountedPiece.pieceType);
                MountedPiece = null;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.65f);
            }
        }

        private void BuildGuidePlate()
        {
            _cncGuidePlate = GameObject.CreatePrimitive(PrimitiveType.Cube);
            _cncGuidePlate.name = "CNCBlueprintGuide";
            Destroy(_cncGuidePlate.GetComponent<Collider>());
            _cncGuidePlate.transform.SetParent(transform, false);
            _cncGuidePlate.transform.localPosition = new Vector3(0f, 0.90f, 0f);
            _cncGuidePlate.transform.localScale = new Vector3(0.70f, 0.006f, 0.44f);
            Shader s = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s != null)
            {
                Material m = new Material(s) { enableInstancing = true };
                m.SetColor("_BaseColor", new Color(0.18f, 0.85f, 1.0f, 0.48f));
                _cncGuidePlate.GetComponent<Renderer>().sharedMaterial = m;
            }
            _cncGuidePlate.SetActive(false);
        }

        private static void AddMachinedVisualGroove(Transform piece, CNCMotif motif, float lengthScale = 1f, float angleDeg = 0f)
        {
            if (piece.Find("MachinedDetail_CNC") != null) return;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material grooveMat = new Material(lit) { name = "Mat_CNC_Groove", enableInstancing = true };
            grooveMat.SetColor("_BaseColor", new Color(0.22f, 0.14f, 0.08f, 1f));

            GameObject groove = GameObject.CreatePrimitive(PrimitiveType.Cube);
            groove.name = "MachinedDetail_CNC";
            Destroy(groove.GetComponent<Collider>());
            groove.transform.SetParent(piece, false);
            groove.transform.localPosition = new Vector3(0f, 0.016f, 0f);
            groove.transform.localRotation = Quaternion.Euler(0f, angleDeg, 0f);
            Vector3 baseScale = motif == CNCMotif.Rainure
                ? new Vector3(0.56f, 0.004f, 0.028f)
                : (motif == CNCMotif.Mortaise ? new Vector3(0.32f, 0.004f, 0.22f) : new Vector3(0.54f, 0.004f, 0.36f));
            groove.transform.localScale = new Vector3(baseScale.x * lengthScale, baseScale.y, baseScale.z);
            groove.GetComponent<Renderer>().sharedMaterial = grooveMat;
        }

        private void UpdateMotifLabel()
        {
            if (motifLabelMesh == null) return;
            string tag = IsBlueprintGuided ? " [PLAN]" : "";
            WoodCuttingSettings settings = WoodCuttingSettings.Instance;
            if (settings != null && settings.currentMode == WoodCuttingMode.TailleLibre)
            {
                motifLabelMesh.text = $"CNC 3 AXES{tag}\n{GetMotifShortName(SelectedMotif)} {Mathf.RoundToInt(settings.freeCutLengthMeters * 100f)}cm";
            }
            else
            {
                motifLabelMesh.text = $"CNC 3 AXES{tag}\n{GetMotifShortName(SelectedMotif)}";
            }
        }

        private static string GetMotifShortName(CNCMotif m)
        {
            switch (m)
            {
                case CNCMotif.Rainure: return "RAINURE VITRE";
                case CNCMotif.Mortaise: return "TENON-MORTAISE";
                case CNCMotif.DecoupeCourbe: return "MOTIF SCULPTE";
                case CNCMotif.PlateauMoule: return "PLATEAU MOULE";
                default: return "USINAGE";
            }
        }

        private void SetupLightParticles()
        {
            GameObject go = new GameObject("CNC_ChipsVFX");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0.90f, 0f);

            _chipVfx = go.AddComponent<ParticleSystem>();
            _chipVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _chipVfx.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = 30;
            main.startLifetime = 0.4f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.008f, 0.018f);
            main.startColor = new Color(0.84f, 0.68f, 0.44f, 1f);
            main.gravityModifier = 1.1f;

            var em = _chipVfx.emission;
            em.rateOverTime = 24f;

            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
            Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s != null)
            {
                Material m = new Material(s);
                m.SetColor("_BaseColor", new Color(0.84f, 0.68f, 0.44f, 1f));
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

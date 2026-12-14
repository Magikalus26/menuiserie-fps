using UnityEngine;

namespace MenuiserieFPS
{
    public enum LatheTurnProfile
    {
        PiedTourne = 0,       // 1x Pied_Tourne_Rond (pied de table/chaise)
        BarreauxChaiseX2 = 1, // 2x Barreau_Tourne (barreaux de dossier)
        ColonneDeco = 2       // 1x Colonne tournee decorative (bonus qualite)
    }

    /// <summary>
    /// Tour a Bois horizontal universel :
    /// Façonne n'importe quelle poutre, tasseau, planche ou bois massif en Pied Tourne,
    /// 2x Barreaux de chaise ou Colonne decorative avec gabarit visuel lumineux et copeaux VFX.
    /// </summary>
    public class WoodLatheMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static WoodLatheMachine Instance { get; private set; }

        [Header("Pieces mobiles & Prefabs resultat")]
        public Transform latheChuck;       // Tour_Mandrin
        public Transform tailstock;        // Tour_ContrePointe
        public GameObject piedTournePrefab;
        public GameObject barreauTournePrefab;
        public TextMesh profileLabelMesh;

        [Header("Parametres de tournage")]
        [SerializeField] private float spinSpeed = 1900f;
        [SerializeField] private float turnDuration = 2.0f;

        public bool IsTurning { get; private set; }
        public LatheTurnProfile TurnProfile { get; private set; } = LatheTurnProfile.PiedTourne;
        public bool IsBlueprintGuided { get; private set; }
        public WoodCraftPiece MountedBeam { get; private set; }

        private Vector3 _tailstockOpenPos;
        private Vector3 _tailstockClampedPos;
        private float _turnTimer;
        private AudioSource _audioSource;
        private ParticleSystem _shavingsVfx;
        private GameObject _templateGuide;

        private void Awake()
        {
            Instance = this;
            if (latheChuck == null) latheChuck = FindDeepChild(transform, "Tour_Mandrin");
            if (tailstock == null) tailstock = FindDeepChild(transform, "Tour_ContrePointe");
            if (tailstock != null)
            {
                _tailstockOpenPos = tailstock.localPosition;
                _tailstockClampedPos = _tailstockOpenPos + new Vector3(-0.08f, 0f, 0f);
            }

            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.spatialBlend = 1f;
            _audioSource.loop = true;
            _audioSource.volume = 0.42f;
            _audioSource.playOnAwake = false;

            SetupShavingsParticles();
            BuildTemplateGuide();
            RefreshLabel();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void CycleProfile()
        {
            TurnProfile = (LatheTurnProfile)(((int)TurnProfile + 1) % 3);
            RefreshLabel();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.65f);
        }

        public void SetBlueprintGuidance(bool active, LatheTurnProfile profile = LatheTurnProfile.PiedTourne)
        {
            IsBlueprintGuided = active;
            if (active) TurnProfile = profile;
            if (_templateGuide != null) _templateGuide.SetActive(active);
            RefreshLabel();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "profile") return $"GABARIT TOUR : {GetProfileLabel()} [E]";
            if (IsTurning) return "TOURNAGE EN COURS...";
            if (heldWood != null && IsTurnable(heldWood) && MountedBeam == null)
                return $"TOURNER -> {GetProfileLabel()} [E]";
            if (MountedBeam != null) return "LANCER TOURNAGE [E]";
            return $"CHANGER GABARIT ({GetProfileLabel()}) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (IsTurning) return false;

            if (actionTag == "profile")
            {
                CycleProfile();
                return true;
            }

            if (heldWood != null && IsTurnable(heldWood) && MountedBeam == null)
            {
                MountAndStartTurning(player, heldWood);
                return true;
            }

            if (MountedBeam != null)
            {
                StartTurning();
                return true;
            }

            CycleProfile();
            return true;
        }

        private static bool IsTurnable(WoodCraftPiece piece)
        {
            if (piece == null || piece.IsSnapped) return false;
            if (piece.Data != null && piece.Data.species == WoodSpecies.Verre) return false;
            return true;
        }

        public void MountAndStartTurning(FPSInteractionController player, WoodCraftPiece beam)
        {
            if (beam == null || IsTurning || !IsTurnable(beam)) return;
            player?.ReleaseIfHolding(beam.gameObject);

            MountedBeam = beam;
            if (beam.Rb != null)
            {
                beam.Rb.isKinematic = true;
                beam.Rb.linearVelocity = Vector3.zero;
                beam.Rb.angularVelocity = Vector3.zero;
            }

            Vector3 center = transform.TransformPoint(new Vector3(0f, 1.03f, 0f));
            beam.transform.SetPositionAndRotation(center, transform.rotation);

            if (tailstock != null)
                tailstock.localPosition = _tailstockClampedPos;

            StartTurning();
        }

        public void StartTurning()
        {
            if (MountedBeam == null || IsTurning) return;
            IsTurning = true;
            _turnTimer = 0f;

            _audioSource.clip = WorkshopAudioSynthesizer.DrillLoopClip;
            _audioSource.pitch = 1.15f;
            _audioSource.Play();

            if (_shavingsVfx != null) _shavingsVfx.Play();
        }

        public void CompleteImmediateForTest()
        {
            if (IsTurning) FinishTurning();
        }

        private void Update()
        {
            if (!IsTurning) return;

            _turnTimer += Time.deltaTime;
            float t = Mathf.Clamp01(_turnTimer / turnDuration);

            if (latheChuck != null)
                latheChuck.Rotate(Vector3.right, spinSpeed * Time.deltaTime, Space.Self);

            if (MountedBeam != null)
            {
                MountedBeam.transform.Rotate(Vector3.right, spinSpeed * Time.deltaTime, Space.Self);
                // Conserve strictement transform.localScale == Vector3.one (jamais d'ecrasement global d'echelle!)
            }

            if (t >= 1f)
                FinishTurning();
        }

        private void FinishTurning()
        {
            IsTurning = false;
            if (_audioSource != null) _audioSource.Stop();
            if (_shavingsVfx != null) _shavingsVfx.Stop(true, ParticleSystemStopBehavior.StopEmitting);
            if (tailstock != null) tailstock.localPosition = _tailstockOpenPos;

            if (MountedBeam == null) return;

            WoodData srcData = MountedBeam.GetComponent<WoodData>();
            GameObject outPrefab = TurnProfile == LatheTurnProfile.BarreauxChaiseX2 && barreauTournePrefab != null
                ? barreauTournePrefab
                : piedTournePrefab;

            int count = TurnProfile == LatheTurnProfile.BarreauxChaiseX2 ? 2 : 1;
            WoodPieceType outType = TurnProfile == LatheTurnProfile.BarreauxChaiseX2
                ? WoodPieceType.BarreauTourne
                : WoodPieceType.PiedTourneRond;

            if (outPrefab != null && TurnProfile != LatheTurnProfile.ColonneDeco)
            {
                for (int i = 0; i < count; i++)
                {
                    Vector3 spawnPos = transform.TransformPoint(new Vector3((i - (count - 1) * 0.5f) * 0.16f, 1.12f, -0.18f));
                    GameObject leg = Instantiate(outPrefab, spawnPos, Quaternion.identity);
                    leg.transform.localScale = Vector3.one;
                    leg.name = outPrefab.name;

                    WoodCraftPiece wcp = leg.GetComponent<WoodCraftPiece>();
                    if (wcp == null) wcp = leg.AddComponent<WoodCraftPiece>();
                    wcp.pieceType = outType;
                    wcp.shapedProfileTag = outType.ToString();

                    WoodData dstData = leg.GetComponent<WoodData>();
                    if (dstData == null) dstData = leg.AddComponent<WoodData>();
                    if (srcData != null) dstData.CopyMetadataFrom(srcData);
                    dstData.isTurned = true;
                    dstData.AdvanceState(WoodState.Usine);
                    wcp.MarkAsCraftedForCurrentStep();
                    RedCutGuideVisualizer.Instance?.NotifyCutValidatedOnWood(wcp);
                }

                Destroy(MountedBeam.gameObject);
                MountedBeam = null;
                BlueprintGuidanceSystem.Instance?.NotifyMachineStepPerformed("TourABois", outType);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.65f);
            }
            else
            {
                // Tournage direct sur les sommets reels du maillage sans JAMAIS toucher localScale (reste Vector3.one)
                TrueMeshSlicer3D.ModifyVerticesInToolVolume(
                    MountedBeam.gameObject,
                    MountedBeam.transform.position,
                    MountedBeam.transform.right,
                    WoodCarveToolAction.LatheTurn);
                MountedBeam.pieceType = WoodPieceType.PiedTourneRond;
                MountedBeam.shapedProfileTag = "ColonneTournee";
                WoodData dstData = srcData != null ? srcData : MountedBeam.gameObject.AddComponent<WoodData>();
                dstData.isTurned = true;
                dstData.isMoldedEdge = true;
                dstData.AdvanceState(WoodState.Usine);
                MountedBeam.MarkAsCraftedForCurrentStep();
                RedCutGuideVisualizer.Instance?.NotifyCutValidatedOnWood(MountedBeam);
                if (MountedBeam.Rb != null) MountedBeam.Rb.isKinematic = false;
                MountedBeam = null;
                BlueprintGuidanceSystem.Instance?.NotifyMachineStepPerformed("TourABois", WoodPieceType.PiedTourneRond);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.65f);
            }
        }

        private void BuildTemplateGuide()
        {
            _templateGuide = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            _templateGuide.name = "LatheTemplateGuide";
            Destroy(_templateGuide.GetComponent<Collider>());
            _templateGuide.transform.SetParent(transform, false);
            _templateGuide.transform.localPosition = new Vector3(0f, 1.03f, 0f);
            _templateGuide.transform.localRotation = Quaternion.Euler(0f, 0f, 90f);
            _templateGuide.transform.localScale = new Vector3(0.09f, 0.42f, 0.09f);
            Shader s = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s != null)
            {
                Material m = new Material(s) { enableInstancing = true };
                m.SetColor("_BaseColor", new Color(0.20f, 0.92f, 1.0f, 0.48f));
                _templateGuide.GetComponent<Renderer>().sharedMaterial = m;
            }
            _templateGuide.SetActive(false);
        }

        private void RefreshLabel()
        {
            if (profileLabelMesh != null)
            {
                string tag = IsBlueprintGuided ? " [PLAN]" : "";
                profileLabelMesh.text = $"TOUR A BOIS{tag}\n{GetProfileLabel()}";
            }
        }

        private string GetProfileLabel()
        {
            return TurnProfile == LatheTurnProfile.PiedTourne ? "PIED TOURNE"
                 : (TurnProfile == LatheTurnProfile.BarreauxChaiseX2 ? "2x BARREAUX CHAISE" : "COLONNE DECO");
        }

        private void SetupShavingsParticles()
        {
            GameObject go = new GameObject("Lathe_ShavingsVFX");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 1.03f, -0.05f);

            _shavingsVfx = go.AddComponent<ParticleSystem>();
            _shavingsVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _shavingsVfx.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = 28;
            main.startLifetime = 0.45f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.7f, 1.6f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.010f, 0.022f);
            main.startColor = new Color(0.84f, 0.66f, 0.46f, 1f);
            main.gravityModifier = 1.1f;

            var em = _shavingsVfx.emission;
            em.rateOverTime = 24f;

            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
            Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s != null)
            {
                Material m = new Material(s);
                m.SetColor("_BaseColor", new Color(0.84f, 0.66f, 0.46f, 1f));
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

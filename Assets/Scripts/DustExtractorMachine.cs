using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Aspirateur a copeaux relie aux machines d'atelier (Aspirateur_Copeaux) :
    /// - Allume : aspire la sciure en continu, garde les machines a 100 % de vitesse (1.0x).
    /// - Eteint : la sciure s'accumule pendant l'usinage, fait apparaitre un tas de sciure visible
    ///   et ralentit progressivement la vitesse des machines jusqu'a 0.45x !
    /// </summary>
    public class DustExtractorMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static DustExtractorMachine Instance { get; private set; }

        [Header("Sous-pieces & Affichage")]
        public Transform turbinePart; // Aspirateur_Turbine
        public Transform sawdustPileVisual;
        public TextMesh statusLabelMesh;

        [Header("Parametres d'encrassement")]
        [SerializeField] private float accumulationRate = 0.22f;
        [SerializeField] private float cleanRate = 0.55f;

        public bool IsRunning { get; private set; }
        [Range(0f, 1f)] public float SawdustLevel { get; private set; }

        private AudioSource _audio;

        /// <summary>
        /// Multiplicateur de vitesse global des machines de l'atelier (1.0 quand propre, jusqu'a 0.45 quand encrasse).
        /// </summary>
        public static float CurrentSpeedMultiplier
        {
            get
            {
                if (Instance == null || !Instance.gameObject.activeInHierarchy)
                    return 1.0f;
                return Mathf.Lerp(1.0f, 0.45f, Instance.SawdustLevel);
            }
        }

        public static void NotifyMachiningWork(float deltaTime)
        {
            if (Instance == null || !Instance.gameObject.activeInHierarchy) return;
            Instance.RecordMachiningDust(deltaTime);
        }

        private void Awake()
        {
            Instance = this;
            if (turbinePart == null) turbinePart = FindDeepChild(transform, "Aspirateur_Turbine");
            _audio = gameObject.AddComponent<AudioSource>();
            _audio.spatialBlend = 1f;
            _audio.loop = true;
            _audio.volume = 0.30f;
            _audio.playOnAwake = false;
        }

        private void Start()
        {
            RefreshVisuals();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            int pct = Mathf.RoundToInt(SawdustLevel * 100f);
            return IsRunning ? $"ARRETER ASPIRATEUR (SCIURE {pct}%)" : $"ALLUMER ASPIRATEUR (SCIURE {pct}%)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            SetRunning(!IsRunning);
            return true;
        }

        public void SetRunning(bool running)
        {
            IsRunning = running;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.75f);
            if (IsRunning)
            {
                _audio.clip = WorkshopAudioSynthesizer.SawLoopClip;
                _audio.pitch = 0.55f;
                _audio.Play();
            }
            else
            {
                _audio.Stop();
            }
            RefreshVisuals();
        }

        public void RecordMachiningDust(float dt)
        {
            if (IsRunning) return;
            SawdustLevel = Mathf.Clamp01(SawdustLevel + accumulationRate * dt);
            RefreshVisuals();
        }

        private void Update()
        {
            if (!IsRunning) return;

            if (turbinePart != null)
                turbinePart.Rotate(Vector3.right, 1600f * Time.deltaTime, Space.Self);

            if (SawdustLevel > 0f)
            {
                SawdustLevel = Mathf.Clamp01(SawdustLevel - cleanRate * Time.deltaTime);
                RefreshVisuals();
            }
        }

        private void RefreshVisuals()
        {
            if (sawdustPileVisual != null)
            {
                bool show = SawdustLevel > 0.05f;
                sawdustPileVisual.gameObject.SetActive(show);
                if (show)
                {
                    float s = Mathf.Lerp(0.3f, 1.35f, SawdustLevel);
                    sawdustPileVisual.localScale = new Vector3(s, s * 0.35f, s);
                }
            }

            if (statusLabelMesh != null)
            {
                int pct = Mathf.RoundToInt(SawdustLevel * 100f);
                int spd = Mathf.RoundToInt(CurrentSpeedMultiplier * 100f);
                statusLabelMesh.text = IsRunning
                    ? $"ASPIRATEUR : ON\nSCIURE {pct}% | VIT {spd}%"
                    : $"ASPIRATEUR : OFF\nSCIURE {pct}% | VIT {spd}%";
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

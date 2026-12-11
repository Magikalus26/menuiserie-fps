using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Degauchisseuse-Raboteuse :
    /// Transforme un Bois_Massif_Brut en Planche_Longue ou Poutre_Carree propre et rabotee
    /// en passant la piece sur la table avec l'arbre porte-lames (Raboteuse_Arbre) en rotation.
    /// </summary>
    public class PlanerMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        [Header("Pieces mobiles & Prefabs de sortie")]
        public Transform cutterShaft; // Raboteuse_Arbre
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
        private AudioSource _audioSource;
        private ParticleSystem _shavingsVfx;

        private void Awake()
        {
            cutterShaft = cutterShaft ?? FindDeepChild(transform, "Raboteuse_Arbre");
            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.spatialBlend = 1f;
            _audioSource.loop = true;
            _audioSource.volume = 0.45f;
            _audioSource.playOnAwake = false;

            SetupShavingsParticles();
            UpdateModeLabel();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "mode") return OutputAsBeam ? "SORTIE : POUTRE" : "SORTIE : PLANCHE";
            if (heldWood != null && heldWood.pieceType == WoodPieceType.BoisMassifBrut)
                return OutputAsBeam ? "RABOTER -> POUTRE" : "RABOTER -> PLANCHE";
            return IsRunning ? "ARRETER RABOT" : "ALLUMER RABOT";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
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
                _feedTimer += Time.deltaTime;
                float t = Mathf.Clamp01(_feedTimer / feedDuration);
                Vector3 localPos = new Vector3(Mathf.Lerp(-0.50f, 0.50f, t), 0.91f, 0f);
                _activeRawPiece.transform.SetPositionAndRotation(transform.TransformPoint(localPos), transform.rotation);

                if (t >= 1f)
                    CompletePlaning();
            }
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

                Destroy(_activeRawPiece.gameObject);
                _activeRawPiece = null;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, outPos, 0.8f);
            }
        }

        private void UpdateModeLabel()
        {
            if (modeLabelMesh != null)
                modeLabelMesh.text = OutputAsBeam ? "RABOTEUSE\n-> POUTRE" : "RABOTEUSE\n-> PLANCHE";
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

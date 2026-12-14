using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Ponceuse a Bande Stationnaire :
    /// Fait tourner le rouleau (Ponceuse_Rouleau) et defiler la bande abrasive (scroll UV).
    /// Passe une piece de bois sur la bande pour la passer a l'etat "Ponce" (augmente qualite et prix).
    /// </summary>
    public class BeltSanderMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        [Header("Pieces mobiles")]
        public Transform driveRoller;          // Ponceuse_Rouleau
        public Renderer sandingBeltRenderer;   // Ponceuse_Bande

        [Header("Parametres")]
        [SerializeField] private float rollerSpinSpeed = 900f;
        [SerializeField] private float beltUvSpeed = 2.2f;
        [SerializeField] private float sandDuration = 1.4f;

        public bool IsRunning { get; private set; }
        public bool IsSanding { get; private set; }

        private WoodCraftPiece _sandingPiece;
        private float _sandTimer;
        private Vector2 _uvOffset;
        private AudioSource _audioSource;
        private ParticleSystem _dustVfx;
        private Material _beltMatInstance;

        private void Awake()
        {
            driveRoller = driveRoller ?? FindDeepChild(transform, "Ponceuse_Rouleau");
            if (sandingBeltRenderer == null)
            {
                Transform beltTr = FindDeepChild(transform, "Ponceuse_Bande");
                if (beltTr != null) sandingBeltRenderer = beltTr.GetComponent<Renderer>();
            }
            if (sandingBeltRenderer != null)
                _beltMatInstance = sandingBeltRenderer.material;

            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.spatialBlend = 1f;
            _audioSource.loop = true;
            _audioSource.volume = 0.36f;
            _audioSource.playOnAwake = false;

            SetupDustParticles();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (IsSanding) return "PONCAGE...";
            if (heldWood != null) return "PONCER LA PIECE";
            return IsRunning ? "ARRETER PONCEUSE" : "ALLUMER PONCEUSE";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (heldWood != null && !IsSanding)
            {
                StartSanding(player, heldWood);
                return true;
            }

            SetRunning(!IsRunning);
            return true;
        }

        public void SetRunning(bool running)
        {
            IsRunning = running;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.7f);
            if (IsRunning)
            {
                _audioSource.clip = WorkshopAudioSynthesizer.SawLoopClip;
                _audioSource.pitch = 0.68f;
                _audioSource.Play();
            }
            else if (!IsSanding)
            {
                _audioSource.Stop();
            }
        }

        public void StartSanding(FPSInteractionController player, WoodCraftPiece piece)
        {
            if (piece == null || IsSanding) return;
            player?.ReleaseIfHolding(piece.gameObject);
            if (!IsRunning) SetRunning(true);

            IsSanding = true;
            _sandingPiece = piece;
            _sandTimer = 0f;

            if (piece.Rb != null)
            {
                piece.Rb.isKinematic = true;
                piece.Rb.linearVelocity = Vector3.zero;
            }

            if (_dustVfx != null) _dustVfx.Play();
        }

        private void Update()
        {
            if (IsRunning || IsSanding)
            {
                if (driveRoller != null)
                    driveRoller.Rotate(Vector3.forward, rollerSpinSpeed * Time.deltaTime, Space.Self);

                if (_beltMatInstance != null)
                {
                    _uvOffset.x = (_uvOffset.x + beltUvSpeed * Time.deltaTime) % 1f;
                    _beltMatInstance.mainTextureOffset = _uvOffset;
                }
            }

            if (IsSanding && _sandingPiece != null)
            {
                _sandTimer += Time.deltaTime;
                float t = Mathf.Clamp01(_sandTimer / sandDuration);
                float slideX = Mathf.Sin(t * Mathf.PI * 2f) * 0.16f;
                Vector3 pos = transform.TransformPoint(new Vector3(slideX, 0.92f, 0f));
                _sandingPiece.transform.SetPositionAndRotation(pos, transform.rotation);

                if (t >= 1f)
                    FinishSanding();
            }
        }

        private void FinishSanding()
        {
            IsSanding = false;
            if (_dustVfx != null) _dustVfx.Stop(true, ParticleSystemStopBehavior.StopEmitting);

            if (_sandingPiece != null)
            {
                VoxelWoodBlock vwb = VoxelWoodBlock.EnsureVoxelized(_sandingPiece.gameObject);
                if (vwb != null) vwb.PlaneSurfaceLayer(_sandingPiece.transform.up, layers: 1);

                WoodData data = _sandingPiece.GetComponent<WoodData>() ?? _sandingPiece.gameObject.AddComponent<WoodData>();
                data.AdvanceState(WoodState.Ponce);

                if (_sandingPiece.Rb != null)
                    _sandingPiece.Rb.isKinematic = false;

                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, _sandingPiece.transform.position, 0.55f);
                _sandingPiece = null;
            }
        }

        public void CompleteImmediateForTest()
        {
            if (IsSanding) FinishSanding();
        }

        private void SetupDustParticles()
        {
            GameObject go = new GameObject("Sander_DustVFX");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0.90f, 0f);

            _dustVfx = go.AddComponent<ParticleSystem>();
            _dustVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _dustVfx.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = 24; // <= 30 max iPhone 16e
            main.startLifetime = 0.5f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.4f, 1.0f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.014f, 0.028f);
            main.startColor = new Color(0.88f, 0.78f, 0.62f, 0.7f);
            main.gravityModifier = 0.25f;

            var em = _dustVfx.emission;
            em.rateOverTime = 20f;

            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
            Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s != null)
            {
                Material m = new Material(s);
                m.SetColor("_BaseColor", new Color(0.88f, 0.78f, 0.62f, 1f));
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

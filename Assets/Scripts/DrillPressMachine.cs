using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Perceuse a Colonne verticale :
    /// Descend le mandrin (Colonne_Mandrin) via le levier (Colonne_Levier) pour percer
    /// les trous d'assemblage precis requis sur les bois massifs (Chene, Erable, Noyer).
    /// </summary>
    public class DrillPressMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        [Header("Pieces mobiles")]
        public Transform feedLever;      // Colonne_Levier
        public Transform verticalChuck;  // Colonne_Mandrin

        [Header("Parametres de percage")]
        [SerializeField] private float plungeDepth = 0.14f;
        [SerializeField] private float drillDuration = 1.4f;
        [SerializeField] private float chuckSpinSpeed = 2400f;

        public bool IsDrilling { get; private set; }
        public WoodCraftPiece MountedPiece { get; private set; }

        private Vector3 _chuckRestPos;
        private Quaternion _leverRestRot;
        private float _drillTimer;
        private AudioSource _audioSource;
        private ParticleSystem _chipVfx;

        private void Awake()
        {
            feedLever = feedLever ?? FindDeepChild(transform, "Colonne_Levier");
            verticalChuck = verticalChuck ?? FindDeepChild(transform, "Colonne_Mandrin");
            if (verticalChuck != null) _chuckRestPos = verticalChuck.localPosition;
            if (feedLever != null) _leverRestRot = feedLever.localRotation;

            _audioSource = gameObject.AddComponent<AudioSource>();
            _audioSource.spatialBlend = 1f;
            _audioSource.loop = true;
            _audioSource.volume = 0.42f;
            _audioSource.playOnAwake = false;

            SetupChipsParticles();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (IsDrilling) return "PERCAGE...";
            if (heldWood != null && MountedPiece == null) return "PERCER PIECE";
            if (MountedPiece != null) return "DESCENDRE LEVIER";
            return "PERCEUSE COLONNE";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (IsDrilling) return false;

            if (heldWood != null && MountedPiece == null)
            {
                MountAndDrill(player, heldWood);
                return true;
            }

            if (MountedPiece != null)
            {
                StartDrilling();
                return true;
            }

            return false;
        }

        public void MountAndDrill(FPSInteractionController player, WoodCraftPiece piece)
        {
            if (piece == null || IsDrilling) return;
            player?.ReleaseIfHolding(piece.gameObject);

            MountedPiece = piece;
            if (piece.Rb != null)
            {
                piece.Rb.isKinematic = true;
                piece.Rb.linearVelocity = Vector3.zero;
                piece.Rb.angularVelocity = Vector3.zero;
            }

            Vector3 tablePos = transform.TransformPoint(new Vector3(0f, 0.90f, 0.10f));
            piece.transform.SetPositionAndRotation(tablePos, transform.rotation);
            StartDrilling();
        }

        public void StartDrilling()
        {
            if (MountedPiece == null || IsDrilling) return;
            IsDrilling = true;
            _drillTimer = 0f;

            _audioSource.clip = WorkshopAudioSynthesizer.DrillLoopClip;
            _audioSource.pitch = 1.05f;
            _audioSource.Play();

            if (_chipVfx != null) _chipVfx.Play();
        }

        private void Update()
        {
            if (!IsDrilling) return;

            _drillTimer += Time.deltaTime;
            float t = Mathf.Clamp01(_drillTimer / drillDuration);
            float plungeCurve = Mathf.Sin(t * Mathf.PI); // Descente fluide puis remontee

            if (verticalChuck != null)
            {
                verticalChuck.localPosition = _chuckRestPos + new Vector3(0f, -plungeDepth * plungeCurve, 0f);
                verticalChuck.Rotate(Vector3.up, chuckSpinSpeed * Time.deltaTime, Space.Self);
            }
            if (feedLever != null)
            {
                feedLever.localRotation = _leverRestRot * Quaternion.Euler(plungeCurve * 55f, 0f, 0f);
            }

            if (t >= 1f)
                FinishDrilling();
        }

        private void FinishDrilling()
        {
            IsDrilling = false;
            if (_audioSource != null) _audioSource.Stop();
            if (_chipVfx != null) _chipVfx.Stop(true, ParticleSystemStopBehavior.StopEmitting);

            if (verticalChuck != null) verticalChuck.localPosition = _chuckRestPos;
            if (feedLever != null) feedLever.localRotation = _leverRestRot;

            if (MountedPiece != null)
            {
                VoxelWoodBlock vwb = VoxelWoodBlock.EnsureVoxelized(MountedPiece.gameObject);
                if (vwb != null)
                    vwb.CarveChiselOrDrill(MountedPiece.transform.position, -MountedPiece.transform.up, radiusMeters: 0.022f, depthMeters: 0.25f, throughHole: true);

                WoodData data = MountedPiece.GetComponent<WoodData>() ?? MountedPiece.gameObject.AddComponent<WoodData>();
                data.MarkDrilled();

                if (MountedPiece.Rb != null)
                    MountedPiece.Rb.isKinematic = false;

                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.ScrewClickClip, MountedPiece.transform.position, 0.85f);
                MountedPiece = null;
            }
        }

        public void CompleteImmediateForTest()
        {
            if (IsDrilling) FinishDrilling();
        }

        private void SetupChipsParticles()
        {
            GameObject go = new GameObject("DrillPress_ChipsVFX");
            go.transform.SetParent(transform, false);
            go.transform.localPosition = new Vector3(0f, 0.92f, 0.10f);

            _chipVfx = go.AddComponent<ParticleSystem>();
            _chipVfx.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = _chipVfx.main;
            main.playOnAwake = false;
            main.loop = true;
            main.maxParticles = 24; // <= 30 max iPhone 16e
            main.startLifetime = 0.4f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.5f, 1.3f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.009f, 0.018f);
            main.startColor = new Color(0.80f, 0.62f, 0.36f, 1f);
            main.gravityModifier = 1.1f;

            var em = _chipVfx.emission;
            em.rateOverTime = 20f;

            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
            Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s != null)
            {
                Material m = new Material(s);
                m.SetColor("_BaseColor", new Color(0.80f, 0.62f, 0.36f, 1f));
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

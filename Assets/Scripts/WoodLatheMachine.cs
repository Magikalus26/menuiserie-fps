using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Tour a Bois horizontal :
    /// Fixe une Poutre_Carree entre le mandrin (Tour_Mandrin) et la contre-pointe (Tour_ContrePointe),
    /// fait tourner la piece a haute vitesse et la sculpte progressivement en Pied_Tourne_Rond.
    /// </summary>
    public class WoodLatheMachine : MonoBehaviour, IWorkshopMachineInteractable
    {
        [Header("Pieces mobiles & Prefab resultat")]
        public Transform latheChuck;       // Tour_Mandrin
        public Transform tailstock;        // Tour_ContrePointe
        public GameObject piedTournePrefab;

        [Header("Parametres de tournage")]
        [SerializeField] private float spinSpeed = 1900f;
        [SerializeField] private float turnDuration = 2.4f;

        public bool IsTurning { get; private set; }
        public WoodCraftPiece MountedBeam { get; private set; }

        private Vector3 _tailstockOpenPos;
        private Vector3 _tailstockClampedPos;
        private float _turnTimer;
        private AudioSource _audioSource;
        private ParticleSystem _shavingsVfx;

        private void Awake()
        {
            latheChuck = latheChuck ?? FindDeepChild(transform, "Tour_Mandrin");
            tailstock = tailstock ?? FindDeepChild(transform, "Tour_ContrePointe");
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
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (IsTurning) return "TOURNAGE...";
            if (heldWood != null && IsTurnable(heldWood) && MountedBeam == null)
                return "FIXER SUR TOUR";
            if (MountedBeam != null) return "SCULPTER PIED";
            return "TOUR A BOIS";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (IsTurning) return false;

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

            return false;
        }

        private static bool IsTurnable(WoodCraftPiece piece)
        {
            return piece.pieceType == WoodPieceType.PoutreCarree
                || piece.pieceType == WoodPieceType.PoutreBrute
                || piece.pieceType == WoodPieceType.DemiPoutre;
        }

        public void MountAndStartTurning(FPSInteractionController player, WoodCraftPiece beam)
        {
            if (beam == null || IsTurning) return;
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
                // Amincissement progressif pendant le tournage
                float radial = Mathf.Lerp(1.0f, 0.70f, t);
                MountedBeam.transform.localScale = new Vector3(Mathf.Lerp(1f, 0.65f, t), radial, radial);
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

            if (MountedBeam != null && piedTournePrefab != null)
            {
                WoodData srcData = MountedBeam.GetComponent<WoodData>();
                Vector3 spawnPos = transform.TransformPoint(new Vector3(0f, 1.12f, -0.18f));
                GameObject leg = Instantiate(piedTournePrefab, spawnPos, Quaternion.identity);
                leg.name = piedTournePrefab.name;

                WoodData dstData = leg.GetComponent<WoodData>() ?? leg.AddComponent<WoodData>();
                if (srcData != null) dstData.CopyMetadataFrom(srcData);
                dstData.isTurned = true;
                dstData.AdvanceState(WoodState.Usine);

                Destroy(MountedBeam.gameObject);
                MountedBeam = null;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, spawnPos, 0.65f);
            }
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
            main.maxParticles = 28; // <= 30 max iPhone 16e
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

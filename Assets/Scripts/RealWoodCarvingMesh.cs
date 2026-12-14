using UnityEngine;

namespace MenuiserieFPS
{
    public enum WoodCarveToolAction
    {
        HandSawSlice = 0,
        HandPlaneShave = 1,
        ChiselCarve = 2,
        LatheTurn = 3,
        CncGroove = 4,
        SandSmooth = 5
    }

    /// <summary>
    /// Controleur de taille libre reelle 3D sur chaque morceau de bois (delegue a TrueMeshSlicer3D) :
    /// - Coupe 3D geometrique exacte multi-axes sans jamais aplatir en planche ni modifier localScale.
    /// - Rabotage, chanfreinage, ciseau, tournage et CNC directement sur les sommets locaux.
    /// - Evaluation en direct de la conformite par rapport a la silhouette verte du plan actif.
    /// </summary>
    [RequireComponent(typeof(WoodCraftPiece))]
    public class RealWoodCarvingMesh : MonoBehaviour
    {
        private Vector3 _initialVolumeSize;
        private float _initialVolume = 0.01f;
        private bool _initialized;

        public bool IsCarvedOrSliced { get; private set; }
        public int CarveOperationCount { get; private set; }
        public bool IsBlueprintConforming { get; private set; }
        public float LastConformanceScore { get; private set; }

        public float RemainingVolumeRatio
        {
            get
            {
                EnsureInitialized();
                BoxCollider bc = GetComponent<BoxCollider>();
                if (bc == null) return 1f;
                Vector3 sz = Vector3.Scale(bc.size, new Vector3(Mathf.Abs(transform.localScale.x), Mathf.Abs(transform.localScale.y), Mathf.Abs(transform.localScale.z)));
                float vol = Mathf.Max(0.00001f, sz.x * sz.y * sz.z);
                return Mathf.Clamp01(vol / Mathf.Max(0.00001f, _initialVolume));
            }
        }

        private void Awake()
        {
            EnsureInitialized();
        }

        public void EnsureInitialized()
        {
            if (_initialized) return;
            BoxCollider bc = GetComponent<BoxCollider>();
            if (bc != null)
                _initialVolumeSize = Vector3.Scale(bc.size, new Vector3(Mathf.Abs(transform.localScale.x), Mathf.Abs(transform.localScale.y), Mathf.Abs(transform.localScale.z)));
            else
                _initialVolumeSize = new Vector3(1.0f, 0.04f, 0.16f);
            _initialVolume = Mathf.Max(0.00001f, _initialVolumeSize.x * _initialVolumeSize.y * _initialVolumeSize.z);
            _initialized = true;
        }

        /// <summary>
        /// Coupe reellement le maillage 3D exactement le long du plan (worldPoint, worldNormal)
        /// en 2 morceaux 3D fermes distincts avec face de coupe aubier frais et localScale == (1,1,1).
        /// </summary>
        public RealWoodCarvingMesh SliceAlongPlane(Vector3 worldPoint, Vector3 worldNormal, float pushImpulse = 0.45f)
        {
            EnsureInitialized();
            GameObject pieceB = TrueMeshSlicer3D.SliceObject(gameObject, worldPoint, worldNormal, pushImpulse, keepLargerOnSource: true);
            if (pieceB == null) return null;

            IsCarvedOrSliced = true;
            CarveOperationCount++;

            RealWoodCarvingMesh carvB = pieceB.GetComponent<RealWoodCarvingMesh>();
            if (carvB == null) carvB = pieceB.AddComponent<RealWoodCarvingMesh>();
            carvB.InheritInitialReference(_initialVolumeSize, _initialVolume);
            carvB.IsCarvedOrSliced = true;
            carvB.CarveOperationCount = 1;

            SpawnWoodChipsBurst(worldPoint);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCutClip, worldPoint, 0.85f);
            QuestProgressTracker.Instance?.NotifyPlankCutOnSaw();

            // Valide la decoupe reelle : flash vert sur les pointilles rouges + tampon isCraftedPiece & piecePartId!
            WoodCraftPiece wA = GetComponent<WoodCraftPiece>();
            WoodCraftPiece wB = pieceB.GetComponent<WoodCraftPiece>();
            if (wA != null) wA.MarkAsCraftedForCurrentStep();
            if (wB != null) wB.MarkAsCraftedForCurrentStep();
            RedCutGuideVisualizer.Instance?.NotifyCutValidatedOnWood(wA);

            RefreshGuideAndConformance();
            carvB.RefreshGuideAndConformance();
            return carvB;
        }

        /// <summary>
        /// Taille / rabote / cisele / tourne / fraise librement sur la face visee (localScale reste (1,1,1)).
        /// </summary>
        public bool CarveAtWorldPoint(Vector3 worldHit, Vector3 hitNormal, WoodCarveToolAction action)
        {
            EnsureInitialized();
            if (action == WoodCarveToolAction.HandSawSlice)
            {
                Vector3 cutNrm = transform.right;
                WoodCutPreviewLine prev = WoodCutPreviewLine.Instance;
                if (prev != null && prev.HasActivePreview && prev.TargetWood != null && prev.TargetWood.gameObject == gameObject)
                {
                    worldHit = prev.PreviewPlanePoint;
                    cutNrm = prev.PreviewPlaneNormal;
                }
                else
                {
                    BoxCollider bc = GetComponent<BoxCollider>();
                    if (bc != null && bc.size.z > bc.size.x * 1.2f) cutNrm = transform.forward;
                }
                return SliceAlongPlane(worldHit, cutNrm, 0.35f) != null;
            }

            bool ok = TrueMeshSlicer3D.ModifyVerticesInToolVolume(gameObject, worldHit, hitNormal, action);
            if (ok)
            {
                IsCarvedOrSliced = true;
                CarveOperationCount++;
                WoodCraftPiece wSelf = GetComponent<WoodCraftPiece>();
                if (wSelf != null) wSelf.MarkAsCraftedForCurrentStep();
                RedCutGuideVisualizer.Instance?.NotifyCutValidatedOnWood(wSelf);
                SpawnWoodChipsBurst(worldHit);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, worldHit, 0.72f);
                RefreshGuideAndConformance();
            }
            return ok;
        }

        public float EvaluateBlueprintConformance(Vector3 targetNormMin, Vector3 targetNormMax)
        {
            EnsureInitialized();
            Vector3 targetSpan = targetNormMax - targetNormMin;
            float targetRatio = Mathf.Clamp01(targetSpan.x * targetSpan.y * targetSpan.z);

            float currentRatio = RemainingVolumeRatio;
            float diff = Mathf.Abs(currentRatio - targetRatio);
            float score = Mathf.Clamp01(1f - diff * 1.35f);

            // Si le joueur a effectivement coupe ou taille la piece et qu'elle est reduite proche de la cible -> conforme!
            if (CarveOperationCount > 0 && currentRatio <= Mathf.Min(0.88f, targetRatio + 0.24f) && currentRatio >= targetRatio * 0.45f)
                score = Mathf.Max(score, 0.92f);

            bool wasConforming = IsBlueprintConforming;
            LastConformanceScore = score;
            IsBlueprintConforming = score >= 0.74f;

            if (IsBlueprintConforming && !wasConforming)
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.75f);

            return score;
        }

        public void InheritInitialReference(Vector3 initSize, float initVol)
        {
            _initialVolumeSize = initSize;
            _initialVolume = Mathf.Max(0.00001f, initVol);
            _initialized = true;
        }

        private void RefreshGuideAndConformance()
        {
            WoodCarvingGuideOverlay guide = GetComponent<WoodCarvingGuideOverlay>();
            if (guide != null) guide.RefreshConformanceVisual();
        }

        private static void SpawnWoodChipsBurst(Vector3 pos)
        {
            GameObject go = new GameObject("WoodChipsBurst");
            go.transform.position = pos;
            ParticleSystem ps = go.AddComponent<ParticleSystem>();
            ps.Stop(true, ParticleSystemStopBehavior.StopEmittingAndClear);
            var main = ps.main;
            main.playOnAwake = false;
            main.loop = false;
            main.maxParticles = 16;
            main.duration = 0.25f;
            main.startLifetime = 0.42f;
            main.startSpeed = new ParticleSystem.MinMaxCurve(0.6f, 1.5f);
            main.startSize = new ParticleSystem.MinMaxCurve(0.010f, 0.022f);
            main.startColor = new Color(0.84f, 0.66f, 0.40f, 1f);
            main.gravityModifier = 1.2f;
            var em = ps.emission;
            em.rateOverTime = 0f;
            em.SetBursts(new[] { new ParticleSystem.Burst(0f, 14) });
            ParticleSystemRenderer psr = go.GetComponent<ParticleSystemRenderer>();
            Shader s = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s != null)
            {
                Material m = new Material(s);
                m.SetColor("_BaseColor", new Color(0.84f, 0.66f, 0.40f, 1f));
                psr.sharedMaterial = m;
            }
            ps.Play();
            Destroy(go, 0.75f);
        }
    }
}

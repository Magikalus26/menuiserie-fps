using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Emplacement de fixation (ScrewSocket) active lors du snap d'une piece.
    /// - Sur Pin (bois tendre) : vissage direct autorise.
    /// - Sur bois durs (Chene, Hetre, Erable, Noyer) : pre-percage obligatoire avec la Perceuse
    ///   (ou Perceuse_Colonne), sinon alerte visuelle rouge + son de craquement (risque de fendre le bois).
    /// </summary>
    public class ScrewSocket : MonoBehaviour
    {
        [SerializeField] private float insertedStartHeight = 0.036f;

        public StoolAssembly ParentAssembly { get; private set; }
        public GameObject ScrewPrefab { get; private set; }
        public GameObject ScrewInstance { get; private set; }
        public bool HasScrew => ScrewInstance != null;
        public bool IsDriven { get; private set; }

        public bool RequiresPreDrill { get; private set; }
        public bool IsPreDrilled { get; private set; }
        public bool NeedsPreDrill => RequiresPreDrill && !IsPreDrilled;
        public float PreDrillProgress { get; private set; }

        private GameObject _holeIndicator;
        private Renderer _indicatorRenderer;
        private bool _isHovered;
        private float _splitWarningTimer;

        private static Material _emptyRingMat;
        private static Material _preDrillRingMat;
        private static Material _highlightRingMat;
        private static Material _warningRedRingMat;

        public void Initialize(StoolAssembly assembly, GameObject screwPrefab)
        {
            Initialize(assembly, screwPrefab, false, true);
        }

        public void Initialize(StoolAssembly assembly, GameObject screwPrefab, bool requiresPreDrill, bool alreadyPreDrilled)
        {
            ParentAssembly = assembly;
            ScrewPrefab = screwPrefab;
            RequiresPreDrill = requiresPreDrill;
            IsPreDrilled = !requiresPreDrill || alreadyPreDrilled;
            PreDrillProgress = IsPreDrilled ? 1f : 0f;

            SphereCollider col = gameObject.AddComponent<SphereCollider>();
            col.radius = 0.042f;
            col.center = new Vector3(0f, 0.018f, 0f);
            col.isTrigger = true;

            _holeIndicator = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
            _holeIndicator.name = "SocketIndicator";
            Destroy(_holeIndicator.GetComponent<Collider>());
            _holeIndicator.transform.SetParent(transform, false);
            _holeIndicator.transform.localPosition = new Vector3(0f, 0.0015f, 0f);
            _holeIndicator.transform.localScale = new Vector3(0.022f, 0.0015f, 0.022f);

            _indicatorRenderer = _holeIndicator.GetComponent<Renderer>();
            RefreshRingMaterial();
        }

        private void Update()
        {
            if (_splitWarningTimer > 0f)
            {
                _splitWarningTimer -= Time.deltaTime;
                if (_splitWarningTimer <= 0f)
                    RefreshRingMaterial();
            }
        }

        public void SetHovered(bool hovered)
        {
            _isHovered = hovered;
            RefreshRingMaterial();
        }

        /// <summary>
        /// Perce progressivement l'avant-trou sur bois dur (appele par la Perceuse).
        /// </summary>
        public bool PreDrill(float progressDelta)
        {
            if (!NeedsPreDrill) return false;

            PreDrillProgress = Mathf.Clamp01(PreDrillProgress + progressDelta);
            if (PreDrillProgress >= 1f)
            {
                IsPreDrilled = true;
                RefreshRingMaterial();
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.ScrewClickClip, transform.position, 0.85f);
                return true;
            }
            return false;
        }

        /// <summary>
        /// Retour visuel rouge + son de craquement indiquant que le bois dur risque de fendre sans avant-trou.
        /// </summary>
        public void TriggerSplitWarning()
        {
            if (_splitWarningTimer <= 0.15f)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.85f);
            }
            _splitWarningTimer = 0.65f;
            RefreshRingMaterial();
        }

        public bool InsertScrew()
        {
            if (HasScrew || IsDriven) return false;

            if (NeedsPreDrill)
            {
                TriggerSplitWarning();
                return false;
            }

            if (ScrewPrefab != null)
            {
                ScrewInstance = Instantiate(ScrewPrefab, transform);
            }
            else
            {
                ScrewInstance = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                ScrewInstance.transform.SetParent(transform, false);
                ScrewInstance.transform.localScale = new Vector3(0.01f, 0.02f, 0.01f);
            }

            ScrewInstance.name = "Vis_Bois_Active";
            foreach (Rigidbody rb in ScrewInstance.GetComponentsInChildren<Rigidbody>())
                Destroy(rb);
            foreach (Collider c in ScrewInstance.GetComponentsInChildren<Collider>())
                Destroy(c);

            ScrewInstance.transform.localPosition = new Vector3(0f, insertedStartHeight, 0f);
            ScrewInstance.transform.localRotation = Quaternion.identity;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.ScrewClickClip, transform.position, 0.6f);
            return true;
        }

        public bool DriveScrew(float depthDelta, float spinDegrees)
        {
            if (NeedsPreDrill)
            {
                TriggerSplitWarning();
                return false;
            }
            if (!HasScrew || IsDriven) return false;

            Transform screwTr = ScrewInstance.transform;
            Vector3 lp = screwTr.localPosition;
            lp.y = Mathf.Max(0f, lp.y - depthDelta);
            screwTr.localPosition = lp;
            screwTr.Rotate(Vector3.up, spinDegrees, Space.Self);

            if (lp.y <= 0.0001f)
            {
                lp.y = 0f;
                screwTr.localPosition = lp;
                IsDriven = true;

                if (_holeIndicator != null)
                    _holeIndicator.SetActive(false);

                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.ScrewClickClip, transform.position, 0.85f);
                ParentAssembly?.OnScrewDriven();
                return true;
            }

            return false;
        }

        private void RefreshRingMaterial()
        {
            if (_indicatorRenderer == null || IsDriven) return;
            if (_splitWarningTimer > 0f)
                _indicatorRenderer.sharedMaterial = GetWarningRedRingMaterial();
            else if (_isHovered)
                _indicatorRenderer.sharedMaterial = GetHighlightRingMaterial();
            else if (NeedsPreDrill)
                _indicatorRenderer.sharedMaterial = GetPreDrillRingMaterial();
            else
                _indicatorRenderer.sharedMaterial = GetEmptyRingMaterial();
        }

        private static Material CreateRingMat(string name, Color baseCol, Color emCol)
        {
            Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material m = new Material(s) { name = name, enableInstancing = true };
            m.SetColor("_BaseColor", baseCol);
            m.EnableKeyword("_EMISSION");
            m.SetColor("_EmissionColor", emCol);
            return m;
        }

        private static Material GetEmptyRingMaterial() => _emptyRingMat ??=
            CreateRingMat("Mat_SocketRing", new Color(0.95f, 0.72f, 0.12f, 1f), new Color(0.35f, 0.25f, 0.03f, 1f));

        private static Material GetPreDrillRingMaterial() => _preDrillRingMat ??=
            CreateRingMat("Mat_SocketRing_PreDrill", new Color(0.95f, 0.42f, 0.08f, 1f), new Color(0.45f, 0.16f, 0.02f, 1f));

        private static Material GetHighlightRingMaterial() => _highlightRingMat ??=
            CreateRingMat("Mat_SocketRing_Hover", new Color(0.25f, 1f, 0.55f, 1f), new Color(0.15f, 0.65f, 0.30f, 1f));

        private static Material GetWarningRedRingMaterial() => _warningRedRingMat ??=
            CreateRingMat("Mat_SocketRing_SplitWarn", new Color(0.95f, 0.12f, 0.10f, 1f), new Color(0.85f, 0.08f, 0.06f, 1f));
    }
}

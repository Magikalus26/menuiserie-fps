using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Emplacement de fixation (ScrewSocket) active lors du snap d'une piece.
    /// Permet d'inserer une Vis_Bois puis de l'enfoncer progressivement jusqu'a localPosition.y = 0.
    /// </summary>
    public class ScrewSocket : MonoBehaviour
    {
        [SerializeField] private float insertedStartHeight = 0.036f;

        public StoolAssembly ParentAssembly { get; private set; }
        public GameObject ScrewPrefab { get; private set; }
        public GameObject ScrewInstance { get; private set; }
        public bool HasScrew => ScrewInstance != null;
        public bool IsDriven { get; private set; }

        private GameObject _holeIndicator;
        private Renderer _indicatorRenderer;
        private static Material _emptyRingMat;
        private static Material _highlightRingMat;

        public void Initialize(StoolAssembly assembly, GameObject screwPrefab)
        {
            ParentAssembly = assembly;
            ScrewPrefab = screwPrefab;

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
            _indicatorRenderer.sharedMaterial = GetEmptyRingMaterial();
        }

        public void SetHovered(bool hovered)
        {
            if (_indicatorRenderer == null || IsDriven) return;
            _indicatorRenderer.sharedMaterial = hovered ? GetHighlightRingMaterial() : GetEmptyRingMaterial();
        }

        public bool InsertScrew()
        {
            if (HasScrew || IsDriven) return false;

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

        private static Material GetEmptyRingMaterial()
        {
            if (_emptyRingMat != null) return _emptyRingMat;
            Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _emptyRingMat = new Material(s) { name = "Mat_SocketRing", enableInstancing = true };
            _emptyRingMat.SetColor("_BaseColor", new Color(0.95f, 0.72f, 0.12f, 1f));
            _emptyRingMat.EnableKeyword("_EMISSION");
            _emptyRingMat.SetColor("_EmissionColor", new Color(0.35f, 0.25f, 0.03f, 1f));
            return _emptyRingMat;
        }

        private static Material GetHighlightRingMaterial()
        {
            if (_highlightRingMat != null) return _highlightRingMat;
            Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _highlightRingMat = new Material(s) { name = "Mat_SocketRing_Hover", enableInstancing = true };
            _highlightRingMat.SetColor("_BaseColor", new Color(0.25f, 1f, 0.55f, 1f));
            _highlightRingMat.EnableKeyword("_EMISSION");
            _highlightRingMat.SetColor("_EmissionColor", new Color(0.15f, 0.65f, 0.30f, 1f));
            return _highlightRingMat;
        }
    }
}

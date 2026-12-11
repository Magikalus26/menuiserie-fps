using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Serre-joint actif pose sur deux planches encollees.
    /// Resserre visuellement SerreJoint_Machoire pendant 4 secondes avec un indicateur diegetique
    /// rouge -> vert sur le serre-joint, puis fusionne solidement les planches une fois la colle seche.
    /// </summary>
    public class ActiveBarClamp : MonoBehaviour
    {
        [SerializeField] private float cureDuration = 4.0f;

        public Transform movableJaw; // SerreJoint_Machoire
        public bool IsCured { get; private set; }
        public float Progress => Mathf.Clamp01(_timer / cureDuration);

        private WoodCraftPiece _pieceA;
        private WoodCraftPiece _pieceB;
        private GameObject _screwPrefab;
        private Vector3 _jawOpenLocalPos;
        private Vector3 _jawClampedLocalPos;
        private Renderer _statusLedRenderer;
        private MaterialPropertyBlock _ledPropBlock;
        private float _timer;

        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        public void Initialize(WoodCraftPiece pieceA, WoodCraftPiece pieceB, GameObject screwPrefab)
        {
            _pieceA = pieceA;
            _pieceB = pieceB;
            _screwPrefab = screwPrefab;

            movableJaw = FindDeepChild(transform, "SerreJoint_Machoire");
            if (movableJaw != null)
            {
                _jawOpenLocalPos = movableJaw.localPosition;
                // Resserre la machoire mobile le long de l'axe X de la barre vers le bois
                _jawClampedLocalPos = _jawOpenLocalPos + new Vector3(-0.085f, 0f, 0f);
            }

            CreateDiegeticStatusIndicator();
            SetIndicatorColor(new Color(0.92f, 0.18f, 0.14f, 1f)); // Rouge pendant le sechage
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.7f);
        }

        private void Update()
        {
            if (IsCured) return;

            _timer += Time.deltaTime;
            float t = Mathf.Clamp01(_timer / cureDuration);

            // Resserrement progressif de SerreJoint_Machoire sur la premiere seconde puis maintien sous pression
            if (movableJaw != null)
            {
                float tightenT = Mathf.Clamp01(t * 2.5f);
                movableJaw.localPosition = Vector3.Lerp(_jawOpenLocalPos, _jawClampedLocalPos, tightenT);
            }

            // Transition progressive rouge -> orange -> vert a 100 %
            Color curColor = t < 1f
                ? Color.Lerp(new Color(0.92f, 0.18f, 0.14f), new Color(0.95f, 0.62f, 0.10f), t)
                : new Color(0.16f, 0.90f, 0.34f);
            SetIndicatorColor(curColor);

            if (t >= 1f)
                CompleteCuring();
        }

        public void CompleteCuring()
        {
            if (IsCured) return;
            IsCured = true;
            SetIndicatorColor(new Color(0.16f, 0.90f, 0.34f, 1f)); // Vert = sec et solidaire !

            if (_pieceA != null)
            {
                WoodData da = _pieceA.Data ?? _pieceA.GetComponent<WoodData>();
                if (da != null) da.isGluedAndClamped = true;
            }
            if (_pieceB != null)
            {
                WoodData db = _pieceB.Data ?? _pieceB.GetComponent<WoodData>();
                if (db != null) db.isGluedAndClamped = true;
            }

            // Fusion solide des deux planches bord a bord :
            // Si ce sont deux Demi_Planche libres, on les solidarise directement dans un plateau de Tabouret
            if (_pieceA != null && _pieceB != null && !_pieceA.IsSnapped && !_pieceB.IsSnapped)
            {
                if (_pieceA.pieceType == WoodPieceType.DemiPlanche && _pieceB.pieceType == WoodPieceType.DemiPlanche)
                {
                    StoolAssembly asm = StoolAssembly.CreateFromAnchor(_pieceA, FurnitureRecipeType.Tabouret, _screwPrefab);
                    asm.AttachPiece(_pieceB, 1);
                }
                else
                {
                    // Pour toute autre paire de planches bord a bord, liaison physique solide via FixedJoint
                    if (_pieceA.Rb != null && _pieceB.Rb != null)
                    {
                        FixedJoint fj = _pieceA.gameObject.AddComponent<FixedJoint>();
                        fj.connectedBody = _pieceB.Rb;
                        fj.breakForce = Mathf.Infinity;
                    }
                }
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.7f);
            // Laisse le voyant vert visible 1.8 s puis retire le serre-joint automatiquement
            Destroy(gameObject, 1.8f);
        }

        private void CreateDiegeticStatusIndicator()
        {
            GameObject led = GameObject.CreatePrimitive(PrimitiveType.Sphere);
            led.name = "ClampStatusLED";
            Destroy(led.GetComponent<Collider>());
            led.transform.SetParent(transform, false);
            led.transform.localPosition = new Vector3(0f, 0.135f, 0f);
            led.transform.localScale = Vector3.one * 0.036f;

            _statusLedRenderer = led.GetComponent<Renderer>();
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material mat = new Material(lit) { name = "Mat_ClampLED", enableInstancing = true };
            mat.EnableKeyword("_EMISSION");
            _statusLedRenderer.sharedMaterial = mat;
            _ledPropBlock = new MaterialPropertyBlock();
        }

        private void SetIndicatorColor(Color c)
        {
            if (_statusLedRenderer == null || _ledPropBlock == null) return;
            _statusLedRenderer.GetPropertyBlock(_ledPropBlock);
            _ledPropBlock.SetColor(BaseColorId, c);
            _ledPropBlock.SetColor(EmissionColorId, c * 0.75f);
            _statusLedRenderer.SetPropertyBlock(_ledPropBlock);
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

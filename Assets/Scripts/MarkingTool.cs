using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Outil de tracage de precision (Equerre_Menuisier + Crayon_Charpentier).
    /// Trace un trait de coupe net sur une piece de bois posee sur l'etabli
    /// (petit mesh fin leger sans impact FPS), debloquant une decoupe propre et precise a la scie.
    /// </summary>
    public class MarkingTool : MonoBehaviour
    {
        [SerializeField] private float strokeAnimDuration = 0.25f;

        private float _animTimer;
        private Vector3 _restLocalPos;
        private bool _hasRestPos;
        private static Material _pencilLineMat;

        /// <summary>
        /// Trace un trait de coupe graphite net au centre de la piece de bois ciblee.
        /// </summary>
        public bool MarkWoodPiece(WoodCraftPiece piece)
        {
            if (piece == null || piece.IsSnapped) return false;

            WoodData data = piece.Data ?? piece.GetComponent<WoodData>();
            if (data == null) data = piece.gameObject.AddComponent<WoodData>();

            if (data.isMarkedForCut) return false;

            data.isMarkedForCut = true;
            CreateCutLineVisual(piece);

            _restLocalPos = transform.localPosition;
            _hasRestPos = true;
            _animTimer = strokeAnimDuration;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, piece.transform.position, 0.7f);
            return true;
        }

        private void Update()
        {
            if (_animTimer <= 0f || !_hasRestPos) return;
            _animTimer -= Time.deltaTime;
            float t = 1f - Mathf.Clamp01(_animTimer / strokeAnimDuration);
            float sweep = Mathf.Sin(t * Mathf.PI) * 0.06f;
            transform.localPosition = _restLocalPos + new Vector3(sweep, -0.02f * Mathf.Sin(t * Mathf.PI), 0.03f * Mathf.Sin(t * Mathf.PI));
            if (_animTimer <= 0f)
                transform.localPosition = _restLocalPos;
        }

        private static void CreateCutLineVisual(WoodCraftPiece piece)
        {
            if (piece.transform.Find("CutLine_Mark") != null) return;

            Bounds localBounds = ComputeLocalBounds(piece.gameObject);
            float lineHeight = localBounds.size.y + 0.003f;
            float lineDepth = localBounds.size.z + 0.004f;

            GameObject line = GameObject.CreatePrimitive(PrimitiveType.Cube);
            line.name = "CutLine_Mark";
            Destroy(line.GetComponent<Collider>());
            line.transform.SetParent(piece.transform, false);
            line.transform.localPosition = new Vector3(0f, 0f, 0f);
            // Fin ruban graphite de 4 mm d'epaisseur faisant le tour de la section de coupe (12 triangles)
            line.transform.localScale = new Vector3(0.004f, lineHeight, lineDepth);

            Renderer r = line.GetComponent<Renderer>();
            r.sharedMaterial = GetPencilLineMaterial();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
        }

        private static Bounds ComputeLocalBounds(GameObject go)
        {
            MeshFilter mf = go.GetComponentInChildren<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
                return mf.sharedMesh.bounds;
            return new Bounds(Vector3.zero, new Vector3(1.2f, 0.04f, 0.15f));
        }

        private static Material GetPencilLineMaterial()
        {
            if (_pencilLineMat != null) return _pencilLineMat;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _pencilLineMat = new Material(lit)
            {
                name = "Mat_Trait_Crayon",
                enableInstancing = true
            };
            _pencilLineMat.SetColor("_BaseColor", new Color(0.14f, 0.14f, 0.16f, 1f));
            _pencilLineMat.SetFloat("_Smoothness", 0.15f);
            return _pencilLineMat;
        }
    }
}

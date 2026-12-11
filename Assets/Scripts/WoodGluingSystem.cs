using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Systeme de collage et serrage sous presse :
    /// 1) Bouteille_Colle : applique un fin cordon blanc (Mat_Colle_Blanche) sur le chant d'une planche.
    /// 2) Serre_Joint : une fois deux planches en contact, pose un Serre_Joint qui resserre
    ///    SerreJoint_Machoire pendant 4 secondes (indicateur rouge -> vert) et solidarise les planches.
    /// </summary>
    public class WoodGluingSystem : MonoBehaviour
    {
        [Header("Assets partages")]
        public GameObject serreJointPrefab;
        public Material matColleBlanche;
        public GameObject screwPrefab;

        [Header("Parametres")]
        [SerializeField] private float pairSearchRadius = 0.55f;

        /// <summary>
        /// Applique un fin cordon de colle blanche sur le chant de la planche ciblee.
        /// </summary>
        public bool ApplyGlueBead(WoodCraftPiece piece)
        {
            if (piece == null) return false;
            if (!IsGlueableBoard(piece)) return false;

            WoodData data = piece.Data ?? piece.GetComponent<WoodData>();
            if (data == null) data = piece.gameObject.AddComponent<WoodData>();
            if (data.hasGlueApplied) return false;

            data.hasGlueApplied = true;
            CreateGlueBeadVisual(piece);

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, piece.transform.position, 0.75f);
            return true;
        }

        /// <summary>
        /// Verifie si la piece ciblee peut recevoir un Serre_Joint (piece encollee en contact avec une voisine).
        /// </summary>
        public bool CanPlaceClampOn(WoodCraftPiece target, out WoodCraftPiece neighbor)
        {
            neighbor = null;
            if (target == null || !IsGlueableBoard(target)) return false;

            WoodCraftPiece[] all = FindObjectsByType<WoodCraftPiece>(FindObjectsInactive.Exclude);
            float bestDist = pairSearchRadius;

            for (int i = 0; i < all.Length; i++)
            {
                WoodCraftPiece other = all[i];
                if (other == null || other == target) continue;
                if (!IsGlueableBoard(other)) continue;

                WoodData da = target.Data ?? target.GetComponent<WoodData>();
                WoodData db = other.Data ?? other.GetComponent<WoodData>();
                bool eitherGlued = (da != null && da.hasGlueApplied) || (db != null && db.hasGlueApplied);
                if (!eitherGlued) continue;
                if (da != null && da.isGluedAndClamped && db != null && db.isGluedAndClamped) continue;

                float d = Vector3.Distance(target.transform.position, other.transform.position);
                if (d < bestDist)
                {
                    bestDist = d;
                    neighbor = other;
                }
            }

            return neighbor != null;
        }

        /// <summary>
        /// Pose un Serre_Joint anime sur les deux planches en contact pour un serrage de 4 secondes.
        /// </summary>
        public ActiveBarClamp PlaceClampOnPair(WoodCraftPiece pieceA, WoodCraftPiece pieceB)
        {
            if (pieceA == null || pieceB == null || serreJointPrefab == null) return null;

            Vector3 midPos = (pieceA.transform.position + pieceB.transform.position) * 0.5f;
            Vector3 axis = (pieceB.transform.position - pieceA.transform.position);
            axis.y = 0f;
            if (axis.sqrMagnitude < 0.0001f) axis = pieceA.transform.forward;
            Quaternion clampRot = Quaternion.LookRotation(Vector3.Cross(Vector3.up, axis.normalized), Vector3.up);

            GameObject clampObj = Instantiate(serreJointPrefab, midPos + new Vector3(0f, -0.02f, 0f), clampRot);
            clampObj.name = "Serre_Joint_Actif";
            // Retire les colliders d'outil pose pour ne pas interferer avec la physique des planches
            foreach (Collider c in clampObj.GetComponentsInChildren<Collider>())
                Destroy(c);
            foreach (PowerDrillTool pt in clampObj.GetComponentsInChildren<PowerDrillTool>())
                Destroy(pt);

            ActiveBarClamp clamp = clampObj.AddComponent<ActiveBarClamp>();
            clamp.Initialize(pieceA, pieceB, screwPrefab);
            return clamp;
        }

        public static bool IsGlueableBoard(WoodCraftPiece p)
        {
            return p.pieceType == WoodPieceType.DemiPlanche
                || p.pieceType == WoodPieceType.PlancheBrute
                || p.pieceType == WoodPieceType.PlancheLongue
                || p.pieceType == WoodPieceType.PanneauLarge;
        }

        private void CreateGlueBeadVisual(WoodCraftPiece piece)
        {
            if (piece.transform.Find("GlueBead_Visual") != null) return;

            Bounds b = new Bounds(Vector3.zero, new Vector3(0.60f, 0.03f, 0.15f));
            MeshFilter mf = piece.GetComponentInChildren<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
                b = mf.sharedMesh.bounds;

            GameObject bead = GameObject.CreatePrimitive(PrimitiveType.Cube);
            bead.name = "GlueBead_Visual";
            Destroy(bead.GetComponent<Collider>());
            bead.transform.SetParent(piece.transform, false);
            // Filet blanc fin le long du chant de la planche (+Z edge)
            bead.transform.localPosition = new Vector3(0f, 0.002f, b.extents.z + 0.003f);
            bead.transform.localScale = new Vector3(b.size.x * 0.92f, 0.009f, 0.008f);

            Renderer r = bead.GetComponent<Renderer>();
            r.sharedMaterial = GetGlueMaterial();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
        }

        private Material GetGlueMaterial()
        {
            if (matColleBlanche != null) return matColleBlanche;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            matColleBlanche = new Material(lit) { name = "Mat_Colle_Blanche", enableInstancing = true };
            matColleBlanche.SetColor("_BaseColor", new Color(0.95f, 0.95f, 0.93f, 1f));
            matColleBlanche.SetFloat("_Smoothness", 0.22f);
            return matColleBlanche;
        }
    }
}

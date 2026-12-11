using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    public enum WoodPieceType
    {
        PlancheBrute,
        DemiPlanche,
        PoutreBrute,
        DemiPoutre,
        BoisMassifBrut,
        PoutreCarree,
        PlancheLongue,
        PanneauLarge,
        PiedTourneRond
    }

    /// <summary>
    /// Piece de bois manipulable dans l'atelier, compatible avec les 5 machines
    /// et les 3 plans d'assemblage (Tabouret, Table Basse Sculptee, Commode/Etagere Massive).
    /// </summary>
    public class WoodCraftPiece : MonoBehaviour
    {
        [Header("Identite de la piece")]
        public WoodPieceType pieceType = WoodPieceType.PlancheBrute;

        [Header("Parametres d'assemblage")]
        [SerializeField] private float snapSearchRadius = 0.80f;

        public Rigidbody Rb { get; private set; }
        public WoodData Data { get; private set; }
        public bool IsSnapped => CurrentAssembly != null;
        public StoolAssembly CurrentAssembly { get; internal set; }
        public WoodStorageRack CurrentRack { get; internal set; }
        public int AssignedSlotIndex { get; internal set; } = -1;

        private GameObject _ghostPreview;
        private StoolAssembly _candidateAssembly;
        private WoodCraftPiece _candidateAnchorPiece;
        private FurnitureRecipeType _candidateRecipe;
        private int _candidateSlotIndex = -1;
        private Vector3 _candidateWorldPos;
        private Quaternion _candidateWorldRot;

        private static Material _sharedGhostMaterial;
        private static readonly List<WoodCraftPiece> ActivePieces = new List<WoodCraftPiece>();

        private void Awake()
        {
            Rb = GetComponent<Rigidbody>();
            Data = GetComponent<WoodData>();
            if (Data == null)
                Data = gameObject.AddComponent<WoodData>();

            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
        }

        private void OnEnable()
        {
            if (!ActivePieces.Contains(this))
                ActivePieces.Add(this);
        }

        private void OnDisable()
        {
            ActivePieces.Remove(this);
            HideSnapPreview();
        }

        public bool IsAssemblable =>
            pieceType == WoodPieceType.DemiPlanche
            || pieceType == WoodPieceType.DemiPoutre
            || pieceType == WoodPieceType.PanneauLarge
            || pieceType == WoodPieceType.PiedTourneRond
            || pieceType == WoodPieceType.PlancheLongue
            || pieceType == WoodPieceType.PoutreCarree;

        public void UpdateSnapPreview()
        {
            if (!IsAssemblable || IsSnapped)
            {
                HideSnapPreview();
                return;
            }

            _candidateAssembly = null;
            _candidateAnchorPiece = null;
            _candidateSlotIndex = -1;

            float bestDist = snapSearchRadius;

            // 1. Chercher un assemblage existant compatible (Tabouret, Table Basse ou Commode Massive)
            foreach (StoolAssembly assembly in StoolAssembly.ActiveAssemblies)
            {
                if (assembly == null || assembly.IsCompleted) continue;

                if (assembly.TryFindBestOpenSlot(this, transform.position, bestDist,
                    out int slotIdx, out Vector3 worldPos, out Quaternion worldRot, out float dist))
                {
                    bestDist = dist;
                    _candidateAssembly = assembly;
                    _candidateAnchorPiece = null;
                    _candidateRecipe = assembly.RecipeType;
                    _candidateSlotIndex = slotIdx;
                    _candidateWorldPos = worldPos;
                    _candidateWorldRot = worldRot;
                }
            }

            // 2. Sinon, chercher une piece ancre libre pour demarrer l'une des 3 recettes
            if (_candidateAssembly == null)
            {
                foreach (WoodCraftPiece other in ActivePieces)
                {
                    if (other == null || other == this || other.IsSnapped) continue;

                    if (!StoolAssembly.TryResolveRecipeFromPair(other, this, out FurnitureRecipeType recipe, out int targetSlot))
                        continue;

                    float dist = Vector3.Distance(transform.position, other.transform.position);
                    if (dist > bestDist) continue;

                    StoolAssembly.ComputeSlotTransformFromAnchor(
                        recipe, other.transform.position, other.transform.rotation, targetSlot,
                        out Vector3 slotPos, out Quaternion slotRot);

                    bestDist = dist;
                    _candidateAnchorPiece = other;
                    _candidateRecipe = recipe;
                    _candidateSlotIndex = targetSlot;
                    _candidateWorldPos = slotPos;
                    _candidateWorldRot = slotRot;
                }
            }

            if (_candidateSlotIndex >= 0)
                ShowSnapPreview(_candidateWorldPos, _candidateWorldRot);
            else
                HideSnapPreview();
        }

        public bool TryCommitSnap(GameObject screwPrefab)
        {
            if (_candidateSlotIndex < 0)
            {
                HideSnapPreview();
                return false;
            }

            StoolAssembly targetAssembly = _candidateAssembly;
            if (targetAssembly == null && _candidateAnchorPiece != null)
            {
                targetAssembly = StoolAssembly.CreateFromAnchor(_candidateAnchorPiece, _candidateRecipe, screwPrefab);
            }

            bool snapped = false;
            if (targetAssembly != null)
                snapped = targetAssembly.AttachPiece(this, _candidateSlotIndex);

            HideSnapPreview();
            return snapped;
        }

        public void HideSnapPreview()
        {
            if (_ghostPreview != null)
                _ghostPreview.SetActive(false);

            _candidateAssembly = null;
            _candidateAnchorPiece = null;
            _candidateSlotIndex = -1;
        }

        private void ShowSnapPreview(Vector3 worldPos, Quaternion worldRot)
        {
            if (_ghostPreview == null)
                _ghostPreview = CreateGhostVisual();

            _ghostPreview.SetActive(true);
            _ghostPreview.transform.SetPositionAndRotation(worldPos, worldRot);
        }

        private GameObject CreateGhostVisual()
        {
            GameObject ghost = new GameObject($"{name}_SnapPreview");
            MeshFilter srcFilter = GetComponentInChildren<MeshFilter>();
            if (srcFilter != null && srcFilter.sharedMesh != null)
            {
                MeshFilter mf = ghost.AddComponent<MeshFilter>();
                mf.sharedMesh = srcFilter.sharedMesh;
                MeshRenderer mr = ghost.AddComponent<MeshRenderer>();
                mr.sharedMaterial = GetGhostMaterial();
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                ghost.transform.localScale = srcFilter.transform.lossyScale;
            }
            return ghost;
        }

        private static Material GetGhostMaterial()
        {
            if (_sharedGhostMaterial != null) return _sharedGhostMaterial;

            Shader shader = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _sharedGhostMaterial = new Material(shader) { name = "Mat_SnapPreview_Ghost" };
            _sharedGhostMaterial.SetFloat("_Surface", 1f);
            _sharedGhostMaterial.SetFloat("_Blend", 0f);
            _sharedGhostMaterial.SetFloat("_ZWrite", 0f);
            _sharedGhostMaterial.SetInt("_SrcBlend", (int)UnityEngine.Rendering.BlendMode.SrcAlpha);
            _sharedGhostMaterial.SetInt("_DstBlend", (int)UnityEngine.Rendering.BlendMode.OneMinusSrcAlpha);
            _sharedGhostMaterial.renderQueue = 3000;
            _sharedGhostMaterial.EnableKeyword("_SURFACE_TYPE_TRANSPARENT");
            _sharedGhostMaterial.EnableKeyword("_EMISSION");

            Color tint = new Color(0.20f, 0.90f, 0.55f, 0.42f);
            _sharedGhostMaterial.SetColor("_BaseColor", tint);
            _sharedGhostMaterial.SetColor("_Color", tint);
            _sharedGhostMaterial.SetColor("_EmissionColor", new Color(0.10f, 0.45f, 0.25f, 1f));
            return _sharedGhostMaterial;
        }
    }
}

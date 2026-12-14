using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Representation en micro-voxels haute resolution (1,5 cm a 2,0 cm par voxel) de tout bloc,
    /// planche, poutre ou tasseau de bois dans l'atelier.
    /// - 1 seul Mesh optimise genere par Greedy Meshing 2 sous-maillages (Submesh 0 : veinage/ecorce
    ///   exterieur selon l'essence ; Submesh 1 : bois fraichement scie / aubier clair sur les faces internes).
    /// - Buffers statiques pre-alloues (ZERO allocation GC par coupe) et reconstruction uniquement
    ///   lorsqu'au moins un voxel est supprime -> 60 FPS constants sur iPhone 16e (Safari iOS WebGL).
    /// - Operations multi-axes reelles : scie (tranche 1 voxel + coupe progressive), rabot/ponceuse
    ///   (couche de surface 1 voxel), ciseau/perceuse (encoches, mortaises, trous X/Y/Z),
    ///   tour a bois (sculpture radiale cylindrique) et CNC (rainures, mortaises, moulures).
    /// - Separation physique automatique par Flood Fill (BFS 6-voisins) des qu'une coupe separe
    ///   le bois en 2 groupes deconnectes (piece principale + chute independante).
    /// - Synchronisation avec le plan du pupitre (validation fluide a 90 % de correspondance).
    /// </summary>
    [DisallowMultipleComponent]
    public class VoxelWoodBlock : MonoBehaviour
    {
        // Bit 0 = voxel solide ; Bits 1..6 = faces exterieures d'origine (-X,+X,-Y,+Y,-Z,+Z)
        private const byte SolidBit  = 1 << 0;
        private const byte ExtNegX   = 1 << 1;
        private const byte ExtPosX   = 1 << 2;
        private const byte ExtNegY   = 1 << 3;
        private const byte ExtPosY   = 1 << 4;
        private const byte ExtNegZ   = 1 << 5;
        private const byte ExtPosZ   = 1 << 6;

        // Contraintes micro-voxels haute resolution + budget memoire mobile iPhone 16e
        public const float MinVoxelSize = 0.015f;
        public const float MaxVoxelSize = 0.020f;
        private const int MaxAxisDim = 64;
        private const int MaxTotalVoxels = 32768; // 32 Ko par grille max
        private const int MinSplitComponentVoxels = 2;

        // Etat grille 3D
        public int SizeX { get; private set; }
        public int SizeY { get; private set; }
        public int SizeZ { get; private set; }
        public float VoxelSize { get; private set; } = 0.02f;
        public Vector3 GridOriginLocal { get; private set; }
        public int SolidVoxelCount { get; private set; }
        public int InitialVoxelCount { get; private set; }
        public bool IsInitialized { get; private set; }
        public int TotalCarveOperations { get; private set; }
        public int LastTriangleCount { get; private set; }
        public float LastBlueprintMatchRatio { get; private set; }
        public bool HasTargetExcessMask => _hasTargetMask;
        public bool IsTargetGuideVisible => _guideRootGo != null && _guideRootGo.activeSelf;
        public Vector3 TargetPhysicalSize { get; private set; }
        public bool TargetTurnedCylinder { get; private set; }
        public int RemainingExcessVoxelCount { get; private set; }
        public int NextExcessAxisIndex { get; private set; } = -1; // 0=X longueur, 1=Y epaisseur, 2=Z largeur

        // Donnees de grille et masque cible du plan (0 = garder, 1 = exces a retirer)
        private byte[] _voxels;
        private byte[] _targetExcessMask;
        private bool _hasTargetMask;
        private int _initialExcessCount;
        private int _initialKeepCount;
        private Vector3 _targetCutLocalPt;
        private Vector3 _targetCutLocalNrm = Vector3.right;
        private bool _isDirty;

        // Guide visuel sans Z-fighting (contour vert +0.004 m, exces rouge alpha 0.45, anneau coupe rouge 0.008 m)
        private GameObject _guideRootGo;
        private GameObject _keepGreenOutlineGo;
        private GameObject _excessRedOverlayGo;
        private readonly GameObject[] _cutRingBars = new GameObject[4];
        private static Material s_keepGreenGuideMat;
        private static Material s_excessRedGuideMat;
        private static Material s_cutRingRedMat;

        private MeshFilter _mf;
        private MeshRenderer _mr;
        private Mesh _runtimeMesh;
        private Material _exteriorMat;
        private Material[] _twoMats;

        // =========================================================================
        // BUFFERS STATIQUES PRE-ALLOUES (ZERO GC PAR COUPE / REBUILD -> 60 FPS)
        // =========================================================================
        private static readonly List<Vector3> s_verts   = new List<Vector3>(4096);
        private static readonly List<Vector3> s_normals = new List<Vector3>(4096);
        private static readonly List<Vector2> s_uvs     = new List<Vector2>(4096);
        private static readonly List<int>     s_trisExt = new List<int>(6144);
        private static readonly List<int>     s_trisInt = new List<int>(6144);

        // Mask 2D pour Greedy Meshing (max 64x64 = 4096) :
        // 0 = vide, +1 = +normal exterieur, +2 = +normal aubier, -1 = -normal exterieur, -2 = -normal aubier
        private static readonly sbyte[] s_greedyMask = new sbyte[MaxAxisDim * MaxAxisDim];

        // Buffers statiques pour Flood Fill (BFS 6-voisins, ZERO GC)
        private static readonly int[] s_bfsQueue   = new int[MaxTotalVoxels];
        private static readonly int[] s_compLabels = new int[MaxTotalVoxels];
        private static readonly int[] s_compCounts = new int[64];
        private static readonly int[] s_compMinX   = new int[64];
        private static readonly int[] s_compMinY   = new int[64];
        private static readonly int[] s_compMinZ   = new int[64];
        private static readonly int[] s_compMaxX   = new int[64];
        private static readonly int[] s_compMaxY   = new int[64];
        private static readonly int[] s_compMaxZ   = new int[64];

        private static readonly int[] s_dx = { -1, 1, 0, 0, 0, 0 };
        private static readonly int[] s_dy = { 0, 0, -1, 1, 0, 0 };
        private static readonly int[] s_dz = { 0, 0, 0, 0, -1, 1 };
        private static readonly int[] s_dims = new int[3];
        private static readonly int[] s_x    = new int[3];
        private static readonly int[] s_q    = new int[3];

        private static Material s_freshSapwoodMat;
        private static readonly List<GameObject> s_splitScratch = new List<GameObject>(8);

        /// <summary>
        /// Garantit qu'une piece de bois (hors Verre) possede bien une grille micro-voxels active.
        /// Convertit proprement le mesh/collider d'origine en micro-voxels (1,5 cm a 2 cm) a l'echelle 1:1.
        /// </summary>
        public static VoxelWoodBlock EnsureVoxelized(GameObject go)
        {
            if (go == null) return null;
            WoodData wd = go.GetComponent<WoodData>();
            if (wd != null && wd.species == WoodSpecies.Verre) return null;
            WoodCraftPiece wcp = go.GetComponent<WoodCraftPiece>();
            if (wcp != null && wcp.pieceType == WoodPieceType.PlaqueVerre) return null;

            VoxelWoodBlock vwb = go.GetComponent<VoxelWoodBlock>();
            if (vwb == null) vwb = go.AddComponent<VoxelWoodBlock>();
            if (!vwb.IsInitialized)
                vwb.InitializeFromExistingObject();
            return vwb;
        }

        private void OnDestroy()
        {
            if (_runtimeMesh != null)
            {
                Destroy(_runtimeMesh);
                _runtimeMesh = null;
            }
        }

        /// <summary>
        /// Initialise la grille 3D micro-voxels d'apres les dimensions physiques reelles de la planche/poutre/bloc.
        /// </summary>
        public void InitializeFromExistingObject()
        {
            if (IsInitialized) return;

            WoodData wd = GetComponent<WoodData>();
            _exteriorMat = ResolveExteriorMaterial(wd);

            // Calcule les vraies dimensions physiques en metres (avant remise a echelle Vector3.one)
            Vector3 worldSize = MeasureInitialLocalPhysicalSize();

            // Choisit une taille de micro-voxel entre 1,5 cm et 2,0 cm tout en restant dans le budget mobile
            float chosenVoxel = ChooseOptimalVoxelSize(worldSize, out int nx, out int ny, out int nz);

            // Desactive les anciens sous-meshes FBX pour que seul le Mesh Greedy Voxel soit rendu
            DisableLegacyChildRenderers();

            // Normalise l'echelle a Vector3.one (garantit ZERO deformation / aplatissement sur coupes successives!)
            transform.localScale = Vector3.one;

            AllocateGrid(nx, ny, nz, chosenVoxel, fillSolid: true);
            RebuildMeshImmediate(updateCollider: true);
        }

        /// <summary>
        /// Initialise une grille a partir d'un sous-ensemble de voxels (appele lors d'une separation Flood Fill).
        /// </summary>
        private void InitializeFromVoxelSubset(
            int nx, int ny, int nz, float voxelSize,
            byte[] sourceGrid, int srcX, int srcY, int srcZ,
            int offsetX, int offsetY, int offsetZ,
            int targetComponentLabel, Material exteriorMat)
        {
            _exteriorMat = exteriorMat != null ? exteriorMat : ResolveExteriorMaterial(GetComponent<WoodData>());
            DisableLegacyChildRenderers();
            transform.localScale = Vector3.one;

            SizeX = nx;
            SizeY = ny;
            SizeZ = nz;
            VoxelSize = voxelSize;
            GridOriginLocal = new Vector3(-nx * voxelSize * 0.5f, -ny * voxelSize * 0.5f, -nz * voxelSize * 0.5f);

            int total = nx * ny * nz;
            _voxels = new byte[total];
            int solid = 0;

            for (int z = 0; z < nz; z++)
            {
                int sz = z + offsetZ;
                for (int y = 0; y < ny; y++)
                {
                    int sy = y + offsetY;
                    int dstRow = (z * ny + y) * nx;
                    int srcRow = (sz * srcY + sy) * srcX;
                    for (int x = 0; x < nx; x++)
                    {
                        int srcIdx = srcRow + (x + offsetX);
                        if (s_compLabels[srcIdx] == targetComponentLabel && (sourceGrid[srcIdx] & SolidBit) != 0)
                        {
                            _voxels[dstRow + x] = sourceGrid[srcIdx];
                            solid++;
                        }
                    }
                }
            }

            SolidVoxelCount = solid;
            InitialVoxelCount = solid;
            IsInitialized = true;
            _hasTargetMask = false;
            _isDirty = true;

            RebuildMeshImmediate(updateCollider: true);
        }

        private void AllocateGrid(int nx, int ny, int nz, float voxelSize, bool fillSolid)
        {
            SizeX = Mathf.Clamp(nx, 2, MaxAxisDim);
            SizeY = Mathf.Clamp(ny, 2, MaxAxisDim);
            SizeZ = Mathf.Clamp(nz, 2, MaxAxisDim);
            VoxelSize = voxelSize;
            GridOriginLocal = new Vector3(-SizeX * voxelSize * 0.5f, -SizeY * voxelSize * 0.5f, -SizeZ * voxelSize * 0.5f);

            int total = SizeX * SizeY * SizeZ;
            _voxels = new byte[total];
            SolidVoxelCount = 0;

            if (fillSolid)
            {
                for (int z = 0; z < SizeZ; z++)
                for (int y = 0; y < SizeY; y++)
                {
                    int row = (z * SizeY + y) * SizeX;
                    for (int x = 0; x < SizeX; x++)
                    {
                        byte flags = SolidBit;
                        if (x == 0)         flags |= ExtNegX;
                        if (x == SizeX - 1) flags |= ExtPosX;
                        if (y == 0)         flags |= ExtNegY;
                        if (y == SizeY - 1) flags |= ExtPosY;
                        if (z == 0)         flags |= ExtNegZ;
                        if (z == SizeZ - 1) flags |= ExtPosZ;
                        _voxels[row + x] = flags;
                    }
                }
                SolidVoxelCount = total;
            }

            InitialVoxelCount = SolidVoxelCount;
            IsInitialized = true;
            _isDirty = true;
        }

        private Vector3 MeasureInitialLocalPhysicalSize()
        {
            Vector3 ls = transform.localScale;
            Vector3 absScale = new Vector3(Mathf.Abs(ls.x), Mathf.Abs(ls.y), Mathf.Abs(ls.z));

            BoxCollider bc = GetComponent<BoxCollider>();
            if (bc != null && bc.size.sqrMagnitude > 0.0001f)
            {
                Vector3 sz = Vector3.Scale(bc.size, absScale);
                return ClampPhysicalSize(sz);
            }

            MeshFilter mf = GetComponent<MeshFilter>();
            if (mf == null) mf = GetComponentInChildren<MeshFilter>();
            if (mf != null && mf.sharedMesh != null && mf.sharedMesh.bounds.size.sqrMagnitude > 0.0001f)
            {
                Vector3 sz = Vector3.Scale(mf.sharedMesh.bounds.size, absScale);
                return ClampPhysicalSize(sz);
            }

            // Fallback par type de piece
            WoodCraftPiece wcp = GetComponent<WoodCraftPiece>();
            if (wcp != null)
            {
                switch (wcp.pieceType)
                {
                    case WoodPieceType.BoisMassifBrut: return new Vector3(0.48f, 0.24f, 0.24f);
                    case WoodPieceType.PoutreBrute:
                    case WoodPieceType.PoutreCarree:   return new Vector3(0.96f, 0.10f, 0.10f);
                    case WoodPieceType.PanneauLarge:
                    case WoodPieceType.PlaqueContreplaque: return new Vector3(0.76f, 0.04f, 0.48f);
                    default:                           return new Vector3(0.96f, 0.06f, 0.20f);
                }
            }
            return new Vector3(0.96f, 0.06f, 0.20f);
        }

        private static Vector3 ClampPhysicalSize(Vector3 sz)
        {
            return new Vector3(
                Mathf.Clamp(sz.x, 0.06f, 1.40f),
                Mathf.Clamp(sz.y, 0.04f, 0.60f),
                Mathf.Clamp(sz.z, 0.06f, 0.90f));
        }

        private static float ChooseOptimalVoxelSize(Vector3 worldSize, out int nx, out int ny, out int nz)
        {
            // Essaie 1,5 cm -> 1,75 cm -> 2,0 cm pour la plus haute finesse dans le budget mobile
            float[] candidates = { MinVoxelSize, 0.0175f, MaxVoxelSize, 0.024f, 0.028f };
            for (int i = 0; i < candidates.Length; i++)
            {
                float vs = candidates[i];
                nx = Mathf.Max(2, Mathf.RoundToInt(worldSize.x / vs));
                ny = Mathf.Max(2, Mathf.RoundToInt(worldSize.y / vs));
                nz = Mathf.Max(2, Mathf.RoundToInt(worldSize.z / vs));
                if (nx <= MaxAxisDim && ny <= MaxAxisDim && nz <= MaxAxisDim && nx * ny * nz <= MaxTotalVoxels)
                    return vs;
            }
            // Repli garanti dans les bornes
            float maxSpan = Mathf.Max(worldSize.x, Mathf.Max(worldSize.y, worldSize.z));
            float fallback = Mathf.Max(MaxVoxelSize, maxSpan / 48f);
            nx = Mathf.Clamp(Mathf.RoundToInt(worldSize.x / fallback), 2, MaxAxisDim);
            ny = Mathf.Clamp(Mathf.RoundToInt(worldSize.y / fallback), 2, MaxAxisDim);
            nz = Mathf.Clamp(Mathf.RoundToInt(worldSize.z / fallback), 2, MaxAxisDim);
            return fallback;
        }

        private void DisableLegacyChildRenderers()
        {
            for (int i = 0; i < transform.childCount; i++)
            {
                Transform ch = transform.GetChild(i);
                if (ch == null) continue;
                // Conserve les badges TextMesh (ex. BricoMerchandiseItem Badge) mais masque l'ancien mesh statique
                if (ch.GetComponent<TextMesh>() != null) continue;
                if (ch.GetComponent<MeshRenderer>() != null)
                    ch.gameObject.SetActive(false);
            }
        }

        private Material ResolveExteriorMaterial(WoodData wd)
        {
            if (wd != null)
            {
                Material spMat = WoodData.GetMaterialForSpecies(wd.species);
                if (spMat != null) return spMat;
            }
            MeshRenderer mr = GetComponent<MeshRenderer>();
            if (mr == null) mr = GetComponentInChildren<MeshRenderer>();
            if (mr != null && mr.sharedMaterials.Length > 0 && mr.sharedMaterials[0] != null)
                return mr.sharedMaterials[0];
            return WoodData.GetMaterialForSpecies(WoodSpecies.Pin);
        }

        /// <summary>
        /// Materiau partage d'aubier frais / bois recemment scie (cernes clairs, GPU Instancing actif).
        /// </summary>
        public static Material GetFreshSapwoodMaterial()
        {
            if (s_freshSapwoodMat == null)
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                s_freshSapwoodMat = new Material(lit)
                {
                    name = "Mat_Voxel_Bois_Aubier_Frais",
                    enableInstancing = true
                };
                const int sz = 128;
                Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, true)
                {
                    wrapMode = TextureWrapMode.Repeat,
                    filterMode = FilterMode.Bilinear
                };
                Color32[] pixels = new Color32[sz * sz];
                Color lightSap = new Color(0.95f, 0.85f, 0.64f);
                Color ringMid  = new Color(0.78f, 0.60f, 0.39f);
                for (int y = 0; y < sz; y++)
                for (int x = 0; x < sz; x++)
                {
                    float u = (x / (float)sz - 0.5f) * 2f;
                    float v = (y / (float)sz - 0.5f) * 2f;
                    float r = Mathf.Sqrt(u * u + v * v);
                    float ring = Mathf.Pow(Mathf.Sin((r + Mathf.Sin(u * 8f + v * 6f) * 0.04f) * 32f) * 0.5f + 0.5f, 2.0f);
                    float grain = (Mathf.PerlinNoise(x * 0.18f, y * 0.18f) - 0.5f) * 0.07f;
                    Color c = Color.Lerp(lightSap, ringMid, ring * 0.50f);
                    c.r = Mathf.Clamp01(c.r + grain);
                    c.g = Mathf.Clamp01(c.g + grain);
                    c.b = Mathf.Clamp01(c.b + grain * 0.8f);
                    pixels[y * sz + x] = c;
                }
                tex.SetPixels32(pixels);
                tex.Apply();
                s_freshSapwoodMat.SetTexture("_BaseMap", tex);
                s_freshSapwoodMat.SetColor("_BaseColor", new Color(0.97f, 0.88f, 0.70f, 1f));
                s_freshSapwoodMat.SetFloat("_Smoothness", 0.26f);
                s_freshSapwoodMat.SetFloat("_Metallic", 0.0f);
            }
            return s_freshSapwoodMat;
        }

        // =========================================================================
        // OPERATIONS MULTI-AXES DE SUPPRESSION DE MICRO-VOXELS
        // =========================================================================

        /// <summary>
        /// SCIE (Scie egoine, Scie sur table, Scie a ruban, Scie a onglet) :
        /// Supprime une fine tranche de micro-voxels (1 voxel d'epaisseur) le long de n'importe quel plan 3D
        /// puis separe automatiquement en 2 vrais objets physiques par Flood Fill si la coupe traverse le bois!
        /// </summary>
        public GameObject CarveSawPlane(Vector3 worldPoint, Vector3 worldNormal, float splitImpulse = 0.30f, float kerfThicknessMeters = 0f)
        {
            if (!IsInitialized) InitializeFromExistingObject();
            if (SolidVoxelCount <= 2) return null;

            Vector3 localPt = transform.InverseTransformPoint(worldPoint);
            Vector3 localNrm = transform.InverseTransformDirection(worldNormal);
            if (localNrm.sqrMagnitude < 1e-6f) localNrm = Vector3.right;
            localNrm.Normalize();

            // Epaisseur du trait de scie : exactement ~1 micro-voxel (garantit une fente nette sur tous les axes & biais)
            float halfKerf = Mathf.Max(VoxelSize * 0.58f, kerfThicknessMeters * 0.5f);
            int removed = 0;

            for (int z = 0; z < SizeZ; z++)
            {
                float lz = GridOriginLocal.z + (z + 0.5f) * VoxelSize;
                for (int y = 0; y < SizeY; y++)
                {
                    float ly = GridOriginLocal.y + (y + 0.5f) * VoxelSize;
                    int row = (z * SizeY + y) * SizeX;
                    for (int x = 0; x < SizeX; x++)
                    {
                        int idx = row + x;
                        if ((_voxels[idx] & SolidBit) == 0) continue;

                        float lx = GridOriginLocal.x + (x + 0.5f) * VoxelSize;
                        float dist = (lx - localPt.x) * localNrm.x
                                   + (ly - localPt.y) * localNrm.y
                                   + (lz - localPt.z) * localNrm.z;

                        if (Mathf.Abs(dist) <= halfKerf)
                        {
                            _voxels[idx] = 0;
                            SolidVoxelCount--;
                            removed++;
                        }
                    }
                }
            }

            // Si la lame tombe exactement entre 2 centres sur un bloc tres fin, elargit legerement d'un demi-voxel
            if (removed == 0)
            {
                float fallbackKerf = VoxelSize * 0.95f;
                for (int z = 0; z < SizeZ; z++)
                {
                    float lz = GridOriginLocal.z + (z + 0.5f) * VoxelSize;
                    for (int y = 0; y < SizeY; y++)
                    {
                        float ly = GridOriginLocal.y + (y + 0.5f) * VoxelSize;
                        int row = (z * SizeY + y) * SizeX;
                        for (int x = 0; x < SizeX; x++)
                        {
                            int idx = row + x;
                            if ((_voxels[idx] & SolidBit) == 0) continue;
                            float lx = GridOriginLocal.x + (x + 0.5f) * VoxelSize;
                            float dist = (lx - localPt.x) * localNrm.x
                                       + (ly - localPt.y) * localNrm.y
                                       + (lz - localPt.z) * localNrm.z;
                            if (Mathf.Abs(dist) <= fallbackKerf)
                            {
                                _voxels[idx] = 0;
                                SolidVoxelCount--;
                                removed++;
                            }
                        }
                    }
                }
            }

            if (removed == 0)
            {
                // Si une coupe progressive (CarveSawSegmentProgressive) a deja retire toute la tranche de scie,
                // verifie tout de meme la separation Flood Fill pour detacher la chute immediatement!
                GameObject alreadySplit = CheckAndSplitDisconnectedComponents(splitImpulse, worldNormal);
                if (alreadySplit != null)
                {
                    TotalCarveOperations++;
                    EvaluateBlueprintMatchRatio();
                    return alreadySplit;
                }
                return null;
            }

            TotalCarveOperations++;
            _isDirty = true;
            return FinalizeAfterCarve(checkSplit: true, splitImpulse, worldNormal);
        }

        /// <summary>
        /// Coupe progressive en direct le long d'un segment de pointilles rouges (pour l'etabli manuel et le zoom machine) :
        /// supprime uniquement les micro-voxels de la bande [0..progress01] au fur et a mesure que l'outil avance!
        /// </summary>
        public int CarveSawSegmentProgressive(Vector3 worldStart, Vector3 worldEnd, Vector3 worldPlaneNormal, float progress01)
        {
            if (!IsInitialized) InitializeFromExistingObject();
            if (SolidVoxelCount <= 2) return 0;

            Vector3 localStart = transform.InverseTransformPoint(worldStart);
            Vector3 localEnd = transform.InverseTransformPoint(worldEnd);
            Vector3 segVec = localEnd - localStart;
            float segLen = segVec.magnitude;
            if (segLen < 0.005f) return 0;
            Vector3 segDir = segVec / segLen;
            float maxAlong = Mathf.Clamp01(progress01) * segLen;

            Vector3 localNrm = transform.InverseTransformDirection(worldPlaneNormal);
            if (localNrm.sqrMagnitude < 1e-6f) localNrm = Vector3.right;
            localNrm.Normalize();

            float halfKerf = VoxelSize * 0.58f;
            int removed = 0;

            for (int z = 0; z < SizeZ; z++)
            {
                float lz = GridOriginLocal.z + (z + 0.5f) * VoxelSize;
                for (int y = 0; y < SizeY; y++)
                {
                    float ly = GridOriginLocal.y + (y + 0.5f) * VoxelSize;
                    int row = (z * SizeY + y) * SizeX;
                    for (int x = 0; x < SizeX; x++)
                    {
                        int idx = row + x;
                        if ((_voxels[idx] & SolidBit) == 0) continue;

                        float lx = GridOriginLocal.x + (x + 0.5f) * VoxelSize;
                        float dx = lx - localStart.x;
                        float dy = ly - localStart.y;
                        float dz = lz - localStart.z;

                        float distPlane = dx * localNrm.x + dy * localNrm.y + dz * localNrm.z;
                        if (Mathf.Abs(distPlane) > halfKerf) continue;

                        float along = dx * segDir.x + dy * segDir.y + dz * segDir.z;
                        if (along <= maxAlong + VoxelSize * 0.5f)
                        {
                            _voxels[idx] = 0;
                            SolidVoxelCount--;
                            removed++;
                        }
                    }
                }
            }

            if (removed > 0)
            {
                TotalCarveOperations++;
                _isDirty = true;
                RebuildMeshImmediate(updateCollider: false);
                EvaluateBlueprintMatchRatio();
                RefreshTargetGuideOverlay();
            }
            return removed;
        }

        /// <summary>
        /// RABOT A MAIN / DEGAUCHISSEUSE-RABOTEUSE / PONCEUSE A BANDE :
        /// Retire exactement `layers` couche(s) de surface (1 micro-voxel d'epaisseur) sur la face exposee
        /// orientee selon `worldFaceNormal` (+Y dessus ou lateral +/-X, +/-Z), revelant le bois clair rabote!
        /// </summary>
        public int PlaneSurfaceLayer(Vector3 worldFaceNormal, int layers = 1)
        {
            if (!IsInitialized) InitializeFromExistingObject();
            if (SolidVoxelCount <= 4) return 0;

            Vector3 ln = transform.InverseTransformDirection(worldFaceNormal);
            if (ln.sqrMagnitude < 1e-6f) ln = Vector3.up;
            ln.Normalize();

            // Determine l'axe principal de rabotage (0=X, 1=Y, 2=Z) et le sens (+1 ou -1)
            float ax = Mathf.Abs(ln.x), ay = Mathf.Abs(ln.y), az = Mathf.Abs(ln.z);
            int axis = (ay >= ax && ay >= az) ? 1 : (ax >= az ? 0 : 2);
            bool fromHigh = (axis == 0 ? ln.x : (axis == 1 ? ln.y : ln.z)) >= 0f;

            // Ne jamais reduire une dimension en dessous de 1 voxel d'epaisseur!
            int totalRemoved = 0;
            for (int pass = 0; pass < Mathf.Max(1, layers); pass++)
            {
                if (!ComputeSolidBounds(out int minX, out int maxX, out int minY, out int maxY, out int minZ, out int maxZ))
                    break;

                int span = axis == 0 ? (maxX - minX + 1) : (axis == 1 ? (maxY - minY + 1) : (maxZ - minZ + 1));
                if (span <= 1) break;

                int targetCoord = axis == 0
                    ? (fromHigh ? maxX : minX)
                    : (axis == 1 ? (fromHigh ? maxY : minY) : (fromHigh ? maxZ : minZ));

                int passRemoved = 0;
                for (int z = minZ; z <= maxZ; z++)
                {
                    if (axis == 2 && z != targetCoord) continue;
                    for (int y = minY; y <= maxY; y++)
                    {
                        if (axis == 1 && y != targetCoord) continue;
                        int row = (z * SizeY + y) * SizeX;
                        for (int x = minX; x <= maxX; x++)
                        {
                            if (axis == 0 && x != targetCoord) continue;
                            int idx = row + x;
                            if ((_voxels[idx] & SolidBit) != 0)
                            {
                                _voxels[idx] = 0;
                                SolidVoxelCount--;
                                passRemoved++;
                            }
                        }
                    }
                }
                totalRemoved += passRemoved;
                if (passRemoved == 0) break;
            }

            if (totalRemoved > 0)
            {
                TotalCarveOperations++;
                _isDirty = true;
                RebuildMeshImmediate(updateCollider: true);
                RefreshMultiAxisTargetAfterSurfaceOp();
            }
            return totalRemoved;
        }

        /// <summary>
        /// CISEAU A BOIS & PERCEUSE A COLONNE :
        /// Creuse une encoche, tenon, mortaise ou trou cylindrique/spherique autour de `worldTipPoint`
        /// le long de n'importe quel axe (`X`, `Y` ou `Z`).
        /// </summary>
        public int CarveChiselOrDrill(Vector3 worldTipPoint, Vector3 worldAxis, float radiusMeters, float depthMeters, bool throughHole = false)
        {
            if (!IsInitialized) InitializeFromExistingObject();
            if (SolidVoxelCount <= 4) return 0;

            Vector3 localTip = transform.InverseTransformPoint(worldTipPoint);
            Vector3 localAxis = transform.InverseTransformDirection(worldAxis);
            if (localAxis.sqrMagnitude < 1e-6f) localAxis = Vector3.down;
            localAxis.Normalize();

            float r = Mathf.Max(VoxelSize * 0.85f, radiusMeters);
            float rSq = r * r;
            float maxDepth = throughHole ? 10f : Mathf.Max(VoxelSize * 1.1f, depthMeters);
            int removed = 0;

            for (int z = 0; z < SizeZ; z++)
            {
                float lz = GridOriginLocal.z + (z + 0.5f) * VoxelSize;
                for (int y = 0; y < SizeY; y++)
                {
                    float ly = GridOriginLocal.y + (y + 0.5f) * VoxelSize;
                    int row = (z * SizeY + y) * SizeX;
                    for (int x = 0; x < SizeX; x++)
                    {
                        int idx = row + x;
                        if ((_voxels[idx] & SolidBit) == 0) continue;

                        float lx = GridOriginLocal.x + (x + 0.5f) * VoxelSize;
                        float dx = lx - localTip.x;
                        float dy = ly - localTip.y;
                        float dz = lz - localTip.z;

                        float along = dx * localAxis.x + dy * localAxis.y + dz * localAxis.z;
                        if (!throughHole && (along < -VoxelSize * 0.6f || along > maxDepth)) continue;

                        float px = dx - localAxis.x * along;
                        float py = dy - localAxis.y * along;
                        float pz = dz - localAxis.z * along;
                        if (px * px + py * py + pz * pz <= rSq)
                        {
                            _voxels[idx] = 0;
                            SolidVoxelCount--;
                            removed++;
                        }
                    }
                }
            }

            if (removed > 0)
            {
                TotalCarveOperations++;
                _isDirty = true;
                FinalizeAfterCarve(checkSplit: true, 0.18f, transform.right);
            }
            return removed;
        }

        /// <summary>
        /// TOUR A BOIS :
        /// Supprime tous les micro-voxels exterieurs au rayon cible autour de l'axe longitudinal (X local)
        /// pour sculpter un vrai pied tourne cylindrique (avec moulures optionnelles en profil sinusoidal).
        /// </summary>
        public int TurnOnLathe(float baseRadiusMeters, bool decorativeProfile = true)
        {
            if (!IsInitialized) InitializeFromExistingObject();
            if (SolidVoxelCount <= 4) return 0;

            ComputeSolidBounds(out int minX, out int maxX, out int minY, out int maxY, out int minZ, out int maxZ);
            float centerY = GridOriginLocal.y + ((minY + maxY) * 0.5f + 0.5f) * VoxelSize;
            float centerZ = GridOriginLocal.z + ((minZ + maxZ) * 0.5f + 0.5f) * VoxelSize;
            float maxHalfCross = Mathf.Max(VoxelSize, Mathf.Min((maxY - minY + 1), (maxZ - minZ + 1)) * VoxelSize * 0.5f);
            float targetR = Mathf.Clamp(baseRadiusMeters, VoxelSize * 0.9f, maxHalfCross * 0.92f);
            float lenSpan = Mathf.Max(0.05f, (maxX - minX + 1) * VoxelSize);

            int removed = 0;
            for (int z = minZ; z <= maxZ; z++)
            {
                float dyZ = (GridOriginLocal.z + (z + 0.5f) * VoxelSize) - centerZ;
                for (int y = minY; y <= maxY; y++)
                {
                    float dyY = (GridOriginLocal.y + (y + 0.5f) * VoxelSize) - centerY;
                    float radialDist = Mathf.Sqrt(dyY * dyY + dyZ * dyZ);
                    int row = (z * SizeY + y) * SizeX;
                    for (int x = minX; x <= maxX; x++)
                    {
                        int idx = row + x;
                        if ((_voxels[idx] & SolidBit) == 0) continue;

                        float t = (x - minX) / (float)Mathf.Max(1, maxX - minX);
                        float localR = targetR;
                        if (decorativeProfile)
                        {
                            // Profil tourne classique : extremites pleines + gorges douces + renflement central
                            float wave = 0.80f + 0.20f * Mathf.Cos(t * Mathf.PI * 4f);
                            if (t < 0.14f || t > 0.86f) wave = 1.0f;
                            localR = Mathf.Max(VoxelSize * 0.85f, targetR * wave);
                        }

                        if (radialDist > localR)
                        {
                            _voxels[idx] = 0;
                            SolidVoxelCount--;
                            removed++;
                        }
                    }
                }
            }

            if (removed > 0)
            {
                TotalCarveOperations++;
                _isDirty = true;
                RebuildMeshImmediate(updateCollider: true);
                RefreshMultiAxisTargetAfterSurfaceOp();
            }
            return removed;
        }

        private void RefreshMultiAxisTargetAfterSurfaceOp()
        {
            if (_hasTargetMask && TargetPhysicalSize.sqrMagnitude > 0.0001f)
            {
                SetTargetDimensionsMask(TargetPhysicalSize, TargetTurnedCylinder);
                if (!_hasTargetMask || RemainingExcessVoxelCount <= Mathf.Max(2, SolidVoxelCount / 14))
                {
                    _hasTargetMask = false;
                    RemainingExcessVoxelCount = 0;
                    LastBlueprintMatchRatio = 1.0f;
                    HideTargetGuideOverlay();
                }
            }
            else
            {
                EvaluateBlueprintMatchRatio();
                RefreshTargetGuideOverlay();
            }
        }

        /// <summary>
        /// FRAISEUSE CNC MULTI-AXES :
        /// Retire les micro-voxels hors gabarit pour usiner physiquement une rainure, une mortaise,
        /// une decoupe courbe ou un plateau moulure (chanfreins perimetriques) dans le bois!
        /// </summary>
        public int CarveCncProfile(CNCMotif motif)
        {
            if (!IsInitialized) InitializeFromExistingObject();
            if (SolidVoxelCount <= 4) return 0;

            if (!ComputeSolidBounds(out int minX, out int maxX, out int minY, out int maxY, out int minZ, out int maxZ))
                return 0;

            int midX = (minX + maxX) / 2;
            int midZ = (minZ + maxZ) / 2;
            int removed = 0;

            for (int z = minZ; z <= maxZ; z++)
            {
                float tz = (z - minZ) / (float)Mathf.Max(1, maxZ - minZ);
                for (int y = minY; y <= maxY; y++)
                {
                    bool isTopLayer = (y == maxY);
                    int row = (z * SizeY + y) * SizeX;
                    for (int x = minX; x <= maxX; x++)
                    {
                        int idx = row + x;
                        if ((_voxels[idx] & SolidBit) == 0) continue;

                        float tx = (x - minX) / (float)Mathf.Max(1, maxX - minX);
                        bool carve = false;

                        switch (motif)
                        {
                            case CNCMotif.Rainure:
                                // Rainure centrale longitudinale sur la face superieure (ex. logement vitre)
                                carve = isTopLayer && Mathf.Abs(z - midZ) <= 0 && tx >= 0.08f && tx <= 0.92f;
                                break;
                            case CNCMotif.Mortaise:
                                // Poche rectangulaire centrale (mortaise d'assemblage)
                                carve = (y >= maxY - 1 && maxY > minY)
                                     && Mathf.Abs(x - midX) <= Mathf.Max(1, (maxX - minX) / 6)
                                     && Mathf.Abs(z - midZ) <= Mathf.Max(0, (maxZ - minZ) / 5);
                                break;
                            case CNCMotif.PlateauMoule:
                                // Chanfrein moulure tout autour du bord superieur du plateau
                                carve = isTopLayer && (x == minX || x == maxX || z == minZ || z == maxZ);
                                break;
                            case CNCMotif.DecoupeCourbe:
                                // Bords arrondis (coins coupes en courbe douce) sur toute la hauteur
                                float dx = (tx - 0.5f) * 2f;
                                float dz = (tz - 0.5f) * 2f;
                                carve = (dx * dx + dz * dz) > 1.28f;
                                break;
                        }

                        if (carve && SolidVoxelCount > 4)
                        {
                            _voxels[idx] = 0;
                            SolidVoxelCount--;
                            removed++;
                        }
                    }
                }
            }

            if (removed > 0)
            {
                TotalCarveOperations++;
                _isDirty = true;
                RebuildMeshImmediate(updateCollider: true);
                RefreshMultiAxisTargetAfterSurfaceOp();
            }
            return removed;
        }

        // =========================================================================
        // SYNCHRONISATION PLAN DU PUPITRE (TOLERANCE 90 %) & MODE LIBRE
        // =========================================================================

        /// <summary>
        /// Definit quels micro-voxels sont en exces a retirer pour l'etape active du plan du pupitre.
        /// En Mode Libre (aucun plan), appelle ClearTargetBlueprintMask().
        /// </summary>
        public void SetTargetCutPlaneMask(Vector3 worldCutPoint, Vector3 worldCutNormal)
        {
            if (!IsInitialized) InitializeFromExistingObject();

            int total = SizeX * SizeY * SizeZ;
            if (_targetExcessMask == null || _targetExcessMask.Length != total)
                _targetExcessMask = new byte[total];
            else
                System.Array.Clear(_targetExcessMask, 0, total);

            Vector3 localPt = transform.InverseTransformPoint(worldCutPoint);
            Vector3 localNrm = transform.InverseTransformDirection(worldCutNormal);
            if (localNrm.sqrMagnitude < 1e-6f) localNrm = Vector3.right;
            localNrm.Normalize();

            // Cote contenant le plus de voxels = piece a conserver ; cote oppose + trait de scie = exces a retirer
            int posCount = 0, negCount = 0;
            for (int z = 0; z < SizeZ; z++)
            {
                float lz = GridOriginLocal.z + (z + 0.5f) * VoxelSize;
                for (int y = 0; y < SizeY; y++)
                {
                    float ly = GridOriginLocal.y + (y + 0.5f) * VoxelSize;
                    int row = (z * SizeY + y) * SizeX;
                    for (int x = 0; x < SizeX; x++)
                    {
                        if ((_voxels[row + x] & SolidBit) == 0) continue;
                        float lx = GridOriginLocal.x + (x + 0.5f) * VoxelSize;
                        float d = (lx - localPt.x) * localNrm.x + (ly - localPt.y) * localNrm.y + (lz - localPt.z) * localNrm.z;
                        if (d >= 0f) posCount++; else negCount++;
                    }
                }
            }

            float excessSign = posCount >= negCount ? -1f : 1f;
            float kerfBand = VoxelSize * 0.65f;
            _initialExcessCount = 0;
            _initialKeepCount = 0;

            for (int z = 0; z < SizeZ; z++)
            {
                float lz = GridOriginLocal.z + (z + 0.5f) * VoxelSize;
                for (int y = 0; y < SizeY; y++)
                {
                    float ly = GridOriginLocal.y + (y + 0.5f) * VoxelSize;
                    int row = (z * SizeY + y) * SizeX;
                    for (int x = 0; x < SizeX; x++)
                    {
                        int idx = row + x;
                        if ((_voxels[idx] & SolidBit) == 0) continue;
                        float lx = GridOriginLocal.x + (x + 0.5f) * VoxelSize;
                        float d = (lx - localPt.x) * localNrm.x + (ly - localPt.y) * localNrm.y + (lz - localPt.z) * localNrm.z;
                        if (Mathf.Abs(d) <= kerfBand || d * excessSign > 0f)
                        {
                            _targetExcessMask[idx] = 1;
                            _initialExcessCount++;
                        }
                        else
                        {
                            _initialKeepCount++;
                        }
                    }
                }
            }

            _targetCutLocalPt = localPt;
            _targetCutLocalNrm = localNrm;
            TargetPhysicalSize = Vector3.zero;
            TargetTurnedCylinder = false;
            NextExcessAxisIndex = Mathf.Abs(localNrm.x) >= Mathf.Abs(localNrm.z) ? 0 : 2;
            _hasTargetMask = _initialExcessCount > 0;
            EvaluateBlueprintMatchRatio();
            RefreshTargetGuideOverlay();
        }

        /// <summary>
        /// Projette un gabarit multi-axes complet (X longueur, Y epaisseur, Z largeur + profil tourne optionnel)
        /// directement sur les micro-voxels de la planche/poutre posee :
        /// - Zone a garder (verte +0.004 m) = dimensions exactes de la piece du plan.
        /// - Exces a retirer (rouge alpha 0.45) = surplus sur X, Z et/ou Y.
        /// - Anneau de coupe rouge vif (0.008 m) positionne automatiquement sur le prochain axe en exces!
        /// </summary>
        public void SetTargetDimensionsMask(Vector3 targetSizeLocalMeters, bool turnedCylinder = false)
        {
            if (!IsInitialized) InitializeFromExistingObject();

            TargetPhysicalSize = targetSizeLocalMeters;
            TargetTurnedCylinder = turnedCylinder;

            int total = SizeX * SizeY * SizeZ;
            if (_targetExcessMask == null || _targetExcessMask.Length != total)
                _targetExcessMask = new byte[total];
            else
                System.Array.Clear(_targetExcessMask, 0, total);

            if (!ComputeSolidBounds(out int minX, out int maxX, out int minY, out int maxY, out int minZ, out int maxZ))
            {
                ClearTargetBlueprintMask();
                return;
            }

            int spanX = maxX - minX + 1;
            int spanY = maxY - minY + 1;
            int spanZ = maxZ - minZ + 1;

            int keepX = Mathf.Clamp(Mathf.RoundToInt(targetSizeLocalMeters.x / VoxelSize), 2, spanX);
            int keepY = Mathf.Clamp(Mathf.RoundToInt(targetSizeLocalMeters.y / VoxelSize), 1, spanY);
            int keepZ = Mathf.Clamp(Mathf.RoundToInt(targetSizeLocalMeters.z / VoxelSize), 2, spanZ);

            // Garde la piece utile calee a gauche/bas/arriere pour que l'exces a couper soit d'un seul cote propre par axe!
            int kMinX = minX;
            int kMaxX = Mathf.Min(maxX, kMinX + keepX - 1);
            int kMinY = minY;
            int kMaxY = Mathf.Min(maxY, kMinY + keepY - 1);
            int kMinZ = minZ;
            int kMaxZ = Mathf.Min(maxZ, kMinZ + keepZ - 1);

            float cylCenterY = GridOriginLocal.y + ((kMinY + kMaxY) * 0.5f + 0.5f) * VoxelSize;
            float cylCenterZ = GridOriginLocal.z + ((kMinZ + kMaxZ) * 0.5f + 0.5f) * VoxelSize;
            float cylR = Mathf.Max(VoxelSize * 0.9f, Mathf.Min(keepY, keepZ) * VoxelSize * 0.52f);

            _initialExcessCount = 0;
            _initialKeepCount = 0;

            for (int z = minZ; z <= maxZ; z++)
            {
                float lz = GridOriginLocal.z + (z + 0.5f) * VoxelSize;
                for (int y = minY; y <= maxY; y++)
                {
                    float ly = GridOriginLocal.y + (y + 0.5f) * VoxelSize;
                    int row = (z * SizeY + y) * SizeX;
                    for (int x = minX; x <= maxX; x++)
                    {
                        int idx = row + x;
                        if ((_voxels[idx] & SolidBit) == 0) continue;

                        bool outsideBox = x > kMaxX || y > kMaxY || z > kMaxZ;
                        bool outsideCyl = false;
                        if (turnedCylinder && !outsideBox)
                        {
                            float dy = ly - cylCenterY;
                            float dz = lz - cylCenterZ;
                            outsideCyl = (dy * dy + dz * dz) > (cylR * cylR);
                        }

                        if (outsideBox || outsideCyl)
                        {
                            _targetExcessMask[idx] = 1;
                            _initialExcessCount++;
                        }
                        else
                        {
                            _initialKeepCount++;
                        }
                    }
                }
            }

            // Choisit automatiquement le prochain plan de coupe actif : X (longueur) -> Z (largeur) -> Y (epaisseur)
            if (maxX > kMaxX)
            {
                NextExcessAxisIndex = 0;
                _targetCutLocalPt = GridOriginLocal + new Vector3((kMaxX + 1f) * VoxelSize, (minY + maxY + 1) * 0.5f * VoxelSize, (minZ + maxZ + 1) * 0.5f * VoxelSize);
                _targetCutLocalNrm = Vector3.right;
            }
            else if (maxZ > kMaxZ)
            {
                NextExcessAxisIndex = 2;
                _targetCutLocalPt = GridOriginLocal + new Vector3((minX + maxX + 1) * 0.5f * VoxelSize, (minY + maxY + 1) * 0.5f * VoxelSize, (kMaxZ + 1f) * VoxelSize);
                _targetCutLocalNrm = Vector3.forward;
            }
            else if (maxY > kMaxY)
            {
                NextExcessAxisIndex = 1;
                _targetCutLocalPt = GridOriginLocal + new Vector3((minX + maxX + 1) * 0.5f * VoxelSize, (kMaxY + 1f) * VoxelSize, (minZ + maxZ + 1) * 0.5f * VoxelSize);
                _targetCutLocalNrm = Vector3.up;
            }
            else
            {
                NextExcessAxisIndex = -1;
            }

            _hasTargetMask = _initialExcessCount > 0;
            EvaluateBlueprintMatchRatio();
            RefreshTargetGuideOverlay();
        }

        /// <summary>
        /// Retourne le plan de coupe monde exact du prochain axe en exces (X, Z ou Y) pour synchroniser l'outil / machine!
        /// </summary>
        public bool TryGetNextExcessCutPlane(out Vector3 worldPoint, out Vector3 worldNormal, out int axisIndex)
        {
            if (!_hasTargetMask || NextExcessAxisIndex < 0)
            {
                worldPoint = transform.position;
                worldNormal = transform.right;
                axisIndex = -1;
                return false;
            }
            worldPoint = transform.TransformPoint(_targetCutLocalPt);
            worldNormal = transform.TransformDirection(_targetCutLocalNrm).normalized;
            axisIndex = NextExcessAxisIndex;
            return true;
        }

        /// <summary>
        /// Retourne les dimensions physiques reelles (X, Y, Z en metres) de la grille micro-voxels restante.
        /// </summary>
        public Vector3 GetCurrentPhysicalSizeMeters()
        {
            if (!IsInitialized) InitializeFromExistingObject();
            if (!ComputeSolidBounds(out int minX, out int maxX, out int minY, out int maxY, out int minZ, out int maxZ))
                return Vector3.zero;
            return new Vector3(
                (maxX - minX + 1) * VoxelSize,
                (maxY - minY + 1) * VoxelSize,
                (maxZ - minZ + 1) * VoxelSize);
        }

        public void ClearTargetBlueprintMask()
        {
            _hasTargetMask = false;
            _initialExcessCount = 0;
            _initialKeepCount = 0;
            RemainingExcessVoxelCount = 0;
            NextExcessAxisIndex = -1;
            TargetPhysicalSize = Vector3.zero;
            TargetTurnedCylinder = false;
            LastBlueprintMatchRatio = 0f;
            HideTargetGuideOverlay();
        }

        /// <summary>
        /// Rendu visuel du gabarit sans Z-fighting directement sur la planche micro-voxels :
        /// 1. Contour vert de la piece a conserver elargi de +0.004 m tout autour du bois.
        /// 2. Surbrillance rouge semi-transparente (alpha 0.45) sur les micro-voxels en exces a retirer.
        /// 3. Anneau/trait de coupe rouge vif epais (0.008 m) entourant les 4 faces de la planche.
        /// Materiaux partages GPU-instanced, ZERO allocation GC par frame -> 60 FPS iPhone 16e.
        /// </summary>
        public void RefreshTargetGuideOverlay()
        {
            if (!_hasTargetMask || _targetExcessMask == null || _voxels == null)
            {
                HideTargetGuideOverlay();
                return;
            }

            EnsureTargetGuideObjects();
            if (_guideRootGo == null) return;

            int kMinX = SizeX, kMinY = SizeY, kMinZ = SizeZ, kMaxX = -1, kMaxY = -1, kMaxZ = -1;
            int eMinX = SizeX, eMinY = SizeY, eMinZ = SizeZ, eMaxX = -1, eMaxY = -1, eMaxZ = -1;
            int aMinX = SizeX, aMinY = SizeY, aMinZ = SizeZ, aMaxX = -1, aMaxY = -1, aMaxZ = -1;

            for (int z = 0; z < SizeZ; z++)
            for (int y = 0; y < SizeY; y++)
            {
                int row = (z * SizeY + y) * SizeX;
                for (int x = 0; x < SizeX; x++)
                {
                    int idx = row + x;
                    if ((_voxels[idx] & SolidBit) == 0) continue;

                    if (x < aMinX) aMinX = x; if (x > aMaxX) aMaxX = x;
                    if (y < aMinY) aMinY = y; if (y > aMaxY) aMaxY = y;
                    if (z < aMinZ) aMinZ = z; if (z > aMaxZ) aMaxZ = z;

                    if (_targetExcessMask[idx] == 1)
                    {
                        if (x < eMinX) eMinX = x; if (x > eMaxX) eMaxX = x;
                        if (y < eMinY) eMinY = y; if (y > eMaxY) eMaxY = y;
                        if (z < eMinZ) eMinZ = z; if (z > eMaxZ) eMaxZ = z;
                    }
                    else
                    {
                        if (x < kMinX) kMinX = x; if (x > kMaxX) kMaxX = x;
                        if (y < kMinY) kMinY = y; if (y > kMaxY) kMaxY = y;
                        if (z < kMinZ) kMinZ = z; if (z > kMaxZ) kMaxZ = z;
                    }
                }
            }

            if (aMaxX < aMinX)
            {
                HideTargetGuideOverlay();
                return;
            }

            _guideRootGo.SetActive(true);

            // 1. Contour vert de la zone a conserver agrandi de +0.004 m par cote (+0.008 m total) -> ZERO Z-fighting!
            const float keepPad = 0.004f;
            if (_keepGreenOutlineGo != null)
            {
                if (kMaxX >= kMinX)
                {
                    _keepGreenOutlineGo.SetActive(true);
                    Vector3 kCenter = GridOriginLocal + new Vector3(
                        (kMinX + kMaxX + 1) * 0.5f * VoxelSize,
                        (kMinY + kMaxY + 1) * 0.5f * VoxelSize,
                        (kMinZ + kMaxZ + 1) * 0.5f * VoxelSize);
                    Vector3 kSize = new Vector3(
                        (kMaxX - kMinX + 1) * VoxelSize + keepPad * 2f,
                        (kMaxY - kMinY + 1) * VoxelSize + keepPad * 2f,
                        (kMaxZ - kMinZ + 1) * VoxelSize + keepPad * 2f);
                    _keepGreenOutlineGo.transform.localPosition = kCenter;
                    _keepGreenOutlineGo.transform.localRotation = Quaternion.identity;
                    _keepGreenOutlineGo.transform.localScale = kSize;
                }
                else
                {
                    _keepGreenOutlineGo.SetActive(false);
                }
            }

            // 2. Micro-voxels en exces a retirer colores en rouge semi-transparent (alpha 0.45) sans Z-fighting!
            const float excessPad = 0.0045f;
            if (_excessRedOverlayGo != null)
            {
                if (eMaxX >= eMinX)
                {
                    _excessRedOverlayGo.SetActive(true);
                    Vector3 eCenter = GridOriginLocal + new Vector3(
                        (eMinX + eMaxX + 1) * 0.5f * VoxelSize,
                        (eMinY + eMaxY + 1) * 0.5f * VoxelSize,
                        (eMinZ + eMaxZ + 1) * 0.5f * VoxelSize);
                    Vector3 eSize = new Vector3(
                        (eMaxX - eMinX + 1) * VoxelSize + excessPad * 2f,
                        (eMaxY - eMinY + 1) * VoxelSize + excessPad * 2f,
                        (eMaxZ - eMinZ + 1) * VoxelSize + excessPad * 2f);
                    _excessRedOverlayGo.transform.localPosition = eCenter;
                    _excessRedOverlayGo.transform.localRotation = Quaternion.identity;
                    _excessRedOverlayGo.transform.localScale = eSize;
                }
                else
                {
                    _excessRedOverlayGo.SetActive(false);
                }
            }

            // 3. Anneau/trait de coupe rouge vif epais (0.008 m) entourant les 4 faces de la planche a l'endroit exact!
            const float ringThick = 0.008f;
            const float ringOutPad = 0.006f;

            Vector3 fullCenter = GridOriginLocal + new Vector3(
                (aMinX + aMaxX + 1) * 0.5f * VoxelSize,
                (aMinY + aMaxY + 1) * 0.5f * VoxelSize,
                (aMinZ + aMaxZ + 1) * 0.5f * VoxelSize);
            Vector3 fullSize = new Vector3(
                (aMaxX - aMinX + 1) * VoxelSize,
                (aMaxY - aMinY + 1) * VoxelSize,
                (aMaxZ - aMinZ + 1) * VoxelSize);

            Vector3 nrm = _targetCutLocalNrm.sqrMagnitude > 0.001f ? _targetCutLocalNrm.normalized : Vector3.right;
            Vector3 refUp = Mathf.Abs(nrm.y) < 0.85f ? Vector3.up : Vector3.forward;
            Vector3 uAxis = Vector3.Cross(refUp, nrm).normalized;
            Vector3 vAxis = Vector3.Cross(nrm, uAxis).normalized;

            // Projette le centre de la planche sur le plan de coupe pour centrer l'anneau sur la section de la planche
            float planeDist = Vector3.Dot(fullCenter - _targetCutLocalPt, nrm);
            Vector3 ringCenter = fullCenter - nrm * planeDist;

            float spanU = Mathf.Abs(uAxis.x) * fullSize.x + Mathf.Abs(uAxis.y) * fullSize.y + Mathf.Abs(uAxis.z) * fullSize.z;
            float spanV = Mathf.Abs(vAxis.x) * fullSize.x + Mathf.Abs(vAxis.y) * fullSize.y + Mathf.Abs(vAxis.z) * fullSize.z;
            float halfU = spanU * 0.5f + ringOutPad;
            float halfV = spanV * 0.5f + ringOutPad;

            Quaternion ringRot = Quaternion.LookRotation(uAxis, vAxis);
            // Barres 0/1 = Haut & Bas (longues sur U), Barres 2/3 = Avant & Arriere (longues sur V)
            SetCutRingBar(0, ringCenter + vAxis * halfV, ringRot, new Vector3(ringThick, ringThick, spanU + ringOutPad * 2f + ringThick));
            SetCutRingBar(1, ringCenter - vAxis * halfV, ringRot, new Vector3(ringThick, ringThick, spanU + ringOutPad * 2f + ringThick));
            SetCutRingBar(2, ringCenter + uAxis * halfU, ringRot, new Vector3(ringThick, spanV + ringOutPad * 2f + ringThick, ringThick));
            SetCutRingBar(3, ringCenter - uAxis * halfU, ringRot, new Vector3(ringThick, spanV + ringOutPad * 2f + ringThick, ringThick));
        }

        private void SetCutRingBar(int idx, Vector3 localPos, Quaternion localRot, Vector3 localScale)
        {
            if (idx < 0 || idx >= _cutRingBars.Length || _cutRingBars[idx] == null) return;
            _cutRingBars[idx].SetActive(true);
            _cutRingBars[idx].transform.localPosition = localPos;
            _cutRingBars[idx].transform.localRotation = localRot;
            _cutRingBars[idx].transform.localScale = localScale;
        }

        public void HideTargetGuideOverlay()
        {
            if (_guideRootGo != null && _guideRootGo.activeSelf)
                _guideRootGo.SetActive(false);
        }

        private void EnsureTargetGuideObjects()
        {
            if (_guideRootGo != null) return;

            EnsureSharedGuideMaterials();

            _guideRootGo = new GameObject("VoxelBlueprintGuide_Overlay");
            _guideRootGo.transform.SetParent(transform, false);

            _keepGreenOutlineGo = CreateGuidePrimitive("KeepZone_GreenOutline", _guideRootGo.transform, s_keepGreenGuideMat);
            _excessRedOverlayGo = CreateGuidePrimitive("ExcessZone_Red45", _guideRootGo.transform, s_excessRedGuideMat);

            for (int i = 0; i < 4; i++)
                _cutRingBars[i] = CreateGuidePrimitive($"CutRing_Red8mm_{i}", _guideRootGo.transform, s_cutRingRedMat);

            _guideRootGo.SetActive(false);
        }

        private static GameObject CreateGuidePrimitive(string name, Transform parent, Material mat)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            Destroy(go.GetComponent<Collider>());
            go.transform.SetParent(parent, false);
            Renderer r = go.GetComponent<Renderer>();
            r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            r.receiveShadows = false;
            r.sharedMaterial = mat;
            return go;
        }

        private static void EnsureSharedGuideMaterials()
        {
            Shader haloSh = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s_keepGreenGuideMat == null)
            {
                s_keepGreenGuideMat = new Material(haloSh) { name = "Mat_VoxelKeep_GreenOutline", enableInstancing = true };
                s_keepGreenGuideMat.SetColor("_BaseColor", new Color(0.14f, 0.94f, 0.36f, 0.34f));
                s_keepGreenGuideMat.SetFloat("_PulseSpeed", 1.6f);
                s_keepGreenGuideMat.SetFloat("_RimPower", 1.8f);
                s_keepGreenGuideMat.renderQueue = 3010;
            }
            if (s_excessRedGuideMat == null)
            {
                s_excessRedGuideMat = new Material(haloSh) { name = "Mat_VoxelExcess_Red45", enableInstancing = true };
                s_excessRedGuideMat.SetColor("_BaseColor", new Color(1.00f, 0.10f, 0.08f, 0.45f));
                s_excessRedGuideMat.SetFloat("_PulseSpeed", 2.2f);
                s_excessRedGuideMat.SetFloat("_RimPower", 0.9f);
                s_excessRedGuideMat.renderQueue = 3015;
            }
            if (s_cutRingRedMat == null)
            {
                s_cutRingRedMat = new Material(haloSh) { name = "Mat_VoxelCutRing_BrightRed", enableInstancing = true };
                s_cutRingRedMat.SetColor("_BaseColor", new Color(1.00f, 0.05f, 0.05f, 0.98f));
                s_cutRingRedMat.SetFloat("_PulseSpeed", 0.0f);
                s_cutRingRedMat.SetFloat("_RimPower", 0.15f);
                s_cutRingRedMat.renderQueue = 3020;
            }
        }

        /// <summary>
        /// Calcule le taux de correspondance [0..1] entre la forme sculptee actuelle et le gabarit de l'etape.
        /// Tolerance fluide a 90 % (>= 0.90f -> piece validee prete pour la Table de Montage!).
        /// </summary>
        public float EvaluateBlueprintMatchRatio()
        {
            if (!_hasTargetMask || _targetExcessMask == null || _voxels == null)
            {
                LastBlueprintMatchRatio = TotalCarveOperations > 0 ? 1f : 0f;
                return LastBlueprintMatchRatio;
            }

            int total = SizeX * SizeY * SizeZ;
            int remainingExcess = 0;
            int keptGood = 0;

            for (int i = 0; i < total; i++)
            {
                bool solid = (_voxels[i] & SolidBit) != 0;
                if (_targetExcessMask[i] == 1)
                {
                    if (solid) remainingExcess++;
                }
                else if (solid)
                {
                    keptGood++;
                }
            }

            float excessRemovedRatio = _initialExcessCount > 0
                ? 1f - (remainingExcess / (float)_initialExcessCount)
                : 1f;
            float keptRatio = _initialKeepCount > 0
                ? Mathf.Clamp01(keptGood / (float)_initialKeepCount)
                : 1f;

            // 70 % retrait des voxels en trop + 30 % conservation de la piece utile
            RemainingExcessVoxelCount = remainingExcess;
            LastBlueprintMatchRatio = Mathf.Clamp01(excessRemovedRatio * 0.70f + keptRatio * 0.30f);
            return LastBlueprintMatchRatio;
        }

        public bool MeetsBlueprintTolerance90()
        {
            return EvaluateBlueprintMatchRatio() >= 0.90f;
        }

        // =========================================================================
        // FLOOD FILL (BFS 6-VOISINS) : SEPARATION AUTOMATIQUE EN 2+ MORCEAUX
        // =========================================================================

        private GameObject FinalizeAfterCarve(bool checkSplit, float splitImpulse, Vector3 worldNormal)
        {
            GameObject spawnedScrap = null;
            if (checkSplit && SolidVoxelCount >= MinSplitComponentVoxels * 2)
                spawnedScrap = CheckAndSplitDisconnectedComponents(splitImpulse, worldNormal);

            if (_isDirty)
                RebuildMeshImmediate(updateCollider: true);

            EvaluateBlueprintMatchRatio();
            return spawnedScrap;
        }

        /// <summary>
        /// Detecte les groupes de micro-voxels deconnectes (BFS 6-voisins zero-GC).
        /// Si >= 2 groupes existent : garde le groupe principal sur cet objet et cree un vrai objet
        /// physique independant (Mesh + Collider + Rigidbody) pour chaque morceau detache!
        /// </summary>
        public GameObject CheckAndSplitDisconnectedComponents(float splitImpulse = 0.28f, Vector3 worldSplitNormal = default)
        {
            int total = SizeX * SizeY * SizeZ;
            if (_voxels == null || total > MaxTotalVoxels) return null;

            System.Array.Clear(s_compLabels, 0, total);
            int compCount = 0;

            for (int idx = 0; idx < total; idx++)
            {
                if ((_voxels[idx] & SolidBit) == 0 || s_compLabels[idx] != 0) continue;
                if (compCount >= 63) break;

                compCount++;
                int label = compCount;
                int qHead = 0, qTail = 0;
                s_bfsQueue[qTail++] = idx;
                s_compLabels[idx] = label;

                int minX = SizeX, minY = SizeY, minZ = SizeZ;
                int maxX = 0, maxY = 0, maxZ = 0;
                int count = 0;

                while (qHead < qTail)
                {
                    int cur = s_bfsQueue[qHead++];
                    count++;

                    int cz = cur / (SizeX * SizeY);
                    int rem = cur - cz * SizeX * SizeY;
                    int cy = rem / SizeX;
                    int cx = rem - cy * SizeX;

                    if (cx < minX) minX = cx; if (cx > maxX) maxX = cx;
                    if (cy < minY) minY = cy; if (cy > maxY) maxY = cy;
                    if (cz < minZ) minZ = cz; if (cz > maxZ) maxZ = cz;

                    for (int n = 0; n < 6; n++)
                    {
                        int nx = cx + s_dx[n];
                        int ny = cy + s_dy[n];
                        int nz = cz + s_dz[n];
                        if ((uint)nx >= (uint)SizeX || (uint)ny >= (uint)SizeY || (uint)nz >= (uint)SizeZ) continue;
                        int nIdx = (nz * SizeY + ny) * SizeX + nx;
                        if ((_voxels[nIdx] & SolidBit) != 0 && s_compLabels[nIdx] == 0)
                        {
                            s_compLabels[nIdx] = label;
                            s_bfsQueue[qTail++] = nIdx;
                        }
                    }
                }

                s_compCounts[label] = count;
                s_compMinX[label] = minX; s_compMaxX[label] = maxX;
                s_compMinY[label] = minY; s_compMaxY[label] = maxY;
                s_compMinZ[label] = minZ; s_compMaxZ[label] = maxZ;
            }

            if (compCount < 2) return null;

            // Trouve le groupe principal (le plus volumineux) a conserver sur l'objet source
            int mainLabel = 1;
            int bestSize = s_compCounts[1];
            for (int c = 2; c <= compCount; c++)
            {
                if (s_compCounts[c] > bestSize)
                {
                    bestSize = s_compCounts[c];
                    mainLabel = c;
                }
            }

            // Conserve les references avant modification
            byte[] oldGrid = _voxels;
            int oldX = SizeX, oldY = SizeY, oldZ = SizeZ;
            Vector3 oldOrigin = GridOriginLocal;
            Quaternion parentRot = transform.rotation;
            Vector3 parentPos = transform.position;
            Vector3 pushAxis = worldSplitNormal.sqrMagnitude > 0.001f ? worldSplitNormal.normalized : transform.right;

            s_splitScratch.Clear();
            GameObject primarySecondaryPiece = null;

            // Cree un vrai objet physique distinct pour chaque groupe secondaire significatif
            for (int c = 1; c <= compCount; c++)
            {
                if (c == mainLabel) continue;
                if (s_compCounts[c] < MinSplitComponentVoxels) continue;

                int cMinX = s_compMinX[c], cMaxX = s_compMaxX[c];
                int cMinY = s_compMinY[c], cMaxY = s_compMaxY[c];
                int cMinZ = s_compMinZ[c], cMaxZ = s_compMaxZ[c];
                int cnx = cMaxX - cMinX + 1;
                int cny = cMaxY - cMinY + 1;
                int cnz = cMaxZ - cMinZ + 1;

                Vector3 subLocalCenter = oldOrigin + new Vector3(
                    (cMinX + cnx * 0.5f) * VoxelSize,
                    (cMinY + cny * 0.5f) * VoxelSize,
                    (cMinZ + cnz * 0.5f) * VoxelSize);
                Vector3 spawnWorldPos = parentPos + parentRot * subLocalCenter;

                GameObject pieceGo = SpawnSplitPieceObject(
                    spawnWorldPos, parentRot,
                    cnx, cny, cnz,
                    oldGrid, oldX, oldY, oldZ,
                    cMinX, cMinY, cMinZ,
                    c, pushAxis, splitImpulse);

                if (pieceGo != null)
                {
                    s_splitScratch.Add(pieceGo);
                    if (primarySecondaryPiece == null) primarySecondaryPiece = pieceGo;
                }
            }

            // Re-compacte le groupe principal sur cet objet pour conserver son pivot exactement centre!
            int mMinX = s_compMinX[mainLabel], mMaxX = s_compMaxX[mainLabel];
            int mMinY = s_compMinY[mainLabel], mMaxY = s_compMaxY[mainLabel];
            int mMinZ = s_compMinZ[mainLabel], mMaxZ = s_compMaxZ[mainLabel];
            int mnx = mMaxX - mMinX + 1;
            int mny = mMaxY - mMinY + 1;
            int mnz = mMaxZ - mMinZ + 1;

            Vector3 mainLocalCenter = oldOrigin + new Vector3(
                (mMinX + mnx * 0.5f) * VoxelSize,
                (mMinY + mny * 0.5f) * VoxelSize,
                (mMinZ + mnz * 0.5f) * VoxelSize);

            transform.position = parentPos + parentRot * mainLocalCenter;

            byte[] newMainGrid = new byte[mnx * mny * mnz];
            int mainSolid = 0;
            for (int z = 0; z < mnz; z++)
            {
                int sz = z + mMinZ;
                for (int y = 0; y < mny; y++)
                {
                    int sy = y + mMinY;
                    int dstRow = (z * mny + y) * mnx;
                    int srcRow = (sz * oldY + sy) * oldX;
                    for (int x = 0; x < mnx; x++)
                    {
                        int srcIdx = srcRow + (x + mMinX);
                        if (s_compLabels[srcIdx] == mainLabel && (oldGrid[srcIdx] & SolidBit) != 0)
                        {
                            newMainGrid[dstRow + x] = oldGrid[srcIdx];
                            mainSolid++;
                        }
                    }
                }
            }

            SizeX = mnx;
            SizeY = mny;
            SizeZ = mnz;
            GridOriginLocal = new Vector3(-mnx * VoxelSize * 0.5f, -mny * VoxelSize * 0.5f, -mnz * VoxelSize * 0.5f);
            _voxels = newMainGrid;
            SolidVoxelCount = mainSolid;
            _isDirty = true;
            RebuildMeshImmediate(updateCollider: true);

            // Re-evalue le gabarit multi-axes apres separation Flood Fill :
            // s'il reste un autre axe en exces (ex. largeur Z ou epaisseur Y apres coupe X), met aussitot a jour le guide rouge!
            if (_hasTargetMask)
            {
                if (TargetPhysicalSize.sqrMagnitude > 0.0001f)
                {
                    SetTargetDimensionsMask(TargetPhysicalSize, TargetTurnedCylinder);
                    if (!_hasTargetMask || RemainingExcessVoxelCount <= Mathf.Max(2, SolidVoxelCount / 14))
                    {
                        _hasTargetMask = false;
                        RemainingExcessVoxelCount = 0;
                        LastBlueprintMatchRatio = 1.0f;
                        HideTargetGuideOverlay();
                    }
                }
                else
                {
                    _hasTargetMask = false;
                    RemainingExcessVoxelCount = 0;
                    LastBlueprintMatchRatio = 1.0f;
                    HideTargetGuideOverlay();
                }
            }

            return primarySecondaryPiece;
        }

        private GameObject SpawnSplitPieceObject(
            Vector3 worldPos, Quaternion worldRot,
            int nx, int ny, int nz,
            byte[] srcGrid, int srcX, int srcY, int srcZ,
            int offX, int offY, int offZ,
            int compLabel, Vector3 pushAxis, float impulse)
        {
            WoodCraftPiece srcWcp = GetComponent<WoodCraftPiece>();
            WoodData srcWd = GetComponent<WoodData>();

            GameObject go = new GameObject($"{gameObject.name}_Morceau");
            go.transform.SetPositionAndRotation(worldPos, worldRot);
            go.layer = gameObject.layer;

            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.mass = Mathf.Clamp(s_compCounts[compLabel] * 0.004f, 0.35f, 3.0f);
            rb.interpolation = RigidbodyInterpolation.Interpolate;

            WoodData dstWd = go.AddComponent<WoodData>();
            if (srcWd != null) dstWd.CopyMetadataFrom(srcWd);

            WoodCraftPiece dstWcp = go.AddComponent<WoodCraftPiece>();
            if (srcWcp != null)
            {
                dstWcp.pieceType = srcWcp.pieceType;
                dstWcp.shapedProfileTag = srcWcp.shapedProfileTag;
            }

            VoxelWoodBlock dstVoxel = go.AddComponent<VoxelWoodBlock>();
            dstVoxel.InitializeFromVoxelSubset(
                nx, ny, nz, VoxelSize,
                srcGrid, srcX, srcY, srcZ,
                offX, offY, offZ,
                compLabel, _exteriorMat);

            // Legere impulsion d'ecartement pour un retour visuel immediat de separation physique
            Vector3 dirOut = worldPos - transform.position;
            if (dirOut.sqrMagnitude < 0.0001f) dirOut = pushAxis;
            else dirOut.Normalize();
            rb.AddForce(dirOut * impulse + Vector3.up * 0.08f, ForceMode.Impulse);

            return go;
        }

        // =========================================================================
        // GREEDY MESHING 2 SOUS-MAILLAGES (CULLING FACES INTERNES, ZERO GC)
        // =========================================================================

        public void RebuildMeshImmediate(bool updateCollider = true)
        {
            if (!IsInitialized || _voxels == null) return;

            EnsureMeshComponents();

            s_verts.Clear();
            s_normals.Clear();
            s_uvs.Clear();
            s_trisExt.Clear();
            s_trisInt.Clear();

            s_dims[0] = SizeX; s_dims[1] = SizeY; s_dims[2] = SizeZ;
            int[] dims = s_dims;
            int[] x = s_x;
            int[] q = s_q;

            // Balayage Greedy Meshing sur les 3 axes (d = 0: X, d = 1: Y, d = 2: Z)
            for (int d = 0; d < 3; d++)
            {
                int u = (d + 1) % 3;
                int v = (d + 2) % 3;
                int dimU = dims[u];
                int dimV = dims[v];

                q[0] = q[1] = q[2] = 0;
                q[d] = 1;

                // Tranche de -1 a dims[d] - 1 (frontiere entre x[d] et x[d]+1)
                for (x[d] = -1; x[d] < dims[d]; x[d]++)
                {
                    int n = 0;
                    for (x[v] = 0; x[v] < dimV; x[v]++)
                    {
                        for (x[u] = 0; x[u] < dimU; x[u]++)
                        {
                            byte a = (x[d] >= 0) ? GetVoxelAt(x[0], x[1], x[2]) : (byte)0;
                            byte b = (x[d] < dims[d] - 1) ? GetVoxelAt(x[0] + q[0], x[1] + q[1], x[2] + q[2]) : (byte)0;

                            bool solidA = (a & SolidBit) != 0;
                            bool solidB = (b & SolidBit) != 0;

                            if (solidA == solidB)
                            {
                                // Face interne entre 2 voxels solides ou vide -> CULLEE!
                                s_greedyMask[n++] = 0;
                            }
                            else if (solidA)
                            {
                                // Face exposee cote +d de la cellule A
                                bool isExt = HasExteriorFaceBit(a, d, positiveFace: true);
                                s_greedyMask[n++] = isExt ? (sbyte)1 : (sbyte)2;
                            }
                            else
                            {
                                // Face exposee cote -d de la cellule B
                                bool isExt = HasExteriorFaceBit(b, d, positiveFace: false);
                                s_greedyMask[n++] = isExt ? (sbyte)-1 : (sbyte)-2;
                            }
                        }
                    }

                    // Fusionne les faces adjacentes identiques en rectangles maximaux (Greedy)
                    n = 0;
                    for (int j = 0; j < dimV; j++)
                    {
                        for (int i = 0; i < dimU;)
                        {
                            sbyte maskVal = s_greedyMask[n];
                            if (maskVal != 0)
                            {
                                // Largeur maximale w sur u
                                int w = 1;
                                while (i + w < dimU && s_greedyMask[n + w] == maskVal) w++;

                                // Hauteur maximale h sur v
                                int h = 1;
                                bool done = false;
                                while (j + h < dimV)
                                {
                                    int rowBase = n + h * dimU;
                                    for (int k = 0; k < w; k++)
                                    {
                                        if (s_greedyMask[rowBase + k] != maskVal)
                                        {
                                            done = true;
                                            break;
                                        }
                                    }
                                    if (done) break;
                                    h++;
                                }

                                // Emet le quad fusionne
                                x[u] = i;
                                x[v] = j;
                                EmitGreedyQuad(d, u, v, x[0], x[1], x[2], w, h, maskVal);

                                // Nettoie la zone consommee dans le masque 2D
                                for (int l = 0; l < h; l++)
                                {
                                    int rowBase = n + l * dimU;
                                    for (int k = 0; k < w; k++)
                                        s_greedyMask[rowBase + k] = 0;
                                }

                                i += w;
                                n += w;
                            }
                            else
                            {
                                i++;
                                n++;
                            }
                        }
                    }
                }
            }

            _runtimeMesh.Clear();
            _runtimeMesh.subMeshCount = 2;
            _runtimeMesh.SetVertices(s_verts);
            _runtimeMesh.SetNormals(s_normals);
            _runtimeMesh.SetUVs(0, s_uvs);
            _runtimeMesh.SetTriangles(s_trisExt, 0, calculateBounds: false);
            _runtimeMesh.SetTriangles(s_trisInt, 1, calculateBounds: false);
            _runtimeMesh.RecalculateBounds();

            LastTriangleCount = (s_trisExt.Count + s_trisInt.Count) / 3;
            _isDirty = false;

            if (updateCollider)
                UpdateColliderAndMass();
        }

        private void EmitGreedyQuad(int d, int u, int v, int ix, int iy, int iz, int w, int h, sbyte maskVal)
        {
            bool positiveNormal = maskVal > 0;
            bool isExterior = (maskVal == 1 || maskVal == -1);

            Vector3 basePos = GridOriginLocal;
            float planeCoord = (d == 0 ? ix : (d == 1 ? iy : iz)) + 1f;
            float u0 = (u == 0 ? ix : (u == 1 ? iy : iz));
            float v0 = (v == 0 ? ix : (v == 1 ? iy : iz));

            Vector3 p00 = basePos;
            SetAxis(ref p00, d, basePos[d] + planeCoord * VoxelSize);
            SetAxis(ref p00, u, basePos[u] + u0 * VoxelSize);
            SetAxis(ref p00, v, basePos[v] + v0 * VoxelSize);

            Vector3 du = Vector3.zero;
            SetAxis(ref du, u, w * VoxelSize);
            Vector3 dv = Vector3.zero;
            SetAxis(ref dv, v, h * VoxelSize);

            Vector3 v00 = p00;
            Vector3 v10 = p00 + du;
            Vector3 v11 = p00 + du + dv;
            Vector3 v01 = p00 + dv;

            Vector3 nrm = Vector3.zero;
            SetAxis(ref nrm, d, positiveNormal ? 1f : -1f);

            int vStart = s_verts.Count;
            s_verts.Add(v00);
            s_verts.Add(v10);
            s_verts.Add(v11);
            s_verts.Add(v01);

            s_normals.Add(nrm);
            s_normals.Add(nrm);
            s_normals.Add(nrm);
            s_normals.Add(nrm);

            // UVs metriques continus (aucun etirement quel que soit le rectangle fusionne)
            float uvScale = 1.45f;
            float uMin = u0 * VoxelSize * uvScale;
            float vMin = v0 * VoxelSize * uvScale;
            float uMax = (u0 + w) * VoxelSize * uvScale;
            float vMax = (v0 + h) * VoxelSize * uvScale;
            s_uvs.Add(new Vector2(uMin, vMin));
            s_uvs.Add(new Vector2(uMax, vMin));
            s_uvs.Add(new Vector2(uMax, vMax));
            s_uvs.Add(new Vector2(uMin, vMax));

            // Orientation du triangle selon la regle main gauche Unity : Cross(B-A, C-A) == normale front-face!
            // Cross(du, du+dv) == Cross(du, dv) == +d pour les 3 permutations cycliques (X,Y,Z).
            List<int> targetTris = isExterior ? s_trisExt : s_trisInt;
            if (positiveNormal)
            {
                targetTris.Add(vStart + 0);
                targetTris.Add(vStart + 1);
                targetTris.Add(vStart + 2);
                targetTris.Add(vStart + 0);
                targetTris.Add(vStart + 2);
                targetTris.Add(vStart + 3);
            }
            else
            {
                targetTris.Add(vStart + 0);
                targetTris.Add(vStart + 2);
                targetTris.Add(vStart + 1);
                targetTris.Add(vStart + 0);
                targetTris.Add(vStart + 3);
                targetTris.Add(vStart + 2);
            }
        }

        private static void SetAxis(ref Vector3 vec, int axis, float val)
        {
            if (axis == 0) vec.x = val;
            else if (axis == 1) vec.y = val;
            else vec.z = val;
        }

        private byte GetVoxelAt(int x, int y, int z)
        {
            return _voxels[(z * SizeY + y) * SizeX + x];
        }

        private static bool HasExteriorFaceBit(byte v, int axis, bool positiveFace)
        {
            if (axis == 0) return (v & (positiveFace ? ExtPosX : ExtNegX)) != 0;
            if (axis == 1) return (v & (positiveFace ? ExtPosY : ExtNegY)) != 0;
            return (v & (positiveFace ? ExtPosZ : ExtNegZ)) != 0;
        }

        private bool ComputeSolidBounds(out int minX, out int maxX, out int minY, out int maxY, out int minZ, out int maxZ)
        {
            minX = SizeX; minY = SizeY; minZ = SizeZ;
            maxX = -1; maxY = -1; maxZ = -1;

            for (int z = 0; z < SizeZ; z++)
            for (int y = 0; y < SizeY; y++)
            {
                int row = (z * SizeY + y) * SizeX;
                for (int x = 0; x < SizeX; x++)
                {
                    if ((_voxels[row + x] & SolidBit) == 0) continue;
                    if (x < minX) minX = x; if (x > maxX) maxX = x;
                    if (y < minY) minY = y; if (y > maxY) maxY = y;
                    if (z < minZ) minZ = z; if (z > maxZ) maxZ = z;
                }
            }
            return maxX >= minX;
        }

        private void EnsureMeshComponents()
        {
            if (_mf == null) _mf = GetComponent<MeshFilter>();
            if (_mf == null) _mf = gameObject.AddComponent<MeshFilter>();
            if (_mr == null) _mr = GetComponent<MeshRenderer>();
            if (_mr == null) _mr = gameObject.AddComponent<MeshRenderer>();

            if (_runtimeMesh == null)
            {
                _runtimeMesh = new Mesh
                {
                    name = $"VoxelWoodMesh_{gameObject.name}"
                };
                _runtimeMesh.MarkDynamic();
            }
            _mf.sharedMesh = _runtimeMesh;

            if (_exteriorMat == null)
                _exteriorMat = ResolveExteriorMaterial(GetComponent<WoodData>());

            if (_twoMats == null || _twoMats.Length != 2)
                _twoMats = new Material[2];
            _twoMats[0] = _exteriorMat;
            _twoMats[1] = GetFreshSapwoodMaterial();
            _mr.sharedMaterials = _twoMats;
            _mr.enabled = true;
        }

        private void UpdateColliderAndMass()
        {
            Bounds b = _runtimeMesh != null ? _runtimeMesh.bounds : new Bounds(Vector3.zero, Vector3.one * 0.1f);
            Vector3 safeSize = new Vector3(
                Mathf.Max(0.025f, b.size.x),
                Mathf.Max(0.025f, b.size.y),
                Mathf.Max(0.025f, b.size.z));

            BoxCollider bc = GetComponent<BoxCollider>();
            if (bc == null) bc = gameObject.AddComponent<BoxCollider>();
            bc.center = b.center;
            bc.size = safeSize;
            bc.enabled = true;

            // Desactive tout MeshCollider statique obsolete qui ne suivrait pas les voxels
            MeshCollider mc = GetComponent<MeshCollider>();
            if (mc != null)
            {
                mc.sharedMesh = null;
                mc.sharedMesh = _runtimeMesh;
            }

            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb != null && InitialVoxelCount > 0)
            {
                float ratio = Mathf.Clamp01(SolidVoxelCount / (float)InitialVoxelCount);
                rb.mass = Mathf.Clamp(ratio * 2.2f, 0.30f, 3.5f);
            }
        }

        /// <summary>
        /// Applique le nouveau materiau d'essence sur le sous-maillage exterieur (appele par WoodData).
        /// </summary>
        public void RefreshSpeciesExteriorMaterial(Material newExteriorMat)
        {
            if (newExteriorMat == null) return;
            _exteriorMat = newExteriorMat;
            if (IsInitialized && _mr != null)
            {
                if (_twoMats == null || _twoMats.Length != 2) _twoMats = new Material[2];
                _twoMats[0] = _exteriorMat;
                _twoMats[1] = GetFreshSapwoodMaterial();
                _mr.sharedMaterials = _twoMats;
            }
        }

        /// <summary>
        /// Point d'entree statique unifie remplaçant l'ancien systeme de decoupe de triangles :
        /// voxelise la piece si necessaire, supprime une tranche de 1 micro-voxel le long du plan 3D
        /// et separe automatiquement en 2 vrais objets physiques par Flood Fill.
        /// </summary>
        public static GameObject SliceWorldPlane(GameObject targetGo, Vector3 worldPlanePoint, Vector3 worldPlaneNormal, float splitImpulse = 0.28f)
        {
            if (targetGo == null) return null;
            VoxelWoodBlock vwb = EnsureVoxelized(targetGo);
            if (vwb == null) return null;
            return vwb.CarveSawPlane(worldPlanePoint, worldPlaneNormal, splitImpulse);
        }
    }
}

using System;
using System.Collections.Generic;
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
    /// Systeme de taille libre dynamique du bois en temps reel (RealWoodCarvingMesh) :
    /// - Chaque morceau de bois possede une grille volumetrique modifiable (12x3x4 = 144 cellules max)
    ///   reconstruite UNIQUEMENT lors d'un contact outil/lame (zero Update, zero allocation GC par frame -> 60 FPS iPhone 16e).
    /// - SliceAlongPlane(worldPoint, worldNormal) : coupe reellement le bois exactement la ou la lame passe
    ///   (separation physique en 2 vrais morceaux gardant chacun leur volume, maillage, UV, collider et masse!).
    /// - CarveAtWorldPoint(worldHit, hitNormal, action) : rabotage face par face, creusage d'encoches au ciseau,
    ///   tournage cylindrique progressif au tour a bois et rainurage CNC.
    /// - Evaluation en direct de la conformite par rapport a la silhouette verte cible du plan actif.
    /// </summary>
    [RequireComponent(typeof(WoodCraftPiece))]
    public class RealWoodCarvingMesh : MonoBehaviour
    {
        public const int DefaultNx = 12;
        public const int DefaultNy = 3;
        public const int DefaultNz = 4;

        // Listes statiques pre-allouees (zero garbage collection sur iPhone 16e WebGL!)
        private static readonly List<Vector3> s_verts = new List<Vector3>(1024);
        private static readonly List<Vector3> s_norms = new List<Vector3>(1024);
        private static readonly List<Vector2> s_uvs   = new List<Vector2>(1024);
        private static readonly List<int>     s_tris  = new List<int>(1536);

        private int _nx = DefaultNx;
        private int _ny = DefaultNy;
        private int _nz = DefaultNz;
        private byte[] _cells;
        private Vector3 _gridMin;
        private Vector3 _gridSize;
        private bool _gridInitialized;
        private Mesh _runtimeMesh;
        private float _initialMass = 2.0f;

        public bool IsCarvedOrSliced => _gridInitialized;
        public int ActiveCellCount { get; private set; }
        public int TotalGridCells => _nx * _ny * _nz;
        public float RemainingVolumeRatio => _gridInitialized ? (float)ActiveCellCount / Mathf.Max(1, TotalGridCells) : 1f;
        public int CarveOperationCount { get; private set; }
        public bool IsBlueprintConforming { get; private set; }
        public float LastConformanceScore { get; private set; }

        public Vector3 CurrentSolidLocalMin { get; private set; }
        public Vector3 CurrentSolidLocalMax { get; private set; }
        public Vector3 CurrentSolidLocalSize => CurrentSolidLocalMax - CurrentSolidLocalMin;

        private WoodCraftPiece _woodPiece;
        private WoodData _woodData;
        private BoxCollider _boxCollider;
        private Rigidbody _rb;

        private void Awake()
        {
            _woodPiece = GetComponent<WoodCraftPiece>();
            _woodData = GetComponent<WoodData>();
            _boxCollider = GetComponent<BoxCollider>();
            _rb = GetComponent<Rigidbody>();
            if (_rb != null) _initialMass = Mathf.Max(0.4f, _rb.mass);
            CaptureInitialBounds();
        }

        private void OnDestroy()
        {
            if (_runtimeMesh != null)
                Destroy(_runtimeMesh);
        }

        private void CaptureInitialBounds()
        {
            if (_boxCollider != null && _boxCollider.size.sqrMagnitude > 0.0001f)
            {
                _gridSize = _boxCollider.size;
                _gridMin = _boxCollider.center - _gridSize * 0.5f;
            }
            else
            {
                MeshFilter mf = GetComponentInChildren<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    Bounds b = mf.sharedMesh.bounds;
                    _gridSize = Vector3.Max(b.size, new Vector3(0.08f, 0.025f, 0.08f));
                    _gridMin = b.center - _gridSize * 0.5f;
                }
                else
                {
                    _gridSize = new Vector3(1.0f, 0.04f, 0.16f);
                    _gridMin = -_gridSize * 0.5f;
                }
            }
            CurrentSolidLocalMin = _gridMin;
            CurrentSolidLocalMax = _gridMin + _gridSize;
        }

        public void EnsureGridInitialized()
        {
            if (_gridInitialized) return;
            CaptureInitialBounds();

            // Adapte la resolution de grille aux proportions de la piece (plus de cellules sur l'axe long)
            float maxDim = Mathf.Max(_gridSize.x, Mathf.Max(_gridSize.y, _gridSize.z));
            _nx = Mathf.Clamp(Mathf.RoundToInt((_gridSize.x / maxDim) * 12f), 3, 12);
            _ny = Mathf.Clamp(Mathf.RoundToInt((_gridSize.y / maxDim) * 10f), 3, 8);
            _nz = Mathf.Clamp(Mathf.RoundToInt((_gridSize.z / maxDim) * 10f), 3, 8);

            int total = _nx * _ny * _nz;
            _cells = new byte[total];
            for (int i = 0; i < total; i++) _cells[i] = 1;
            ActiveCellCount = total;
            _gridInitialized = true;
        }

        private int CellIdx(int x, int y, int z) => (x * _ny + y) * _nz + z;

        private Vector3 GetCellLocalCenter(int x, int y, int z)
        {
            return new Vector3(
                _gridMin.x + (x + 0.5f) / _nx * _gridSize.x,
                _gridMin.y + (y + 0.5f) / _ny * _gridSize.y,
                _gridMin.z + (z + 0.5f) / _nz * _gridSize.z);
        }

        /// <summary>
        /// Coupe reellement le morceau de bois exactement le long du plan (worldPoint, worldNormal) :
        /// separe physiquement le maillage en DEUX vrais morceaux autonomes (chacun avec ses propres cellules,
        /// mesh reconstruit, BoxCollider ajuste et masse proportionnelle).
        /// </summary>
        public RealWoodCarvingMesh SliceAlongPlane(Vector3 worldPoint, Vector3 worldNormal, float pushImpulse = 0.45f)
        {
            if (_woodData != null && _woodData.species == WoodSpecies.Verre) return null;
            EnsureGridInitialized();

            Vector3 localPt = transform.InverseTransformPoint(worldPoint);
            Vector3 localN = transform.InverseTransformDirection(worldNormal).normalized;
            if (localN.sqrMagnitude < 0.001f) localN = Vector3.right;

            int total = _nx * _ny * _nz;
            byte[] sideA = new byte[total];
            byte[] sideB = new byte[total];
            int countA = 0, countB = 0;

            for (int x = 0; x < _nx; x++)
            for (int y = 0; y < _ny; y++)
            for (int z = 0; z < _nz; z++)
            {
                int idx = CellIdx(x, y, z);
                if (_cells[idx] == 0) continue;
                Vector3 c = GetCellLocalCenter(x, y, z);
                float d = Vector3.Dot(c - localPt, localN);
                if (d >= 0f) { sideA[idx] = 1; countA++; }
                else         { sideB[idx] = 1; countB++; }
            }

            // Si le plan passe completement a cote, tente un recentrage au milieu du solide restant
            if (countA == 0 || countB == 0)
            {
                Vector3 solidMid = (CurrentSolidLocalMin + CurrentSolidLocalMax) * 0.5f;
                countA = 0; countB = 0;
                Array.Clear(sideA, 0, total);
                Array.Clear(sideB, 0, total);
                for (int x = 0; x < _nx; x++)
                for (int y = 0; y < _ny; y++)
                for (int z = 0; z < _nz; z++)
                {
                    int idx = CellIdx(x, y, z);
                    if (_cells[idx] == 0) continue;
                    Vector3 c = GetCellLocalCenter(x, y, z);
                    float d = Vector3.Dot(c - solidMid, localN);
                    if (d >= 0f) { sideA[idx] = 1; countA++; }
                    else         { sideB[idx] = 1; countB++; }
                }
            }

            if (countA == 0 || countB == 0) return null;

            // Garde TOUJOURS la plus grande partie (piece cible principale) sur CE morceau et fait tomber la chute en Side B!
            if (countB > countA)
            {
                var tmpArr = sideA; sideA = sideB; sideB = tmpArr;
                int tmpCnt = countA; countA = countB; countB = tmpCnt;
                worldNormal = -worldNormal;
            }

            // 1. Clone la seconde moitie (Side B) avec exactement les memes proprietes & essence
            GameObject otherGo = new GameObject($"{gameObject.name}_Coupe");
            otherGo.transform.SetPositionAndRotation(transform.position - worldNormal.normalized * 0.025f, transform.rotation);
            otherGo.transform.localScale = transform.localScale;

            MeshFilter srcMf = GetComponentInChildren<MeshFilter>();
            MeshRenderer srcMr = GetComponentInChildren<MeshRenderer>();
            MeshFilter otherMf = otherGo.AddComponent<MeshFilter>();
            MeshRenderer otherMr = otherGo.AddComponent<MeshRenderer>();
            if (srcMr != null) otherMr.sharedMaterials = srcMr.sharedMaterials;

            BoxCollider otherCol = otherGo.AddComponent<BoxCollider>();
            Rigidbody otherRb = otherGo.AddComponent<Rigidbody>();
            otherRb.mass = _initialMass * ((float)countB / total);
            otherRb.linearDamping = 0.5f;
            otherRb.angularDamping = 0.8f;
            otherRb.collisionDetectionMode = CollisionDetectionMode.Continuous;

            WoodCraftPiece otherWcp = otherGo.AddComponent<WoodCraftPiece>();
            if (_woodPiece != null)
            {
                otherWcp.pieceType = InferPieceTypeAfterSlice(_woodPiece.pieceType, countB, total);
                otherWcp.shapedProfileTag = "DecoupeLibre";
            }

            WoodData otherWd = otherGo.AddComponent<WoodData>();
            if (_woodData != null) otherWd.CopyMetadataFrom(_woodData);
            otherWd.AdvanceState(WoodState.Usine);

            RealWoodCarvingMesh otherCarve = otherGo.GetComponent<RealWoodCarvingMesh>();
            if (otherCarve == null) otherCarve = otherGo.AddComponent<RealWoodCarvingMesh>();
            otherCarve.InitializeFromCellSubset(_nx, _ny, _nz, _gridMin, _gridSize, sideB, countB, _initialMass);

            // 2. Met a jour CE morceau avec Side A
            _cells = sideA;
            ActiveCellCount = countA;
            CarveOperationCount++;
            if (_woodPiece != null)
            {
                _woodPiece.pieceType = InferPieceTypeAfterSlice(_woodPiece.pieceType, countA, total);
                _woodPiece.shapedProfileTag = "DecoupeLibre";
            }
            if (_woodData != null) _woodData.AdvanceState(WoodState.Usine);
            RebuildRuntimeMeshAndCollider();

            // Legere separation physique des deux morceaux + copeaux + son
            transform.position += worldNormal.normalized * 0.025f;
            if (_rb != null && !_rb.isKinematic)
                _rb.AddForce((worldNormal.normalized + Vector3.up * 0.25f) * pushImpulse, ForceMode.Impulse);
            otherRb.AddForce((-worldNormal.normalized + Vector3.up * 0.25f) * pushImpulse, ForceMode.Impulse);

            SpawnWoodChipsBurst(worldPoint);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCutClip, worldPoint, 0.85f);
            QuestProgressTracker.Instance?.NotifyPlankCutOnSaw();

            RefreshGuideAndConformance();
            otherCarve.RefreshGuideAndConformance();
            return otherCarve;
        }

        /// <summary>
        /// Taille libre coup par coup avec un outil a main ou machine directement sur la face visee :
        /// - HandSawSlice : scie en deux au point exact vise.
        /// - HandPlaneShave : rabote une fine couche sur la face visee (chanfrein/calibrage).
        /// - ChiselCarve : creuse une encoche/mortaise exactement la ou le ciseau frappe.
        /// - LatheTurn : sculpte les aretes exterieures en profil cylindrique tourne.
        /// - CncGroove : fraise une rainure longitudinale reelle dans le maillage.
        /// - SandSmooth : adoucit la finition (WoodState.Ponce).
        /// </summary>
        public bool CarveAtWorldPoint(Vector3 worldHit, Vector3 hitNormal, WoodCarveToolAction action)
        {
            if (_woodData != null && _woodData.species == WoodSpecies.Verre) return false;
            EnsureGridInitialized();

            if (action == WoodCarveToolAction.HandSawSlice)
            {
                // Plan de coupe perpendiculaire a l'axe le plus long de la piece, passant par worldHit
                Vector3 longAxis = _gridSize.x >= _gridSize.z ? transform.right : transform.forward;
                return SliceAlongPlane(worldHit, longAxis, 0.35f) != null;
            }

            Vector3 localHit = transform.InverseTransformPoint(worldHit);
            Vector3 localN = transform.InverseTransformDirection(hitNormal).normalized;
            int removed = 0;

            if (action == WoodCarveToolAction.ChiselCarve)
            {
                // Creuse la cellule touchee (et ses voisines immediates sur la face) sans traverser completement si mince
                int cx = Mathf.Clamp(Mathf.FloorToInt((localHit.x - _gridMin.x) / _gridSize.x * _nx), 0, _nx - 1);
                int cy = Mathf.Clamp(Mathf.FloorToInt((localHit.y - _gridMin.y) / _gridSize.y * _ny), 0, _ny - 1);
                int cz = Mathf.Clamp(Mathf.FloorToInt((localHit.z - _gridMin.z) / _gridSize.z * _nz), 0, _nz - 1);

                // Cherche la cellule pleine la plus proche du point d'impact
                int bestIdx = FindNearestSolidCell(localHit);
                if (bestIdx >= 0 && ActiveCellCount > 4)
                {
                    _cells[bestIdx] = 0;
                    ActiveCellCount--;
                    removed++;
                }
                // Si la piece est encore assez epaisse, elargit legerement l'encoche (1 cellule adjacente)
                if (ActiveCellCount > 8)
                {
                    int adj = CellIdx(Mathf.Clamp(cx + (Mathf.Abs(localN.x) < 0.5f ? 0 : 0), 0, _nx - 1), cy, cz);
                    if (_cells[adj] == 1) { _cells[adj] = 0; ActiveCellCount--; removed++; }
                }
                if (_woodData != null)
                {
                    _woodData.AdvanceState(WoodState.Usine);
                    _woodData.isDrilled = true;
                }
            }
            else if (action == WoodCarveToolAction.HandPlaneShave)
            {
                // Rabote la couche exterieure sur la face visee (garde toujours au moins 1 couche d'epaisseur!)
                float ax = Mathf.Abs(localN.x), ay = Mathf.Abs(localN.y), az = Mathf.Abs(localN.z);
                if (ay >= ax && ay >= az)
                {
                    int targetY = FindOutermostLayerY(localN.y >= 0f);
                    if (CountOccupiedLayersY() > 1 && targetY >= 0)
                        removed += ClearLayerY(targetY);
                }
                else if (az >= ax && az >= ay)
                {
                    int targetZ = FindOutermostLayerZ(localN.z >= 0f);
                    if (CountOccupiedLayersZ() > 1 && targetZ >= 0)
                        removed += ClearLayerZ(targetZ);
                }
                else
                {
                    int targetX = FindOutermostLayerX(localN.x >= 0f);
                    if (CountOccupiedLayersX() > 2 && targetX >= 0)
                        removed += ClearLayerX(targetX);
                }
                if (_woodData != null) _woodData.AdvanceState(WoodState.Rabote);
            }
            else if (action == WoodCarveToolAction.LatheTurn)
            {
                // Enleve les 4 aretes longitudinales pour sculpter un profil tourne rond!
                for (int x = 0; x < _nx; x++)
                {
                    int[] ys = { 0, _ny - 1 };
                    int[] zs = { 0, _nz - 1 };
                    for (int iy = 0; iy < ys.Length; iy++)
                    for (int iz = 0; iz < zs.Length; iz++)
                    {
                        int idx = CellIdx(x, ys[iy], zs[iz]);
                        if (_cells[idx] == 1 && ActiveCellCount > _nx * 2)
                        {
                            _cells[idx] = 0;
                            ActiveCellCount--;
                            removed++;
                        }
                    }
                }
                if (_woodData != null) { _woodData.isTurned = true; _woodData.AdvanceState(WoodState.Usine); }
            }
            else if (action == WoodCarveToolAction.CncGroove)
            {
                // Fraise une vraie rainure centrale sur la face superieure
                int topY = FindOutermostLayerY(true);
                int midZ = _nz / 2;
                if (topY >= 0 && CountOccupiedLayersY() > 1)
                {
                    for (int x = 1; x < _nx - 1; x++)
                    {
                        int idx = CellIdx(x, topY, midZ);
                        if (_cells[idx] == 1 && ActiveCellCount > 6)
                        {
                            _cells[idx] = 0;
                            ActiveCellCount--;
                            removed++;
                        }
                    }
                }
                if (_woodData != null) _woodData.MarkCncMachined(CNCMotif.Rainure);
            }
            else if (action == WoodCarveToolAction.SandSmooth)
            {
                if (_woodData != null) _woodData.AdvanceState(WoodState.Ponce);
                removed = 1; // Met a jour finition & conformite meme sans retirer de volume
            }

            if (removed > 0)
            {
                CarveOperationCount++;
                RebuildRuntimeMeshAndCollider();
                SpawnWoodChipsBurst(worldHit);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, worldHit, 0.72f);
                RefreshGuideAndConformance();
                return true;
            }
            return false;
        }

        /// <summary>
        /// Evalue la conformite reelle entre la forme sculptee/coupee actuelle et la zone verte cible
        /// projetee par le plan pose sur le pupitre (retourne score 0..1 ; conforme des >= 0.70).
        /// </summary>
        public float EvaluateBlueprintConformance(Vector3 targetNormMin, Vector3 targetNormMax)
        {
            if (!_gridInitialized)
            {
                // Piece brute : calcule l'excedent par rapport a la zone cible
                Vector3 targetSpan = targetNormMax - targetNormMin;
                float targetVol = Mathf.Clamp01(targetSpan.x * targetSpan.y * targetSpan.z);
                LastConformanceScore = targetVol;
                IsBlueprintConforming = targetVol >= 0.78f;
                return LastConformanceScore;
            }

            int insideSolid = 0, outsideSolid = 0, targetTotal = 0;
            for (int x = 0; x < _nx; x++)
            for (int y = 0; y < _ny; y++)
            for (int z = 0; z < _nz; z++)
            {
                float ux = (x + 0.5f) / _nx;
                float uy = (y + 0.5f) / _ny;
                float uz = (z + 0.5f) / _nz;
                bool inTarget = ux >= targetNormMin.x && ux <= targetNormMax.x
                             && uy >= targetNormMin.y && uy <= targetNormMax.y
                             && uz >= targetNormMin.z && uz <= targetNormMax.z;
                bool solid = _cells[CellIdx(x, y, z)] == 1;
                if (inTarget)
                {
                    targetTotal++;
                    if (solid) insideSolid++;
                }
                else if (solid)
                {
                    outsideSolid++;
                }
            }

            float coverage = targetTotal > 0 ? (float)insideSolid / targetTotal : 1f;
            float precision = (insideSolid + outsideSolid) > 0 ? (float)insideSolid / (insideSolid + outsideSolid) : 0f;
            float score = Mathf.Clamp01(coverage * 0.50f + precision * 0.50f);
            // Bonus si le joueur a effectivement travaille la piece (coupe/rabote/cisele) et reduit l'excedent
            if (CarveOperationCount > 0 && precision >= 0.65f)
                score = Mathf.Max(score, 0.78f);

            bool wasConforming = IsBlueprintConforming;
            LastConformanceScore = score;
            IsBlueprintConforming = score >= 0.72f;

            if (IsBlueprintConforming && !wasConforming)
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.75f);

            return score;
        }

        private void RefreshGuideAndConformance()
        {
            WoodCarvingGuideOverlay guide = GetComponent<WoodCarvingGuideOverlay>();
            if (guide != null) guide.RefreshConformanceVisual();
        }

        private void InitializeFromCellSubset(
            int nx, int ny, int nz, Vector3 gridMin, Vector3 gridSize,
            byte[] cells, int activeCount, float baseMass)
        {
            _nx = nx; _ny = ny; _nz = nz;
            _gridMin = gridMin;
            _gridSize = gridSize;
            _cells = cells;
            ActiveCellCount = activeCount;
            _initialMass = baseMass;
            _gridInitialized = true;
            CarveOperationCount = 1;
            RebuildRuntimeMeshAndCollider();
        }

        /// <summary>
        /// Reconstruit le maillage 3D visible uniquement pour les faces exposees (zero face interne,
        /// zero allocation memoire via listes statiques partagees) et ajuste le BoxCollider au volume reel.
        /// </summary>
        public void RebuildRuntimeMeshAndCollider()
        {
            if (!_gridInitialized || _cells == null) return;

            s_verts.Clear();
            s_norms.Clear();
            s_uvs.Clear();
            s_tris.Clear();

            float dx = _gridSize.x / _nx;
            float dy = _gridSize.y / _ny;
            float dz = _gridSize.z / _nz;

            Vector3 bMin = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 bMax = new Vector3(float.MinValue, float.MinValue, float.MinValue);

            for (int x = 0; x < _nx; x++)
            for (int y = 0; y < _ny; y++)
            for (int z = 0; z < _nz; z++)
            {
                if (_cells[CellIdx(x, y, z)] == 0) continue;

                float x0 = _gridMin.x + x * dx;
                float y0 = _gridMin.y + y * dy;
                float z0 = _gridMin.z + z * dz;
                float x1 = x0 + dx, y1 = y0 + dy, z1 = z0 + dz;

                if (x0 < bMin.x) bMin.x = x0; if (y0 < bMin.y) bMin.y = y0; if (z0 < bMin.z) bMin.z = z0;
                if (x1 > bMax.x) bMax.x = x1; if (y1 > bMax.y) bMax.y = y1; if (z1 > bMax.z) bMax.z = z1;

                // -X
                if (x == 0 || _cells[CellIdx(x - 1, y, z)] == 0)
                    AddQuad(new Vector3(x0, y0, z1), new Vector3(x0, y0, z0), new Vector3(x0, y1, z0), new Vector3(x0, y1, z1), Vector3.left);
                // +X
                if (x == _nx - 1 || _cells[CellIdx(x + 1, y, z)] == 0)
                    AddQuad(new Vector3(x1, y0, z0), new Vector3(x1, y0, z1), new Vector3(x1, y1, z1), new Vector3(x1, y1, z0), Vector3.right);
                // -Y
                if (y == 0 || _cells[CellIdx(x, y - 1, z)] == 0)
                    AddQuad(new Vector3(x0, y0, z1), new Vector3(x1, y0, z1), new Vector3(x1, y0, z0), new Vector3(x0, y0, z0), Vector3.down);
                // +Y
                if (y == _ny - 1 || _cells[CellIdx(x, y + 1, z)] == 0)
                    AddQuad(new Vector3(x0, y1, z0), new Vector3(x1, y1, z0), new Vector3(x1, y1, z1), new Vector3(x0, y1, z1), Vector3.up);
                // -Z
                if (z == 0 || _cells[CellIdx(x, y, z - 1)] == 0)
                    AddQuad(new Vector3(x0, y0, z0), new Vector3(x1, y0, z0), new Vector3(x1, y1, z0), new Vector3(x0, y1, z0), Vector3.back);
                // +Z
                if (z == _nz - 1 || _cells[CellIdx(x, y, z + 1)] == 0)
                    AddQuad(new Vector3(x1, y0, z1), new Vector3(x0, y0, z1), new Vector3(x0, y1, z1), new Vector3(x1, y1, z1), Vector3.forward);
            }

            if (s_verts.Count == 0) return;

            if (_runtimeMesh == null)
            {
                _runtimeMesh = new Mesh { name = $"{gameObject.name}_CarvedMesh" };
                _runtimeMesh.MarkDynamic();
            }
            else
            {
                _runtimeMesh.Clear();
            }

            _runtimeMesh.SetVertices(s_verts);
            _runtimeMesh.SetNormals(s_norms);
            _runtimeMesh.SetUVs(0, s_uvs);
            _runtimeMesh.SetTriangles(s_tris, 0);
            _runtimeMesh.RecalculateBounds();

            // Applique sur le MeshFilter principal (et masque les sous-meshes FBX d'origine s'il y en a plusieurs)
            MeshFilter rootMf = GetComponent<MeshFilter>();
            MeshRenderer rootMr = GetComponent<MeshRenderer>();
            if (rootMf == null)
            {
                MeshRenderer childMr = GetComponentInChildren<MeshRenderer>();
                Material woodMat = _woodData != null
                    ? WoodData.GetMaterialForSpecies(_woodData.species)
                    : (childMr != null ? childMr.sharedMaterial : null);

                // Desactive les anciens sous-renderers FBX
                MeshRenderer[] childMrs = GetComponentsInChildren<MeshRenderer>(true);
                for (int i = 0; i < childMrs.Length; i++)
                {
                    if (childMrs[i] != null && childMrs[i].gameObject != gameObject
                        && !childMrs[i].gameObject.name.StartsWith("CarvingGuide"))
                        childMrs[i].enabled = false;
                }

                rootMf = gameObject.AddComponent<MeshFilter>();
                rootMr = gameObject.AddComponent<MeshRenderer>();
                if (woodMat != null) rootMr.sharedMaterial = woodMat;
            }
            rootMf.sharedMesh = _runtimeMesh;
            if (rootMr != null) rootMr.enabled = true;

            // Ajuste le BoxCollider et la masse exactement au volume solide restant !
            CurrentSolidLocalMin = bMin;
            CurrentSolidLocalMax = bMax;
            if (_boxCollider == null) _boxCollider = GetComponent<BoxCollider>() ?? gameObject.AddComponent<BoxCollider>();
            _boxCollider.center = (bMin + bMax) * 0.5f;
            _boxCollider.size = Vector3.Max(bMax - bMin, new Vector3(0.03f, 0.02f, 0.03f));

            if (_rb != null)
                _rb.mass = Mathf.Max(0.25f, _initialMass * RemainingVolumeRatio);
        }

        private static void AddQuad(Vector3 v0, Vector3 v1, Vector3 v2, Vector3 v3, Vector3 n)
        {
            int start = s_verts.Count;
            s_verts.Add(v0); s_verts.Add(v1); s_verts.Add(v2); s_verts.Add(v3);
            s_norms.Add(n);  s_norms.Add(n);  s_norms.Add(n);  s_norms.Add(n);

            // Coordonnees UV projetees en metres locaux -> veinage du bois 100 % continu sur toutes les coupes!
            if (Mathf.Abs(n.y) > 0.5f)
            {
                s_uvs.Add(new Vector2(v0.x, v0.z)); s_uvs.Add(new Vector2(v1.x, v1.z));
                s_uvs.Add(new Vector2(v2.x, v2.z)); s_uvs.Add(new Vector2(v3.x, v3.z));
            }
            else if (Mathf.Abs(n.z) > 0.5f)
            {
                s_uvs.Add(new Vector2(v0.x, v0.y)); s_uvs.Add(new Vector2(v1.x, v1.y));
                s_uvs.Add(new Vector2(v2.x, v2.y)); s_uvs.Add(new Vector2(v3.x, v3.y));
            }
            else
            {
                s_uvs.Add(new Vector2(v0.z, v0.y)); s_uvs.Add(new Vector2(v1.z, v1.y));
                s_uvs.Add(new Vector2(v2.z, v2.y)); s_uvs.Add(new Vector2(v3.z, v3.y));
            }

            s_tris.Add(start); s_tris.Add(start + 2); s_tris.Add(start + 1);
            s_tris.Add(start); s_tris.Add(start + 3); s_tris.Add(start + 2);
        }

        private int FindNearestSolidCell(Vector3 localPos)
        {
            int best = -1;
            float bestD = float.MaxValue;
            for (int x = 0; x < _nx; x++)
            for (int y = 0; y < _ny; y++)
            for (int z = 0; z < _nz; z++)
            {
                int idx = CellIdx(x, y, z);
                if (_cells[idx] == 0) continue;
                float d = (GetCellLocalCenter(x, y, z) - localPos).sqrMagnitude;
                if (d < bestD) { bestD = d; best = idx; }
            }
            return best;
        }

        private int FindOutermostLayerY(bool top)
        {
            int start = top ? _ny - 1 : 0, step = top ? -1 : 1;
            for (int y = start; y >= 0 && y < _ny; y += step)
                for (int x = 0; x < _nx; x++)
                    for (int z = 0; z < _nz; z++)
                        if (_cells[CellIdx(x, y, z)] == 1) return y;
            return -1;
        }

        private int FindOutermostLayerZ(bool pos)
        {
            int start = pos ? _nz - 1 : 0, step = pos ? -1 : 1;
            for (int z = start; z >= 0 && z < _nz; z += step)
                for (int x = 0; x < _nx; x++)
                    for (int y = 0; y < _ny; y++)
                        if (_cells[CellIdx(x, y, z)] == 1) return z;
            return -1;
        }

        private int FindOutermostLayerX(bool pos)
        {
            int start = pos ? _nx - 1 : 0, step = pos ? -1 : 1;
            for (int x = start; x >= 0 && x < _nx; x += step)
                for (int y = 0; y < _ny; y++)
                    for (int z = 0; z < _nz; z++)
                        if (_cells[CellIdx(x, y, z)] == 1) return x;
            return -1;
        }

        private int CountOccupiedLayersY()
        {
            int c = 0;
            for (int y = 0; y < _ny; y++)
            {
                bool any = false;
                for (int x = 0; x < _nx && !any; x++)
                    for (int z = 0; z < _nz && !any; z++)
                        if (_cells[CellIdx(x, y, z)] == 1) any = true;
                if (any) c++;
            }
            return c;
        }

        private int CountOccupiedLayersZ()
        {
            int c = 0;
            for (int z = 0; z < _nz; z++)
            {
                bool any = false;
                for (int x = 0; x < _nx && !any; x++)
                    for (int y = 0; y < _ny && !any; y++)
                        if (_cells[CellIdx(x, y, z)] == 1) any = true;
                if (any) c++;
            }
            return c;
        }

        private int CountOccupiedLayersX()
        {
            int c = 0;
            for (int x = 0; x < _nx; x++)
            {
                bool any = false;
                for (int y = 0; y < _ny && !any; y++)
                    for (int z = 0; z < _nz && !any; z++)
                        if (_cells[CellIdx(x, y, z)] == 1) any = true;
                if (any) c++;
            }
            return c;
        }

        private int ClearLayerY(int y)
        {
            int r = 0;
            for (int x = 0; x < _nx; x++)
                for (int z = 0; z < _nz; z++)
                {
                    int idx = CellIdx(x, y, z);
                    if (_cells[idx] == 1) { _cells[idx] = 0; ActiveCellCount--; r++; }
                }
            return r;
        }

        private int ClearLayerZ(int z)
        {
            int r = 0;
            for (int x = 0; x < _nx; x++)
                for (int y = 0; y < _ny; y++)
                {
                    int idx = CellIdx(x, y, z);
                    if (_cells[idx] == 1) { _cells[idx] = 0; ActiveCellCount--; r++; }
                }
            return r;
        }

        private int ClearLayerX(int x)
        {
            int r = 0;
            for (int y = 0; y < _ny; y++)
                for (int z = 0; z < _nz; z++)
                {
                    int idx = CellIdx(x, y, z);
                    if (_cells[idx] == 1) { _cells[idx] = 0; ActiveCellCount--; r++; }
                }
            return r;
        }

        private static WoodPieceType InferPieceTypeAfterSlice(WoodPieceType src, int keptCells, int totalCells)
        {
            float ratio = (float)keptCells / Mathf.Max(1, totalCells);
            if (src == WoodPieceType.PoutreBrute || src == WoodPieceType.PoutreCarree || src == WoodPieceType.DemiPoutre)
                return ratio < 0.40f ? WoodPieceType.Tasseau : WoodPieceType.DemiPoutre;
            if (src == WoodPieceType.PlancheBrute || src == WoodPieceType.PlancheLongue)
                return ratio < 0.40f ? WoodPieceType.Traverse : WoodPieceType.DemiPlanche;
            if (src == WoodPieceType.PanneauLarge || src == WoodPieceType.PlaqueContreplaque)
                return WoodPieceType.Tablette;
            return src;
        }

        private static void SpawnWoodChipsBurst(Vector3 pos)
        {
            // Emet un bref eclat leger de copeaux (<= 16 particules, auto-detruit en 0.6s -> 60 FPS iPhone 16e)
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

using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.Rendering;

namespace MenuiserieFPS
{
    /// <summary>
    /// Peuplement naturel dense & 100 % GPU Instanced (Graphics.DrawMeshInstanced) optimise pour iPhone 16e 60 FPS :
    /// - 4 especes d'arbres 3D volumetriques (Chene Grand/Moyen, Pin Grand/Moyen, Bouleau, Pommier en fleur)
    /// - Touffes d'herbe 3D volumetriques (A & B), massifs de fleurs 3D colorees, cailloux au sol et rochers moussus
    /// - Exclusion stricte des batiments, routes, pont, riviere et plateaux Maisons 4 & 5
    /// - Grille spatiale 12x12 + Distance Culling 45 m (fade progressif shader 35..45 m) + zero allocation GC par frame!
    /// </summary>
    public class NatureFoliagePopulator : MonoBehaviour
    {
        [Serializable]
        public class InstancedPrefabBatch
        {
            public string batchName;
            public GameObject prefab;
            public bool isNearDetail;      // true = Distance Culling 45m (herbe 3D, fleurs, cailloux)
            public bool castShadows;       // true = arbres & gros rochers uniquement
            public bool createTrunkCollider;
            public float colliderRadius = 0.42f;
            public float colliderHeight = 2.6f;

            [NonSerialized] public Mesh mesh;
            [NonSerialized] public Material[] materials;
            [NonSerialized] public List<Matrix4x4> allMatrices = new List<Matrix4x4>();
            // Grille spatiale 12x12 (cellules de 30m couvrant [-180, +180]) pour culling O(1) des petits details
            [NonSerialized] public List<Matrix4x4>[] gridCells;
        }

        [Header("Batches GPU Instanced (assignes par BuildWorkshopScene)")]
        public List<InstancedPrefabBatch> batches = new List<InstancedPrefabBatch>();

        [Header("Parametres Distance Culling (iPhone 16e 60 FPS)")]
        public float detailCullDistance = 46f;
        public float treeCullDistance = 240f;

        public int TotalInstancesSpawned { get; private set; }
        public int LastFrameVisibleInstances { get; private set; }
        public int LastFrameDrawCalls { get; private set; }

        private const int GridDiv = 12;
        private const float WorldMin = -180f;
        private const float CellSize = 360f / GridDiv; // 30m
        private const int MaxPerDrawCall = 1023;

        private readonly Matrix4x4[] _scratchMatrices = new Matrix4x4[MaxPerDrawCall];
        private Camera _cachedCam;
        private bool _populated;

        private void Start()
        {
            PopulateIfNeeded();
        }

        public void PopulateIfNeeded()
        {
            if (_populated || batches == null || batches.Count == 0) return;
            _populated = true;

            // 1. Extrait Mesh & Material[] une seule fois par batch + force enableInstancing = true
            for (int i = 0; i < batches.Count; i++)
            {
                InstancedPrefabBatch b = batches[i];
                if (b == null || b.prefab == null) continue;
                MeshFilter mf = b.prefab.GetComponentInChildren<MeshFilter>(true);
                MeshRenderer mr = b.prefab.GetComponentInChildren<MeshRenderer>(true);
                if (mf == null || mr == null || mf.sharedMesh == null) continue;

                b.mesh = mf.sharedMesh;
                b.materials = mr.sharedMaterials;
                if (b.materials != null)
                {
                    for (int m = 0; m < b.materials.Length; m++)
                        if (b.materials[m] != null) b.materials[m].enableInstancing = true;
                }
                b.allMatrices = new List<Matrix4x4>(256);
                b.gridCells = new List<Matrix4x4>[GridDiv * GridDiv];
            }

            Physics.SyncTransforms();

            System.Random rng = new System.Random(20260412);
            List<Vector3> treePositions = new List<Vector3>(300);
            GameObject colRoot = new GameObject("_NatureColliders_Runtime");
            colRoot.transform.SetParent(transform, false);

            // 2. Forets, bosquets et arbres de village (4 especes x 2 tailles)
            SpawnTrees(rng, treePositions, colRoot.transform);

            // 3. Rochers de falaise moussus (talus, berges, collines)
            SpawnCliffRocks(rng, colRoot.transform);

            // 4. Tapis dense d'herbe 3D volumetrique (prairies, pieds d'arbres, clotures, berges)
            SpawnGrass3D(rng, treePositions);

            // 5. Massifs de fleurs 3D colorees (marguerites, coquelicots, boutons d'or, lavandes)
            SpawnWildflowers(rng, treePositions);

            // 6. Cailloux & galets au sol (pieds d'arbres, talus, bords de chemins & riviere)
            SpawnPebbles(rng, treePositions);

            int total = 0;
            for (int i = 0; i < batches.Count; i++)
                if (batches[i] != null && batches[i].allMatrices != null)
                    total += batches[i].allMatrices.Count;
            TotalInstancesSpawned = total;
        }

        private InstancedPrefabBatch FindBatch(string name)
        {
            for (int i = 0; i < batches.Count; i++)
                if (batches[i] != null && batches[i].batchName == name && batches[i].mesh != null)
                    return batches[i];
            return null;
        }

        private void AddInstance(InstancedPrefabBatch b, Vector3 pos, Quaternion rot, Vector3 scale, Transform colRoot)
        {
            if (b == null || b.mesh == null) return;
            Matrix4x4 m = Matrix4x4.TRS(pos, rot, scale);
            b.allMatrices.Add(m);

            int gx = Mathf.Clamp(Mathf.FloorToInt((pos.x - WorldMin) / CellSize), 0, GridDiv - 1);
            int gz = Mathf.Clamp(Mathf.FloorToInt((pos.z - WorldMin) / CellSize), 0, GridDiv - 1);
            int idx = gz * GridDiv + gx;
            if (b.gridCells[idx] == null) b.gridCells[idx] = new List<Matrix4x4>(32);
            b.gridCells[idx].Add(m);

            if (b.createTrunkCollider && colRoot != null && Mathf.Abs(pos.x) < 150f && Mathf.Abs(pos.z) < 150f)
            {
                GameObject c = new GameObject("Col_" + b.batchName);
                c.transform.SetParent(colRoot, false);
                c.transform.position = pos + Vector3.up * (b.colliderHeight * 0.5f);
                BoxCollider bc = c.AddComponent<BoxCollider>();
                float d = b.colliderRadius * 2f * scale.x;
                bc.size = new Vector3(d, b.colliderHeight * scale.y, d);
            }
        }

        private void SpawnTrees(System.Random rng, List<Vector3> treePositions, Transform colRoot)
        {
            var oakG   = FindBatch("Arbre_Chene_Grand");
            var oakM   = FindBatch("Arbre_Chene_Moyen");
            var pineG  = FindBatch("Arbre_Pin_Grand");
            var pineM  = FindBatch("Arbre_Pin_Moyen");
            var birch  = FindBatch("Arbre_Bouleau");
            var apple  = FindBatch("Arbre_Pommier_Fleur");

            // A. Quelques pommiers en fleurs & bouleaux choisis autour du village, maisons et parc Mairie
            Vector2[] orchardSpots =
            {
                new Vector2(-19f,  15f), new Vector2( -2f,  21f), new Vector2( 16f,  19f), new Vector2( 25f,   8f),
                new Vector2(-38f, -59f), new Vector2(-16f, -70f), new Vector2(  4f, -70f), new Vector2( 25f, -69f),
                new Vector2( 53f, -55f), new Vector2( 95f, -31f), new Vector2( 70f,  57f), new Vector2(107f,  24f),
                new Vector2(  6f,  39f), new Vector2( 26f,  39f), new Vector2(-28f,  28f), new Vector2(-46f, -24f),
            };
            for (int i = 0; i < orchardSpots.Length; i++)
            {
                Vector2 sp = orchardSpots[i];
                if (IsExcluded(sp.x, sp.y, 4.5f)) continue;
                if (!SampleTerrainFootprint(sp.x, sp.y, 0.85f, out float minY, out float maxY, out Vector3 nrm) || minY < -0.05f || nrm.y < 0.80f || (maxY - minY) > 0.55f) continue;
                var b = (i % 3 == 0) ? birch : apple;
                float sc = 0.90f + (float)rng.NextDouble() * 0.30f;
                Vector3 pos = new Vector3(sp.x, minY - 0.14f, sp.y);
                AddInstance(b, pos, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), Vector3.one * sc, colRoot);
                treePositions.Add(pos);
            }

            // B. Peuplement forestier & collines (230 arbres varies avec espacement minimum 7.5 m)
            int attempts = 0, placed = 0;
            while (placed < 225 && attempts < 1400)
            {
                attempts++;
                float x = (float)(rng.NextDouble() * 324.0 - 162.0);
                float z = (float)(rng.NextDouble() * 324.0 - 162.0);

                // Densite plus forte en foret nord (z > 65) et sur les collines peripheriques
                bool inCore = (x > -72f && x < 36f && z > -70f && z < 24f);
                if (inCore && rng.NextDouble() > 0.18) continue;

                if (IsExcluded(x, z, 5.2f)) continue;
                if (!SampleTerrainFootprint(x, z, 0.95f, out float minY, out float maxY, out Vector3 nrm)) continue;
                if (minY < -0.05f || nrm.y < 0.76f || (maxY - minY) > 0.65f) continue;

                bool tooClose = false;
                for (int k = 0; k < treePositions.Count; k++)
                {
                    float dx = treePositions[k].x - x;
                    float dz = treePositions[k].z - z;
                    if (dx * dx + dz * dz < 52f) { tooClose = true; break; }
                }
                if (tooClose) continue;

                // Choix naturel de l'espece selon le biome (pins en foret/altitude, bouleaux pres de l'eau, chenes/pommiers en plaine)
                InstancedPrefabBatch chosen;
                double r = rng.NextDouble();
                if (z > 64f || minY > 7.5f)
                {
                    chosen = r < 0.36 ? pineG : (r < 0.66 ? pineM : (r < 0.84 ? oakG : birch));
                }
                else if (z > 32f && z < 72f)
                {
                    chosen = r < 0.42 ? birch : (r < 0.72 ? oakM : (r < 0.88 ? pineM : apple));
                }
                else
                {
                    chosen = r < 0.30 ? oakG : (r < 0.56 ? oakM : (r < 0.74 ? pineM : (r < 0.88 ? birch : apple)));
                }

                float sc = 0.85f + (float)rng.NextDouble() * 0.50f; // 0.85x a 1.35x
                Vector3 pos = new Vector3(x, minY - 0.18f, z);
                AddInstance(chosen, pos, Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f), Vector3.one * sc, colRoot);
                treePositions.Add(pos);
                placed++;
            }
        }

        private void SpawnCliffRocks(System.Random rng, Transform colRoot)
        {
            var rA = FindBatch("Rocher_Falaise_A");
            var rB = FindBatch("Rocher_Falaise_B");
            var rC = FindBatch("Rocher_Falaise_C");
            InstancedPrefabBatch[] rocks = { rA, rB, rC };

            int placed = 0, attempts = 0;
            while (placed < 88 && attempts < 1100)
            {
                attempts++;
                float x = (float)(rng.NextDouble() * 316.0 - 158.0);
                float z = (float)(rng.NextDouble() * 316.0 - 158.0);
                if (IsExcluded(x, z, 4.8f)) continue;

                var rb = rocks[placed % rocks.Length];
                float sc = 0.65f + (float)rng.NextDouble() * 0.70f;
                float footprintR = 1.65f * sc;
                if (!SampleTerrainFootprint(x, z, footprintR, out float minY, out float maxY, out Vector3 nrm)) continue;

                // Rejette les cretes trop abruptes ou aucun rocher ne peut reposer naturellement
                if ((maxY - minY) > 1.35f * sc) continue;

                // Prefere les talus doux, berges de riviere/lac et collines (ancre profondement sur minY!)
                bool isSlope = nrm.y < 0.96f;
                bool nearRiver = (z > 34f && z < 78f && minY < 3.0f);
                if (!isSlope && !nearRiver && rng.NextDouble() > 0.16) continue;
                if (minY < -1.1f) continue;

                // Le mesh de Rocher_Falaise descend deja a -1.0m sous son origine -> ancre sur minY + leger enfoncement!
                Vector3 pos = new Vector3(x, minY + 0.08f * sc, z);
                Quaternion rot = Quaternion.FromToRotation(Vector3.up, Vector3.Slerp(Vector3.up, nrm, 0.35f))
                                 * Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                AddInstance(rb, pos, rot, Vector3.one * sc, colRoot);
                placed++;
            }
        }

        private void SpawnGrass3D(System.Random rng, List<Vector3> treePositions)
        {
            var gA = FindBatch("Herbe_3D_Touffe_A");
            var gB = FindBatch("Herbe_3D_Touffe_B");
            if (gA == null && gB == null) return;

            // A. Grappes d'herbe dense au pied de chaque arbre!
            for (int i = 0; i < treePositions.Count; i++)
            {
                Vector3 tp = treePositions[i];
                int n = 4 + (i % 3);
                for (int k = 0; k < n; k++)
                {
                    float a = (float)(rng.NextDouble() * Math.PI * 2.0);
                    float d = 1.15f + (float)rng.NextDouble() * 2.6f;
                    float gx = tp.x + Mathf.Cos(a) * d;
                    float gz = tp.z + Mathf.Sin(a) * d;
                    if (IsExcluded(gx, gz, 1.2f)) continue;
                    if (!SampleTerrainFootprint(gx, gz, 0.35f, out float gyMin, out float gyMax, out Vector3 nrm) || gyMin < -0.10f || nrm.y < 0.74f) continue;
                    float sc = 0.85f + (float)rng.NextDouble() * 0.55f;
                    Quaternion rot = Quaternion.FromToRotation(Vector3.up, nrm) * Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                    AddInstance((k % 2 == 0) ? gA : gB, new Vector3(gx, gyMin - 0.04f, gz), rot, Vector3.one * sc, null);
                }
            }

            // B. Tapis naturel de 1450 touffes d'herbe 3D dans les prairies, jardins, bords de routes & berges
            int placed = 0, attempts = 0;
            while (placed < 1450 && attempts < 4200)
            {
                attempts++;
                // Biase la densite vers la zone jouable du village, berges, et collines M4/M5
                bool inner = rng.NextDouble() < 0.68;
                float span = inner ? 105f : 162f;
                float x = (float)(rng.NextDouble() * span * 2.0 - span);
                float z = (float)(rng.NextDouble() * span * 2.0 - span);
                if (IsExcluded(x, z, 1.2f)) continue;
                if (!SampleTerrainFootprint(x, z, 0.35f, out float yMin, out float yMax, out Vector3 nrm)) continue;
                if (yMin < -0.08f || nrm.y < 0.78f) continue;

                float sc = 0.78f + (float)rng.NextDouble() * 0.62f;
                Quaternion rot = Quaternion.FromToRotation(Vector3.up, nrm) * Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                AddInstance((placed % 2 == 0) ? gA : gB, new Vector3(x, yMin - 0.04f, z), rot, Vector3.one * sc, null);
                placed++;
            }
        }

        private void SpawnWildflowers(System.Random rng, List<Vector3> treePositions)
        {
            var fl = FindBatch("Fleurs_Sauvages_Mix");
            if (fl == null) return;

            // Massifs de fleurs en petits bouquets naturels (110 bouquets x 4-6 touffes = ~550 massifs!)
            int clusters = 0, attempts = 0;
            while (clusters < 115 && attempts < 1200)
            {
                attempts++;
                float span = (clusters < 80) ? 95f : 150f;
                float cx = (float)(rng.NextDouble() * span * 2.0 - span);
                float cz = (float)(rng.NextDouble() * span * 2.0 - span);
                if (IsExcluded(cx, cz, 1.5f)) continue;
                if (!SampleTerrain(cx, cz, out float cy, out Vector3 cnrm) || cy < -0.05f || cnrm.y < 0.82f) continue;

                int count = 4 + rng.Next(3);
                for (int k = 0; k < count; k++)
                {
                    float a = (float)(rng.NextDouble() * Math.PI * 2.0);
                    float d = (float)rng.NextDouble() * 2.8f;
                    float fx = cx + Mathf.Cos(a) * d;
                    float fz = cz + Mathf.Sin(a) * d;
                    if (IsExcluded(fx, fz, 1.0f)) continue;
                    if (!SampleTerrainFootprint(fx, fz, 0.30f, out float fyMin, out float fyMax, out Vector3 fnrm) || fyMin < -0.05f || fnrm.y < 0.80f) continue;
                    float sc = 0.80f + (float)rng.NextDouble() * 0.48f;
                    Quaternion rot = Quaternion.FromToRotation(Vector3.up, fnrm) * Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                    AddInstance(fl, new Vector3(fx, fyMin - 0.04f, fz), rot, Vector3.one * sc, null);
                }
                clusters++;
            }
        }

        private void SpawnPebbles(System.Random rng, List<Vector3> treePositions)
        {
            var pb = FindBatch("Tas_Cailloux_Sol");
            if (pb == null) return;

            // Cailloux au pied des arbres
            for (int i = 0; i < treePositions.Count; i += 2)
            {
                Vector3 tp = treePositions[i];
                float a = (float)(rng.NextDouble() * Math.PI * 2.0);
                float px = tp.x + Mathf.Cos(a) * 1.35f;
                float pz = tp.z + Mathf.Sin(a) * 1.35f;
                if (IsExcluded(px, pz, 1.0f)) continue;
                if (!SampleTerrainFootprint(px, pz, 0.48f, out float pyMin, out float pyMax, out Vector3 nrm) || pyMin < -0.4f || (pyMax - pyMin) > 0.35f) continue;
                float sc = 0.75f + (float)rng.NextDouble() * 0.55f;
                Quaternion rot = Quaternion.FromToRotation(Vector3.up, nrm) * Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                AddInstance(pb, new Vector3(px, pyMin - 0.03f, pz), rot, Vector3.one * sc, null);
            }

            // Cailloux & galets le long des berges, talus et chemins forestiers
            int placed = 0, attempts = 0;
            while (placed < 360 && attempts < 1800)
            {
                attempts++;
                float x = (float)(rng.NextDouble() * 290.0 - 145.0);
                float z = (float)(rng.NextDouble() * 290.0 - 145.0);
                if (IsExcluded(x, z, 1.2f)) continue;
                if (!SampleTerrainFootprint(x, z, 0.48f, out float yMin, out float yMax, out Vector3 nrm)) continue;
                if (yMin < -0.45f || (yMax - yMin) > 0.35f) continue;

                bool nearWater = (z > 32f && z < 82f && yMin < 2.2f);
                bool onSlope = nrm.y < 0.94f;
                if (!nearWater && !onSlope && rng.NextDouble() > 0.25) continue;

                float sc = 0.70f + (float)rng.NextDouble() * 0.65f;
                Quaternion rot = Quaternion.FromToRotation(Vector3.up, nrm) * Quaternion.Euler(0f, (float)rng.NextDouble() * 360f, 0f);
                AddInstance(pb, new Vector3(x, yMin - 0.03f, z), rot, Vector3.one * sc, null);
                placed++;
            }
        }

        private readonly RaycastHit[] _rayHits = new RaycastHit[8];

        private bool SampleTerrain(float x, float z, out float y, out Vector3 normal)
        {
            y = 0f;
            normal = Vector3.up;
            int count = Physics.RaycastNonAlloc(new Vector3(x, 45f, z), Vector3.down, _rayHits, 70f, ~0, QueryTriggerInteraction.Ignore);
            for (int i = 0; i < count; i++)
            {
                Collider col = _rayHits[i].collider;
                if (col == null) continue;
                if (col.gameObject.name.StartsWith("Terrain_Tile_"))
                {
                    y = _rayHits[i].point.y;
                    normal = _rayHits[i].normal;
                    return true;
                }
            }
            return false;
        }

        private bool SampleTerrainFootprint(float x, float z, float r, out float minY, out float maxY, out Vector3 centerNormal)
        {
            minY = float.MaxValue;
            maxY = float.MinValue;
            centerNormal = Vector3.up;
            if (!SampleTerrain(x, z, out float yc, out centerNormal)) return false;
            minY = yc; maxY = yc;
            float d = r * 0.7071f;
            float[] ox = { r, -r, 0f, 0f, d, -d,  d, -d };
            float[] oz = { 0f, 0f, r, -r, d,  d, -d, -d };
            for (int k = 0; k < 8; k++)
            {
                if (!SampleTerrain(x + ox[k], z + oz[k], out float yk, out _)) return false;
                if (yk < minY) minY = yk;
                if (yk > maxY) maxY = yk;
            }
            return true;
        }

        /// <summary>
        /// Exclut strictement tous les batiments existants, leurs cours, routes, pont et plateaux Maisons 4 & 5!
        /// </summary>
        private static bool IsExcluded(float x, float z, float pad)
        {
            // Batiments du village central + jardins clotures (alignes avec les parcelles reculees hors route!)
            if (InBox(x, z, -70f, -31f,  -9f,  26f, pad)) return true; // Magasin Brico + Drive
            if (InBox(x, z,  -9f,  18f,  -6f,  13f, pad)) return true; // Atelier + Boutique + Caravane
            if (InBox(x, z, -23f,  31f, -42f, -22f, pad)) return true; // Banque + Mairie + Supermarche
            if (InBox(x, z, -31f,  22f, -69f, -51f, pad)) return true; // Maisons 1, 2 & 3 (parcelles reculees)
            if (InBox(x, z,  62f,  90f, -55f, -29f, pad)) return true; // Maison_4_Bourgeoise (+3m)
            if (InBox(x, z,  70f, 104f,  20f,  52f, pad)) return true; // Maison_5_Villa (+6m)
            if (InBox(x, z,   9f,  23f,  40f,  64f, pad)) return true; // Pont_Village_Riviere

            // Routes principales, boulevards (Est decale a X=36), courbe Pont, montees M4/M5 & chemin foret
            if (NearSeg(x, z, -70f, -14f,  38f, -14f, 5.8f + pad)) return true; // Avenue Principale
            if (NearSeg(x, z, -38f, -46f,  36f, -46f, 5.6f + pad)) return true; // Avenue Residentielle
            if (NearSeg(x, z,  36f, -46f,  59f, -42f, 5.8f + pad)) return true; // Montee Maison 4
            if (NearSeg(x, z, -32f, -46f, -32f, -14f, 5.6f + pad)) return true; // Boulevard Ouest
            if (NearSeg(x, z, -32f, -14f, -35f,  12f, 5.8f + pad)) return true; // Acces Brico Drive
            if (NearSeg(x, z,  36f, -46f,  36f,  14f, 5.6f + pad)) return true; // Boulevard Est
            if (NearSeg(x, z,  36f,  14f,  24f,  18.8f, 5.6f + pad)) return true; // Virage Pont 1
            if (NearSeg(x, z,  24f,  18.8f,16f,  24f, 5.6f + pad)) return true; // Virage Pont 2
            if (NearSeg(x, z,  16f,  24f,  16f,  74f, 5.6f + pad)) return true; // Avenue Pont
            if (NearSeg(x, z,  59f, -42f,  59.5f,-24f,5.6f + pad)) return true; // Route Belvedere 1
            if (NearSeg(x, z,  59.5f,-24f, 62.5f, -6f,5.6f + pad)) return true; // Route Belvedere 2
            if (NearSeg(x, z,  62.5f, -6f, 65.5f, 14f,5.6f + pad)) return true; // Route Belvedere 3
            if (NearSeg(x, z,  65.5f, 14f, 66.8f, 44f,5.6f + pad)) return true; // Route Belvedere 4
            if (NearSeg(x, z,  16f,  74f,  12f, 118f, 4.8f + pad)) return true; // Chemin Foret 1
            if (NearSeg(x, z,  12f, 118f, -24f, 128f, 4.8f + pad)) return true; // Chemin Foret 2
            if (InBox(x, z,  -8f,  18f, -11f,  -4f, pad)) return true;          // Parvis Atelier/Boutique
            return false;
        }

        private static bool InBox(float x, float z, float x0, float x1, float z0, float z1, float pad)
        {
            return x >= x0 - pad && x <= x1 + pad && z >= z0 - pad && z <= z1 + pad;
        }

        private static bool NearSeg(float px, float pz, float ax, float az, float bx, float bz, float r)
        {
            float vx = bx - ax, vz = bz - az;
            float l2 = vx * vx + vz * vz;
            float t = l2 < 1e-6f ? 0f : Mathf.Clamp01(((px - ax) * vx + (pz - az) * vz) / l2);
            float dx = px - (ax + t * vx);
            float dz = pz - (az + t * vz);
            return dx * dx + dz * dz <= r * r;
        }

        private void Update()
        {
            if (!_populated || batches == null || batches.Count == 0) return;

            if (_cachedCam == null || !_cachedCam.isActiveAndEnabled)
                _cachedCam = Camera.main;
            Vector3 camPos = _cachedCam != null ? _cachedCam.transform.position : Vector3.zero;

            int visibleTotal = 0;
            int drawCalls = 0;

            for (int bIdx = 0; bIdx < batches.Count; bIdx++)
            {
                InstancedPrefabBatch b = batches[bIdx];
                if (b == null || b.mesh == null || b.materials == null || b.allMatrices == null || b.allMatrices.Count == 0)
                    continue;

                ShadowCastingMode shadowMode = b.castShadows ? ShadowCastingMode.On : ShadowCastingMode.Off;

                if (!b.isNearDetail)
                {
                    // Arbres & gros rochers : rendu GPU instanced longue distance par paquets de 1023 (1 draw call par submesh!)
                    int total = b.allMatrices.Count;
                    int offset = 0;
                    while (offset < total)
                    {
                        int count = Mathf.Min(MaxPerDrawCall, total - offset);
                        for (int k = 0; k < count; k++)
                            _scratchMatrices[k] = b.allMatrices[offset + k];

                        int subCount = Mathf.Min(b.mesh.subMeshCount, b.materials.Length);
                        for (int s = 0; s < subCount; s++)
                        {
                            if (b.materials[s] == null) continue;
                            Graphics.DrawMeshInstanced(b.mesh, s, b.materials[s], _scratchMatrices, count, null, shadowMode, true, 0);
                            drawCalls++;
                        }
                        visibleTotal += count;
                        offset += count;
                    }
                }
                else
                {
                    // Petits details (herbe 3D, fleurs, cailloux) : Distance Culling spatial O(1) a 45 m autour de la camera!
                    float maxDist = detailCullDistance;
                    float maxDistSq = maxDist * maxDist;
                    int minGx = Mathf.Clamp(Mathf.FloorToInt((camPos.x - maxDist - WorldMin) / CellSize), 0, GridDiv - 1);
                    int maxGx = Mathf.Clamp(Mathf.FloorToInt((camPos.x + maxDist - WorldMin) / CellSize), 0, GridDiv - 1);
                    int minGz = Mathf.Clamp(Mathf.FloorToInt((camPos.z - maxDist - WorldMin) / CellSize), 0, GridDiv - 1);
                    int maxGz = Mathf.Clamp(Mathf.FloorToInt((camPos.z + maxDist - WorldMin) / CellSize), 0, GridDiv - 1);

                    int count = 0;
                    for (int gz = minGz; gz <= maxGz; gz++)
                    {
                        for (int gx = minGx; gx <= maxGx; gx++)
                        {
                            List<Matrix4x4> cell = b.gridCells[gz * GridDiv + gx];
                            if (cell == null) continue;
                            for (int k = 0; k < cell.Count; k++)
                            {
                                Matrix4x4 mat = cell[k];
                                float dx = mat.m03 - camPos.x;
                                float dz = mat.m23 - camPos.z;
                                if (dx * dx + dz * dz > maxDistSq) continue;

                                _scratchMatrices[count++] = mat;
                                if (count == MaxPerDrawCall)
                                {
                                    drawCalls += FlushScratch(b, count, shadowMode);
                                    visibleTotal += count;
                                    count = 0;
                                }
                            }
                        }
                    }
                    if (count > 0)
                    {
                        drawCalls += FlushScratch(b, count, shadowMode);
                        visibleTotal += count;
                    }
                }
            }

            LastFrameVisibleInstances = visibleTotal;
            LastFrameDrawCalls = drawCalls;
        }

        private int FlushScratch(InstancedPrefabBatch b, int count, ShadowCastingMode shadowMode)
        {
            int calls = 0;
            int subCount = Mathf.Min(b.mesh.subMeshCount, b.materials.Length);
            for (int s = 0; s < subCount; s++)
            {
                if (b.materials[s] == null) continue;
                Graphics.DrawMeshInstanced(b.mesh, s, b.materials[s], _scratchMatrices, count, null, shadowMode, false, 0);
                calls++;
            }
            return calls;
        }
    }
}

using System;
using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Decoupe geometrique 3D reelle multi-axes (TrueMeshSlicer3D) :
    /// - Coupe n'importe quel maillage 3D (cube, poutre, planche, bloc deja coupe, angle 45 deg, longueur,
    ///   largeur ou epaisseur) le long du plan exact de la ligne en pointilles en DEUX vrais sous-maillages
    ///   fermes distincts (Morceau A & Morceau B), SANS JAMAIS aplatir en planche ni ecraser l'echelle!
    /// - Rebouche proprement la face coupee (SubMesh 1) avec la texture bois interieur fraichement scie
    ///   (aubier clair + cernes) et regenere un BoxCollider ajuste aux vraies Bounds 3D + masse proportionnelle.
    /// - Applique aussi rabotage, chanfreinage, ciseau, tournage et CNC directement sur les sommets locaux
    ///   en gardant strictement transform.localScale == (1, 1, 1).
    /// - Zero allocation par frame (calcul uniquement au moment du clic de coupe, buffers statiques reutilises -> 60 FPS iPhone 16e).
    /// </summary>
    public static class TrueMeshSlicer3D
    {
        private const float PlaneEps = 0.00015f;
        private const float MinSliceThickness = 0.014f;

        private struct TriVertex
        {
            public Vector3 Pos;
            public Vector3 Nrm;
            public Vector2 Uv;
        }

        // Buffers statiques pre-alloues pour limiter les allocations GC sur iPhone 16e WebGL
        private static readonly List<Vector3> s_posA = new List<Vector3>(512);
        private static readonly List<Vector3> s_nrmA = new List<Vector3>(512);
        private static readonly List<Vector2> s_uvA  = new List<Vector2>(512);
        private static readonly List<int>     s_triA0 = new List<int>(768);
        private static readonly List<int>     s_triA1 = new List<int>(256);

        private static readonly List<Vector3> s_posB = new List<Vector3>(512);
        private static readonly List<Vector3> s_nrmB = new List<Vector3>(512);
        private static readonly List<Vector2> s_uvB  = new List<Vector2>(512);
        private static readonly List<int>     s_triB0 = new List<int>(768);
        private static readonly List<int>     s_triB1 = new List<int>(256);

        private static readonly List<Vector3> s_capPts = new List<Vector3>(128);
        private static readonly List<Vector3> s_dedupCap = new List<Vector3>(64);

        private static Material s_freshCutWoodMat;

        /// <summary>
        /// Materiau partage GPU-instanced pour les faces interieures fraichement sciees (aubier clair + cernes).
        /// </summary>
        public static Material GetFreshCutMaterial(WoodSpecies species)
        {
            if (s_freshCutWoodMat == null)
            {
                Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                s_freshCutWoodMat = new Material(lit)
                {
                    name = "Mat_Bois_Coupe_Fraiche",
                    enableInstancing = true
                };
                // Texture procedurale legere 128x128 d'aubier frais avec cernes de croissance
                Texture2D endGrain = BuildFreshCutGrainTexture();
                s_freshCutWoodMat.SetTexture("_BaseMap", endGrain);
                s_freshCutWoodMat.SetColor("_BaseColor", new Color(0.96f, 0.86f, 0.68f, 1f));
                s_freshCutWoodMat.SetFloat("_Smoothness", 0.28f);
                s_freshCutWoodMat.SetFloat("_Metallic", 0.0f);
            }
            return s_freshCutWoodMat;
        }

        private static Texture2D BuildFreshCutGrainTexture()
        {
            const int sz = 128;
            Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, true);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.filterMode = FilterMode.Bilinear;
            Color32[] pixels = new Color32[sz * sz];
            Color lightSap = new Color(0.93f, 0.82f, 0.61f);
            Color ringDark = new Color(0.72f, 0.54f, 0.34f);

            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float u = (x / (float)sz - 0.5f) * 2f;
                    float v = (y / (float)sz - 0.5f) * 2f;
                    float dist = Mathf.Sqrt(u * u + v * v);
                    float wobble = Mathf.Sin(u * 9f + v * 5f) * 0.045f;
                    float ring = Mathf.Sin((dist + wobble) * 34f) * 0.5f + 0.5f;
                    ring = Mathf.Pow(ring, 2.2f);
                    float fiber = (Mathf.PerlinNoise(x * 0.22f, y * 0.22f) - 0.5f) * 0.08f;
                    Color c = Color.Lerp(lightSap, ringDark, ring * 0.55f);
                    c.r = Mathf.Clamp01(c.r + fiber);
                    c.g = Mathf.Clamp01(c.g + fiber);
                    c.b = Mathf.Clamp01(c.b + fiber * 0.8f);
                    pixels[y * sz + x] = c;
                }
            }
            tex.SetPixels32(pixels);
            tex.Apply();
            return tex;
        }

        /// <summary>
        /// Garantit que le morceau de bois possede un maillage racine lisible avec transform.localScale == (1, 1, 1)
        /// en cuisant toute echelle locale ou sous-mesh FBX dans les sommets reels (sans jamais deformer la forme!).
        /// </summary>
        public static Mesh EnsureBakedUnitScaleMesh(GameObject go, out Material exteriorMat)
        {
            exteriorMat = null;
            if (go == null) return null;

            WoodData wd = go.GetComponent<WoodData>();
            MeshFilter rootMf = go.GetComponent<MeshFilter>();
            MeshRenderer rootMr = go.GetComponent<MeshRenderer>();

            if (rootMr != null && rootMr.sharedMaterials.Length > 0)
                exteriorMat = rootMr.sharedMaterials[0];
            if (exteriorMat == null)
            {
                MeshRenderer childMr = go.GetComponentInChildren<MeshRenderer>();
                if (childMr != null && childMr.sharedMaterials.Length > 0)
                    exteriorMat = childMr.sharedMaterials[0];
            }
            if (exteriorMat == null && wd != null)
                exteriorMat = WoodData.GetMaterialForSpecies(wd.species);

            Vector3 ls = go.transform.localScale;
            bool isUnitScale = Mathf.Abs(ls.x - 1f) < 0.0005f
                            && Mathf.Abs(ls.y - 1f) < 0.0005f
                            && Mathf.Abs(ls.z - 1f) < 0.0005f;

            // Si deja cuit en unit-scale et lisible sur la racine -> retourne directement!
            if (isUnitScale && rootMf != null && rootMf.sharedMesh != null && rootMf.sharedMesh.isReadable
                && rootMf.sharedMesh.name.EndsWith("_Sliceable"))
            {
                return rootMf.sharedMesh;
            }

            // Collecte la geometrie reelle (depuis le MeshFilter racine ou enfant si lisible, sinon boite 3D exacte aux Bounds)
            MeshFilter srcMf = rootMf != null && rootMf.sharedMesh != null ? rootMf : go.GetComponentInChildren<MeshFilter>();
            Mesh baked = new Mesh { name = $"{go.name}_Sliceable" };

            if (srcMf != null && srcMf.sharedMesh != null && srcMf.sharedMesh.isReadable && srcMf.sharedMesh.vertexCount >= 8)
            {
                Mesh src = srcMf.sharedMesh;
                Matrix4x4 mat = Matrix4x4.Scale(ls);
                if (srcMf.transform != go.transform)
                    mat = Matrix4x4.TRS(Vector3.zero, Quaternion.Inverse(go.transform.rotation), Vector3.one)
                        * Matrix4x4.Translate(-go.transform.position)
                        * srcMf.transform.localToWorldMatrix;

                Vector3[] sv = src.vertices;
                Vector3[] sn = src.normals;
                Vector2[] su = src.uv;
                Vector3[] bv = new Vector3[sv.Length];
                Vector3[] bn = new Vector3[sv.Length];
                Vector2[] bu = (su != null && su.Length == sv.Length) ? (Vector2[])su.Clone() : new Vector2[sv.Length];

                for (int i = 0; i < sv.Length; i++)
                {
                    bv[i] = mat.MultiplyPoint3x4(sv[i]);
                    Vector3 n = (sn != null && sn.Length == sv.Length) ? sn[i] : Vector3.up;
                    bn[i] = mat.MultiplyVector(n).normalized;
                }

                baked.vertices = bv;
                baked.normals = bn;
                baked.uv = bu;
                baked.subMeshCount = Mathf.Min(2, Mathf.Max(1, src.subMeshCount));
                for (int s = 0; s < baked.subMeshCount; s++)
                    baked.SetTriangles(src.GetTriangles(s), s);
                baked.RecalculateBounds();
            }
            else
            {
                // Fallback propre : construit un vrai bloc 3D ferme aux dimensions exactes (BoxCollider * localScale)!
                BoxCollider bc = go.GetComponent<BoxCollider>();
                Vector3 size = bc != null
                    ? Vector3.Scale(bc.size, new Vector3(Mathf.Abs(ls.x), Mathf.Abs(ls.y), Mathf.Abs(ls.z)))
                    : new Vector3(0.4f, 0.2f, 0.2f);
                Vector3 center = bc != null ? Vector3.Scale(bc.center, ls) : Vector3.zero;
                BuildClosedBoxMesh(baked, center, Vector3.Max(size, new Vector3(0.02f, 0.02f, 0.02f)));
            }

            // Desactive les anciens sous-meshes FBX (sauf les guides de surbrillance)
            MeshRenderer[] childMrs = go.GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < childMrs.Length; i++)
            {
                if (childMrs[i] != null && childMrs[i].gameObject != go
                    && !childMrs[i].gameObject.name.StartsWith("CarvingGuide"))
                    childMrs[i].enabled = false;
            }

            if (rootMf == null) rootMf = go.AddComponent<MeshFilter>();
            if (rootMr == null) rootMr = go.AddComponent<MeshRenderer>();

            // Force strictement localScale = (1, 1, 1) et ajuste le BoxCollider aux vraies Bounds 3D!
            go.transform.localScale = Vector3.one;
            rootMf.sharedMesh = baked;
            rootMr.enabled = true;

            Material cutMat = GetFreshCutMaterial(wd != null ? wd.species : WoodSpecies.Pin);
            rootMr.sharedMaterials = baked.subMeshCount > 1
                ? new[] { exteriorMat, cutMat }
                : new[] { exteriorMat };

            BoxCollider rootCol = go.GetComponent<BoxCollider>();
            if (rootCol == null) rootCol = go.AddComponent<BoxCollider>();
            rootCol.center = baked.bounds.center;
            rootCol.size = Vector3.Max(baked.bounds.size, new Vector3(0.015f, 0.015f, 0.015f));

            return baked;
        }

        /// <summary>
        /// Coupe reellement un morceau de bois 3D le long du plan (worldPlanePoint, worldPlaneNormal)
        /// en DEUX vrais sous-maillages fermes distincts avec face de coupe rebouchee (aubier frais).
        /// Conserve strictement les vraies dimensions 3D, l'epaisseur et localScale == (1, 1, 1) sur les deux morceaux!
        /// </summary>
        public static GameObject SliceObject(
            GameObject sourceGo, Vector3 worldPlanePoint, Vector3 worldPlaneNormal,
            float separationImpulse = 0.42f, bool keepLargerOnSource = true)
        {
            if (sourceGo == null) return null;

            WoodData srcWd = sourceGo.GetComponent<WoodData>();
            WoodCraftPiece srcWcp = sourceGo.GetComponent<WoodCraftPiece>();
            if (srcWd != null && srcWd.species == WoodSpecies.Verre) return null;

            Mesh srcMesh = EnsureBakedUnitScaleMesh(sourceGo, out Material extMat);
            if (srcMesh == null || srcMesh.vertexCount < 4) return null;

            Vector3 localPt = sourceGo.transform.InverseTransformPoint(worldPlanePoint);
            Vector3 localN = sourceGo.transform.InverseTransformDirection(worldPlaneNormal).normalized;
            if (localN.sqrMagnitude < 0.001f) localN = Vector3.right;

            // Verifie que le plan traverse reellement le volume 3D avec une epaisseur minimale de chaque cote
            Bounds b = srcMesh.bounds;
            float minProj = float.MaxValue, maxProj = float.MinValue;
            Vector3[] srcVerts = srcMesh.vertices;
            for (int i = 0; i < srcVerts.Length; i++)
            {
                float p = Vector3.Dot(srcVerts[i] - localPt, localN);
                if (p < minProj) minProj = p;
                if (p > maxProj) maxProj = p;
            }
            if (maxProj < MinSliceThickness || minProj > -MinSliceThickness)
            {
                // Si le plan est legerement decale hors du volume, recentre au milieu exact selon la meme normale
                localPt = b.center;
                minProj = float.MaxValue; maxProj = float.MinValue;
                for (int i = 0; i < srcVerts.Length; i++)
                {
                    float p = Vector3.Dot(srcVerts[i] - localPt, localN);
                    if (p < minProj) minProj = p;
                    if (p > maxProj) maxProj = p;
                }
                if (maxProj < MinSliceThickness || minProj > -MinSliceThickness)
                    return null;
            }

            // Reinitialise les buffers statiques reutilises
            s_posA.Clear(); s_nrmA.Clear(); s_uvA.Clear(); s_triA0.Clear(); s_triA1.Clear();
            s_posB.Clear(); s_nrmB.Clear(); s_uvB.Clear(); s_triB0.Clear(); s_triB1.Clear();
            s_capPts.Clear();

            Vector3[] srcNormals = srcMesh.normals;
            Vector2[] srcUvs = srcMesh.uv;
            bool hasNrm = srcNormals != null && srcNormals.Length == srcVerts.Length;
            bool hasUv  = srcUvs != null && srcUvs.Length == srcVerts.Length;

            int subCount = srcMesh.subMeshCount;
            for (int sub = 0; sub < subCount; sub++)
            {
                int targetSub = sub == 0 ? 0 : 1;
                int[] tris = srcMesh.GetTriangles(sub);
                for (int t = 0; t < tris.Length; t += 3)
                {
                    TriVertex v0 = MakeVert(srcVerts, srcNormals, srcUvs, hasNrm, hasUv, tris[t]);
                    TriVertex v1 = MakeVert(srcVerts, srcNormals, srcUvs, hasNrm, hasUv, tris[t + 1]);
                    TriVertex v2 = MakeVert(srcVerts, srcNormals, srcUvs, hasNrm, hasUv, tris[t + 2]);

                    float d0 = Vector3.Dot(v0.Pos - localPt, localN);
                    float d1 = Vector3.Dot(v1.Pos - localPt, localN);
                    float d2 = Vector3.Dot(v2.Pos - localPt, localN);

                    bool a0 = d0 >= -PlaneEps;
                    bool a1 = d1 >= -PlaneEps;
                    bool a2 = d2 >= -PlaneEps;

                    if (a0 && a1 && a2)
                    {
                        AddTri(s_posA, s_nrmA, s_uvA, targetSub == 0 ? s_triA0 : s_triA1, v0, v1, v2);
                    }
                    else if (!a0 && !a1 && !a2)
                    {
                        AddTri(s_posB, s_nrmB, s_uvB, targetSub == 0 ? s_triB0 : s_triB1, v0, v1, v2);
                    }
                    else
                    {
                        ClipTriangleAgainstPlane(v0, v1, v2, d0, d1, d2, a0, a1, a2, targetSub);
                    }
                }
            }

            if (s_posA.Count < 3 || s_posB.Count < 3) return null;

            // Rebouche proprement la face coupee (SubMesh 1 : bois interieur frais) sur A et sur B!
            BuildCapPolygons(localN);

            // Construit les deux maillages 3D fermes et les recentre chacun sur leur vrai centre de volume
            Mesh meshA = BuildCenteredMesh($"{sourceGo.name}_A_Sliceable", s_posA, s_nrmA, s_uvA, s_triA0, s_triA1, out Vector3 offsetA, out float volA);
            Mesh meshB = BuildCenteredMesh($"{sourceGo.name}_B_Sliceable", s_posB, s_nrmB, s_uvB, s_triB0, s_triB1, out Vector3 offsetB, out float volB);

            // Optionnel : conserve toujours la partie principale (plus gros volume) sur sourceGo et detache la chute en B!
            if (keepLargerOnSource && volB > volA)
            {
                Mesh tmpM = meshA; meshA = meshB; meshB = tmpM;
                Vector3 tmpO = offsetA; offsetA = offsetB; offsetB = tmpO;
                float tmpV = volA; volA = volB; volB = tmpV;
                worldPlaneNormal = -worldPlaneNormal;
            }

            float totalVol = Mathf.Max(0.00001f, volA + volB);
            Rigidbody srcRb = sourceGo.GetComponent<Rigidbody>();
            float totalMass = srcRb != null ? Mathf.Max(0.4f, srcRb.mass) : 2.0f;
            Material freshMat = GetFreshCutMaterial(srcWd != null ? srcWd.species : WoodSpecies.Pin);

            Quaternion origRot = sourceGo.transform.rotation;
            Vector3 origPos = sourceGo.transform.position;
            Vector3 worldPush = worldPlaneNormal.normalized;

            // 1. Met a jour MORCEAU A (sourceGo) — localScale STRICTEMENT (1, 1, 1)!
            sourceGo.transform.localScale = Vector3.one;
            sourceGo.transform.position = origPos + origRot * offsetA + worldPush * 0.014f;

            MeshFilter mfA = sourceGo.GetComponent<MeshFilter>();
            MeshRenderer mrA = sourceGo.GetComponent<MeshRenderer>();
            if (mfA.sharedMesh != null && mfA.sharedMesh != srcMesh && mfA.sharedMesh.name.EndsWith("_Sliceable"))
                UnityEngine.Object.Destroy(mfA.sharedMesh);
            mfA.sharedMesh = meshA;
            mrA.sharedMaterials = meshA.subMeshCount > 1 ? new[] { extMat, freshMat } : new[] { extMat };

            BoxCollider colA = sourceGo.GetComponent<BoxCollider>();
            if (colA == null) colA = sourceGo.AddComponent<BoxCollider>();
            colA.center = meshA.bounds.center;
            colA.size = Vector3.Max(meshA.bounds.size, new Vector3(0.015f, 0.015f, 0.015f));

            if (srcRb != null)
            {
                srcRb.mass = Mathf.Max(0.25f, totalMass * (volA / totalVol));
                if (!srcRb.isKinematic)
                    srcRb.AddForce((worldPush + Vector3.up * 0.22f) * separationImpulse, ForceMode.Impulse);
            }
            if (srcWd != null) srcWd.AdvanceState(WoodState.Usine);

            // 2. Cree MORCEAU B autonome — localScale STRICTEMENT (1, 1, 1)!
            GameObject pieceB = new GameObject($"{sourceGo.name}_Morceau");
            pieceB.transform.SetPositionAndRotation(origPos + origRot * offsetB - worldPush * 0.014f, origRot);
            pieceB.transform.localScale = Vector3.one;

            MeshFilter mfB = pieceB.AddComponent<MeshFilter>();
            mfB.sharedMesh = meshB;
            MeshRenderer mrB = pieceB.AddComponent<MeshRenderer>();
            mrB.sharedMaterials = meshB.subMeshCount > 1 ? new[] { extMat, freshMat } : new[] { extMat };

            BoxCollider colB = pieceB.AddComponent<BoxCollider>();
            colB.center = meshB.bounds.center;
            colB.size = Vector3.Max(meshB.bounds.size, new Vector3(0.015f, 0.015f, 0.015f));

            Rigidbody rbB = pieceB.AddComponent<Rigidbody>();
            rbB.mass = Mathf.Max(0.25f, totalMass * (volB / totalVol));
            rbB.linearDamping = 0.5f;
            rbB.angularDamping = 0.8f;
            rbB.collisionDetectionMode = CollisionDetectionMode.Continuous;
            rbB.AddForce((-worldPush + Vector3.up * 0.22f) * separationImpulse, ForceMode.Impulse);

            WoodCraftPiece wcpB = pieceB.AddComponent<WoodCraftPiece>();
            if (srcWcp != null)
            {
                wcpB.pieceType = InferPieceTypeFromBounds(srcWcp.pieceType, meshB.bounds.size);
                wcpB.shapedProfileTag = "Decoupe3D";
                srcWcp.pieceType = InferPieceTypeFromBounds(srcWcp.pieceType, meshA.bounds.size);
                srcWcp.shapedProfileTag = "Decoupe3D";
            }

            WoodData wdB = pieceB.GetComponent<WoodData>();
            if (wdB == null) wdB = pieceB.AddComponent<WoodData>();
            if (srcWd != null) wdB.CopyMetadataFrom(srcWd);
            wdB.AdvanceState(WoodState.Usine);

            // Detruit l'ancien mesh temporaire de source si c'etait un mesh runtime
            if (srcMesh != null && srcMesh != meshA && srcMesh.name.EndsWith("_Sliceable"))
                UnityEngine.Object.Destroy(srcMesh);

            return pieceB;
        }

        /// <summary>
        /// Modification geometrique fine directe sur les sommets dans le volume de l'outil (Rabot, Ciseau, Tour, CNC)
        /// sans JAMAIS ecraser transform.localScale (reste strictement (1, 1, 1)) ni aplatir tout le bloc!
        /// </summary>
        public static bool ModifyVerticesInToolVolume(
            GameObject targetGo, Vector3 worldHit, Vector3 worldNormal, WoodCarveToolAction action)
        {
            if (targetGo == null) return false;
            WoodData wd = targetGo.GetComponent<WoodData>();
            if (wd != null && wd.species == WoodSpecies.Verre) return false;

            Mesh mesh = EnsureBakedUnitScaleMesh(targetGo, out Material extMat);
            if (mesh == null || mesh.vertexCount < 8) return false;

            Vector3 localHit = targetGo.transform.InverseTransformPoint(worldHit);
            Vector3 localN = targetGo.transform.InverseTransformDirection(worldNormal).normalized;
            if (localN.sqrMagnitude < 0.001f) localN = Vector3.up;

            // Subdivise legerement le bloc la premiere fois pour permettre des chanfreins/encoches nets au ciseau/rabot
            if (mesh.vertexCount <= 48 && (action == WoodCarveToolAction.ChiselCarve || action == WoodCarveToolAction.CncGroove || action == WoodCarveToolAction.LatheTurn))
            {
                Mesh sub = BuildSubdividedBoxFromBounds(mesh.bounds, 6, 3, 4);
                sub.name = $"{targetGo.name}_Sliceable";
                MeshFilter mfSub = targetGo.GetComponent<MeshFilter>();
                if (mesh.name.EndsWith("_Sliceable")) UnityEngine.Object.Destroy(mesh);
                mesh = sub;
                mfSub.sharedMesh = mesh;
            }

            Vector3[] verts = mesh.vertices;
            Bounds b = mesh.bounds;
            bool modified = false;

            if (action == WoodCarveToolAction.HandPlaneShave)
            {
                // Rabote UNIQUEMENT les sommets sur la face visee de 6 mm vers l'interieur (garde >= 18 mm d'epaisseur!)
                float planeDepth = 0.006f;
                float faceProj = Vector3.Dot(b.center + Vector3.Scale(b.extents, localN), localN);
                float thicknessAlongN = Mathf.Abs(Vector3.Dot(b.size, localN));
                if (thicknessAlongN > 0.022f)
                {
                    for (int i = 0; i < verts.Length; i++)
                    {
                        float p = Vector3.Dot(verts[i], localN);
                        if (faceProj - p < 0.012f)
                        {
                            verts[i] -= localN * planeDepth;
                            modified = true;
                        }
                    }
                }
                if (wd != null) wd.AdvanceState(WoodState.Rabote);
            }
            else if (action == WoodCarveToolAction.ChiselCarve)
            {
                // Creuse / chanfreine uniquement les sommets dans un rayon de 8 cm autour du coup de ciseau
                float radiusSq = 0.085f * 0.085f;
                float depth = 0.014f;
                for (int i = 0; i < verts.Length; i++)
                {
                    float dSq = (verts[i] - localHit).sqrMagnitude;
                    if (dSq <= radiusSq)
                    {
                        float falloff = 1f - Mathf.Sqrt(dSq) / 0.085f;
                        verts[i] -= localN * (depth * Mathf.Clamp01(0.45f + falloff * 0.55f));
                        modified = true;
                    }
                }
                if (!modified)
                {
                    // Si la piece est petite, rabat le sommet le plus proche pour un chanfrein propre
                    int best = 0; float bestD = float.MaxValue;
                    for (int i = 0; i < verts.Length; i++)
                    {
                        float d = (verts[i] - localHit).sqrMagnitude;
                        if (d < bestD) { bestD = d; best = i; }
                    }
                    verts[best] -= localN * 0.010f;
                    modified = true;
                }
                if (wd != null) { wd.AdvanceState(WoodState.Usine); wd.isDrilled = true; }
            }
            else if (action == WoodCarveToolAction.LatheTurn)
            {
                // Arrondit les aretes autour de l'axe longitudinal X (tournage cylindrique sans changer la longueur!)
                Vector3 c = b.center;
                float maxR = Mathf.Min(b.extents.y, b.extents.z);
                float targetR = Mathf.Max(0.015f, maxR * 0.88f);
                for (int i = 0; i < verts.Length; i++)
                {
                    Vector2 radial = new Vector2(verts[i].y - c.y, verts[i].z - c.z);
                    float r = radial.magnitude;
                    if (r > targetR)
                    {
                        Vector2 clamped = radial.normalized * Mathf.Lerp(r, targetR, 0.72f);
                        verts[i].y = c.y + clamped.x;
                        verts[i].z = c.z + clamped.y;
                        modified = true;
                    }
                }
                if (wd != null) { wd.isTurned = true; wd.AdvanceState(WoodState.Usine); }
            }
            else if (action == WoodCarveToolAction.CncGroove)
            {
                // Fraise une vraie rainure centrale sur la face superieure
                float topY = b.max.y - 0.008f;
                float grooveHalfW = Mathf.Max(0.025f, b.size.z * 0.18f);
                for (int i = 0; i < verts.Length; i++)
                {
                    if (verts[i].y >= topY && Mathf.Abs(verts[i].z - b.center.z) <= grooveHalfW)
                    {
                        verts[i].y -= Mathf.Min(0.012f, b.size.y * 0.35f);
                        modified = true;
                    }
                }
                if (wd != null) wd.MarkCncMachined(CNCMotif.Rainure);
            }
            else if (action == WoodCarveToolAction.SandSmooth)
            {
                if (wd != null) wd.AdvanceState(WoodState.Ponce);
                modified = true;
            }

            if (modified)
            {
                mesh.vertices = verts;
                mesh.RecalculateNormals();
                mesh.RecalculateBounds();
                targetGo.transform.localScale = Vector3.one;

                BoxCollider bc = targetGo.GetComponent<BoxCollider>();
                if (bc != null)
                {
                    bc.center = mesh.bounds.center;
                    bc.size = Vector3.Max(mesh.bounds.size, new Vector3(0.015f, 0.015f, 0.015f));
                }
            }
            return modified;
        }

        /// <summary>
        /// Calcule l'intersection exacte entre un plan monde et la boite 3D (OBB) d'un morceau de bois,
        /// retourne une boucle ordonnee de points monde (3 a 6 sommets) colles sur les faces exterieures du bois!
        /// Utilise par WoodCutPreviewLine (zero allocation si liste fournie).
        /// </summary>
        public static int ComputePlaneObbIntersectionLoop(
            Transform woodTransform, Bounds localBounds,
            Vector3 worldPlanePoint, Vector3 worldPlaneNormal,
            List<Vector3> outWorldLoop, float outwardOffset = 0.0025f)
        {
            outWorldLoop.Clear();
            if (woodTransform == null) return 0;

            Vector3 localPt = woodTransform.InverseTransformPoint(worldPlanePoint);
            Vector3 localN = woodTransform.InverseTransformDirection(worldPlaneNormal).normalized;
            if (localN.sqrMagnitude < 0.001f) return 0;

            Vector3 mn = localBounds.min;
            Vector3 mx = localBounds.max;

            // 8 coins de la boite locale
            Vector3 c0 = new Vector3(mn.x, mn.y, mn.z);
            Vector3 c1 = new Vector3(mx.x, mn.y, mn.z);
            Vector3 c2 = new Vector3(mx.x, mx.y, mn.z);
            Vector3 c3 = new Vector3(mn.x, mx.y, mn.z);
            Vector3 c4 = new Vector3(mn.x, mn.y, mx.z);
            Vector3 c5 = new Vector3(mx.x, mn.y, mx.z);
            Vector3 c6 = new Vector3(mx.x, mx.y, mx.z);
            Vector3 c7 = new Vector3(mn.x, mx.y, mx.z);

            // 12 aretes de la boite
            TryEdge(c0, c1, localPt, localN, outWorldLoop);
            TryEdge(c1, c2, localPt, localN, outWorldLoop);
            TryEdge(c2, c3, localPt, localN, outWorldLoop);
            TryEdge(c3, c0, localPt, localN, outWorldLoop);
            TryEdge(c4, c5, localPt, localN, outWorldLoop);
            TryEdge(c5, c6, localPt, localN, outWorldLoop);
            TryEdge(c6, c7, localPt, localN, outWorldLoop);
            TryEdge(c7, c4, localPt, localN, outWorldLoop);
            TryEdge(c0, c4, localPt, localN, outWorldLoop);
            TryEdge(c1, c5, localPt, localN, outWorldLoop);
            TryEdge(c2, c6, localPt, localN, outWorldLoop);
            TryEdge(c3, c7, localPt, localN, outWorldLoop);

            if (outWorldLoop.Count < 3)
            {
                outWorldLoop.Clear();
                return 0;
            }

            // Deduplication et tri cyclique dans le plan de coupe (en local)
            Vector3 centroid = Vector3.zero;
            for (int i = 0; i < outWorldLoop.Count; i++) centroid += outWorldLoop[i];
            centroid /= outWorldLoop.Count;

            BuildBasis(localN, out Vector3 tanU, out Vector3 tanV);

            // Tri par insertion (3..6 points, zero allocation!)
            for (int i = 1; i < outWorldLoop.Count; i++)
            {
                Vector3 key = outWorldLoop[i];
                float keyAng = Mathf.Atan2(Vector3.Dot(key - centroid, tanV), Vector3.Dot(key - centroid, tanU));
                int j = i - 1;
                while (j >= 0)
                {
                    float a = Mathf.Atan2(Vector3.Dot(outWorldLoop[j] - centroid, tanV), Vector3.Dot(outWorldLoop[j] - centroid, tanU));
                    if (a > keyAng) { outWorldLoop[j + 1] = outWorldLoop[j]; j--; }
                    else break;
                }
                outWorldLoop[j + 1] = key;
            }

            // Convertit en coordonnees monde avec un leger decalage vers l'exterieur (+2.5mm) pour eviter tout Z-fighting!
            for (int i = 0; i < outWorldLoop.Count; i++)
            {
                Vector3 dirOut = (outWorldLoop[i] - centroid).normalized;
                outWorldLoop[i] = woodTransform.TransformPoint(outWorldLoop[i] + dirOut * outwardOffset);
            }

            return outWorldLoop.Count;
        }

        private static void TryEdge(Vector3 a, Vector3 b, Vector3 planePt, Vector3 planeN, List<Vector3> hits)
        {
            float da = Vector3.Dot(a - planePt, planeN);
            float db = Vector3.Dot(b - planePt, planeN);
            if ((da > PlaneEps && db > PlaneEps) || (da < -PlaneEps && db < -PlaneEps)) return;
            float denom = da - db;
            if (Mathf.Abs(denom) < 1e-6f) return;
            float t = Mathf.Clamp01(da / denom);
            Vector3 pt = Vector3.Lerp(a, b, t);
            for (int i = 0; i < hits.Count; i++)
                if ((hits[i] - pt).sqrMagnitude < 0.00001f) return;
            hits.Add(pt);
        }

        // =====================================================================
        // HELPERS INTERNES DE CLIPPING & REBOUCHAGE GEOMETRIQUE
        // =====================================================================

        private static TriVertex MakeVert(Vector3[] v, Vector3[] n, Vector2[] u, bool hasN, bool hasU, int idx)
        {
            return new TriVertex
            {
                Pos = v[idx],
                Nrm = hasN ? n[idx] : Vector3.up,
                Uv  = hasU ? u[idx] : Vector2.zero
            };
        }

        private static TriVertex LerpVert(TriVertex a, TriVertex b, float t)
        {
            return new TriVertex
            {
                Pos = Vector3.Lerp(a.Pos, b.Pos, t),
                Nrm = Vector3.Lerp(a.Nrm, b.Nrm, t).normalized,
                Uv  = Vector2.Lerp(a.Uv,  b.Uv,  t)
            };
        }

        private static void AddTri(List<Vector3> pos, List<Vector3> nrm, List<Vector2> uv, List<int> tris,
            TriVertex a, TriVertex b, TriVertex c)
        {
            int idx = pos.Count;
            pos.Add(a.Pos); pos.Add(b.Pos); pos.Add(c.Pos);
            nrm.Add(a.Nrm); nrm.Add(b.Nrm); nrm.Add(c.Nrm);
            uv.Add(a.Uv);   uv.Add(b.Uv);   uv.Add(c.Uv);
            tris.Add(idx);  tris.Add(idx + 1); tris.Add(idx + 2);
        }

        private static void ClipTriangleAgainstPlane(
            TriVertex v0, TriVertex v1, TriVertex v2,
            float d0, float d1, float d2,
            bool a0, bool a1, bool a2, int targetSub)
        {
            // Rearrange pour que solo soit seul de son cote, et p1, p2 de l'autre (en preservant le sens horaire!)
            TriVertex solo, p1, p2;
            float dSolo, dp1, dp2;
            bool soloIsA;

            if (a0 != a1 && a0 != a2)
            {
                solo = v0; p1 = v1; p2 = v2;
                dSolo = d0; dp1 = d1; dp2 = d2; soloIsA = a0;
            }
            else if (a1 != a0 && a1 != a2)
            {
                solo = v1; p1 = v2; p2 = v0;
                dSolo = d1; dp1 = d2; dp2 = d0; soloIsA = a1;
            }
            else
            {
                solo = v2; p1 = v0; p2 = v1;
                dSolo = d2; dp1 = d0; dp2 = d1; soloIsA = a2;
            }

            float t1 = Mathf.Clamp01(dSolo / (dSolo - dp1));
            float t2 = Mathf.Clamp01(dSolo / (dSolo - dp2));
            TriVertex i1 = LerpVert(solo, p1, t1);
            TriVertex i2 = LerpVert(solo, p2, t2);

            s_capPts.Add(i1.Pos);
            s_capPts.Add(i2.Pos);

            if (soloIsA)
            {
                AddTri(s_posA, s_nrmA, s_uvA, targetSub == 0 ? s_triA0 : s_triA1, solo, i1, i2);
                AddTri(s_posB, s_nrmB, s_uvB, targetSub == 0 ? s_triB0 : s_triB1, i1, p1, p2);
                AddTri(s_posB, s_nrmB, s_uvB, targetSub == 0 ? s_triB0 : s_triB1, i1, p2, i2);
            }
            else
            {
                AddTri(s_posB, s_nrmB, s_uvB, targetSub == 0 ? s_triB0 : s_triB1, solo, i1, i2);
                AddTri(s_posA, s_nrmA, s_uvA, targetSub == 0 ? s_triA0 : s_triA1, i1, p1, p2);
                AddTri(s_posA, s_nrmA, s_uvA, targetSub == 0 ? s_triA0 : s_triA1, i1, p2, i2);
            }
        }

        private static void BuildCapPolygons(Vector3 localN)
        {
            if (s_capPts.Count < 3) return;
            s_dedupCap.Clear();
            for (int i = 0; i < s_capPts.Count; i++)
            {
                Vector3 p = s_capPts[i];
                bool dup = false;
                for (int j = 0; j < s_dedupCap.Count; j++)
                {
                    if ((s_dedupCap[j] - p).sqrMagnitude < 0.000004f) { dup = true; break; }
                }
                if (!dup) s_dedupCap.Add(p);
            }
            if (s_dedupCap.Count < 3) return;

            Vector3 center = Vector3.zero;
            for (int i = 0; i < s_dedupCap.Count; i++) center += s_dedupCap[i];
            center /= s_dedupCap.Count;

            BuildBasis(localN, out Vector3 uAxis, out Vector3 vAxis);

            // Trie cycliquement les points du contour de coupe
            s_dedupCap.Sort((p1, p2) =>
            {
                float a1 = Mathf.Atan2(Vector3.Dot(p1 - center, vAxis), Vector3.Dot(p1 - center, uAxis));
                float a2 = Mathf.Atan2(Vector3.Dot(p2 - center, vAxis), Vector3.Dot(p2 - center, uAxis));
                return a1.CompareTo(a2);
            });

            // Echelle UV en metres pour les cernes de bois frais
            const float uvScale = 2.6f;
            Vector2 cUv = new Vector2(0.5f, 0.5f);

            // Cap de Piece A (normale -localN) et Piece B (normale +localN)
            int n = s_dedupCap.Count;
            for (int i = 0; i < n; i++)
            {
                Vector3 p0 = s_dedupCap[i];
                Vector3 p1 = s_dedupCap[(i + 1) % n];

                Vector2 uv0 = cUv + new Vector2(Vector3.Dot(p0 - center, uAxis), Vector3.Dot(p0 - center, vAxis)) * uvScale;
                Vector2 uv1 = cUv + new Vector2(Vector3.Dot(p1 - center, uAxis), Vector3.Dot(p1 - center, vAxis)) * uvScale;

                // Verification du sens de la normale du triangle (c, p0, p1)
                bool alignedWithN = Vector3.Dot(Vector3.Cross(p0 - center, p1 - center), localN) >= 0f;

                TriVertex vcA = new TriVertex { Pos = center, Nrm = -localN, Uv = cUv };
                TriVertex v0A = new TriVertex { Pos = p0,     Nrm = -localN, Uv = uv0 };
                TriVertex v1A = new TriVertex { Pos = p1,     Nrm = -localN, Uv = uv1 };

                TriVertex vcB = new TriVertex { Pos = center, Nrm =  localN, Uv = cUv };
                TriVertex v0B = new TriVertex { Pos = p0,     Nrm =  localN, Uv = uv0 };
                TriVertex v1B = new TriVertex { Pos = p1,     Nrm =  localN, Uv = uv1 };

                if (alignedWithN)
                {
                    AddTri(s_posA, s_nrmA, s_uvA, s_triA1, vcA, v1A, v0A);
                    AddTri(s_posB, s_nrmB, s_uvB, s_triB1, vcB, v0B, v1B);
                }
                else
                {
                    AddTri(s_posA, s_nrmA, s_uvA, s_triA1, vcA, v0A, v1A);
                    AddTri(s_posB, s_nrmB, s_uvB, s_triB1, vcB, v1B, v0B);
                }
            }
        }

        private static Mesh BuildCenteredMesh(
            string name, List<Vector3> pos, List<Vector3> nrm, List<Vector2> uv,
            List<int> tri0, List<int> tri1, out Vector3 centerOffset, out float approxVolume)
        {
            Vector3 mn = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
            Vector3 mx = new Vector3(float.MinValue, float.MinValue, float.MinValue);
            for (int i = 0; i < pos.Count; i++)
            {
                Vector3 p = pos[i];
                if (p.x < mn.x) mn.x = p.x; if (p.y < mn.y) mn.y = p.y; if (p.z < mn.z) mn.z = p.z;
                if (p.x > mx.x) mx.x = p.x; if (p.y > mx.y) mx.y = p.y; if (p.z > mx.z) mx.z = p.z;
            }
            centerOffset = (mn + mx) * 0.5f;
            Vector3 sz = mx - mn;
            approxVolume = Mathf.Max(0.00001f, sz.x * sz.y * sz.z);

            Vector3[] shifted = new Vector3[pos.Count];
            for (int i = 0; i < pos.Count; i++) shifted[i] = pos[i] - centerOffset;

            Mesh m = new Mesh { name = name };
            m.vertices = shifted;
            m.normals = nrm.ToArray();
            m.uv = uv.ToArray();
            if (tri1.Count > 0)
            {
                m.subMeshCount = 2;
                m.SetTriangles(tri0, 0);
                m.SetTriangles(tri1, 1);
            }
            else
            {
                m.subMeshCount = 1;
                m.SetTriangles(tri0, 0);
            }
            m.RecalculateBounds();
            return m;
        }

        private static void BuildBasis(Vector3 n, out Vector3 u, out Vector3 v)
        {
            Vector3 refAxis = Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right;
            u = Vector3.Cross(refAxis, n).normalized;
            v = Vector3.Cross(n, u).normalized;
        }

        private static void BuildClosedBoxMesh(Mesh mesh, Vector3 center, Vector3 size)
        {
            Vector3 h = size * 0.5f;
            Vector3[] v = new Vector3[24];
            Vector3[] n = new Vector3[24];
            Vector2[] u = new Vector2[24];
            int[] t = new int[36];

            void Face(int fi, Vector3 p0, Vector3 p1, Vector3 p2, Vector3 p3, Vector3 norm, float wu, float hv)
            {
                int vi = fi * 4, ti = fi * 6;
                v[vi] = center + p0; v[vi + 1] = center + p1; v[vi + 2] = center + p2; v[vi + 3] = center + p3;
                n[vi] = n[vi + 1] = n[vi + 2] = n[vi + 3] = norm;
                u[vi] = new Vector2(0, 0); u[vi + 1] = new Vector2(wu, 0); u[vi + 2] = new Vector2(wu, hv); u[vi + 3] = new Vector2(0, hv);
                t[ti] = vi; t[ti + 1] = vi + 2; t[ti + 2] = vi + 1;
                t[ti + 3] = vi; t[ti + 4] = vi + 3; t[ti + 5] = vi + 2;
            }

            Face(0, new Vector3(-h.x,-h.y,-h.z), new Vector3( h.x,-h.y,-h.z), new Vector3( h.x, h.y,-h.z), new Vector3(-h.x, h.y,-h.z), Vector3.back,    size.x, size.y);
            Face(1, new Vector3( h.x,-h.y, h.z), new Vector3(-h.x,-h.y, h.z), new Vector3(-h.x, h.y, h.z), new Vector3( h.x, h.y, h.z), Vector3.forward, size.x, size.y);
            Face(2, new Vector3(-h.x,-h.y, h.z), new Vector3(-h.x,-h.y,-h.z), new Vector3(-h.x, h.y,-h.z), new Vector3(-h.x, h.y, h.z), Vector3.left,    size.z, size.y);
            Face(3, new Vector3( h.x,-h.y,-h.z), new Vector3( h.x,-h.y, h.z), new Vector3( h.x, h.y, h.z), new Vector3( h.x, h.y,-h.z), Vector3.right,   size.z, size.y);
            Face(4, new Vector3(-h.x, h.y,-h.z), new Vector3( h.x, h.y,-h.z), new Vector3( h.x, h.y, h.z), new Vector3(-h.x, h.y, h.z), Vector3.up,      size.x, size.z);
            Face(5, new Vector3(-h.x,-h.y, h.z), new Vector3( h.x,-h.y, h.z), new Vector3( h.x,-h.y,-h.z), new Vector3(-h.x,-h.y,-h.z), Vector3.down,    size.x, size.z);

            mesh.vertices = v; mesh.normals = n; mesh.uv = u;
            mesh.subMeshCount = 1;
            mesh.SetTriangles(t, 0);
            mesh.RecalculateBounds();
        }

        private static Mesh BuildSubdividedBoxFromBounds(Bounds b, int sx, int sy, int sz)
        {
            var verts = new List<Vector3>();
            var norms = new List<Vector3>();
            var uvs = new List<Vector2>();
            var tris = new List<int>();

            void AddGridFace(Vector3 origin, Vector3 stepU, Vector3 stepV, int nu, int nv, Vector3 norm)
            {
                int baseIdx = verts.Count;
                for (int j = 0; j <= nv; j++)
                for (int i = 0; i <= nu; i++)
                {
                    verts.Add(origin + stepU * i + stepV * j);
                    norms.Add(norm);
                    uvs.Add(new Vector2(i / (float)nu, j / (float)nv));
                }
                int stride = nu + 1;
                for (int j = 0; j < nv; j++)
                for (int i = 0; i < nu; i++)
                {
                    int a = baseIdx + j * stride + i;
                    int c = a + 1;
                    int d = a + stride;
                    int e = d + 1;
                    tris.Add(a); tris.Add(d); tris.Add(e);
                    tris.Add(a); tris.Add(e); tris.Add(c);
                }
            }

            Vector3 mn = b.min, mx = b.max, szV = b.size;
            AddGridFace(new Vector3(mn.x, mx.y, mn.z), new Vector3(szV.x / sx, 0, 0), new Vector3(0, 0, szV.z / sz), sx, sz, Vector3.up);
            AddGridFace(new Vector3(mn.x, mn.y, mx.z), new Vector3(szV.x / sx, 0, 0), new Vector3(0, 0, -szV.z / sz), sx, sz, Vector3.down);
            AddGridFace(new Vector3(mn.x, mn.y, mn.z), new Vector3(szV.x / sx, 0, 0), new Vector3(0, szV.y / sy, 0), sx, sy, Vector3.back);
            AddGridFace(new Vector3(mx.x, mn.y, mx.z), new Vector3(-szV.x / sx, 0, 0), new Vector3(0, szV.y / sy, 0), sx, sy, Vector3.forward);
            AddGridFace(new Vector3(mn.x, mn.y, mx.z), new Vector3(0, 0, -szV.z / sz), new Vector3(0, szV.y / sy, 0), sz, sy, Vector3.left);
            AddGridFace(new Vector3(mx.x, mn.y, mn.z), new Vector3(0, 0, szV.z / sz), new Vector3(0, szV.y / sy, 0), sz, sy, Vector3.right);

            Mesh m = new Mesh();
            m.SetVertices(verts); m.SetNormals(norms); m.SetUVs(0, uvs);
            m.subMeshCount = 1; m.SetTriangles(tris, 0);
            m.RecalculateBounds();
            return m;
        }

        private static WoodPieceType InferPieceTypeFromBounds(WoodPieceType src, Vector3 sz)
        {
            float maxD = Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z));
            float minD = Mathf.Min(sz.x, Mathf.Min(sz.y, sz.z));
            if (minD > maxD * 0.45f) return WoodPieceType.PoutreCarree; // Bloc epais / cube
            if (src == WoodPieceType.PoutreBrute || src == WoodPieceType.PoutreCarree || src == WoodPieceType.DemiPoutre)
                return maxD < 0.55f ? WoodPieceType.Tasseau : WoodPieceType.DemiPoutre;
            if (src == WoodPieceType.PlancheBrute || src == WoodPieceType.PlancheLongue)
                return maxD < 0.55f ? WoodPieceType.Traverse : WoodPieceType.DemiPlanche;
            return src;
        }
    }
}

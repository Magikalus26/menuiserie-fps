using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Phase sequentielle active du gabarit voxel sur une planche posee sur l'etabli ou une machine.
    /// </summary>
    public enum VoxelGuidePhase
    {
        None = 0,
        PhaseA_CutLength = 1,       // 1. Couper les bouts rouges / traits de separation (axe X)
        PhaseB_RefineWidth = 2,     // 2. Deligner la bande rouge / separation (axe Z)
        PhaseB_RefineThickness = 3, // 3. Affiner le dessus rouge (epaisseur Y)
        PhaseB_TurnCylinder = 4     // 4. Tourner / affiner les aretes
    }

    /// <summary>
    /// Afficheur unifie multi-pieces sans Z-fighting (60 FPS constants sur iPhone 16e Safari iOS WebGL) :
    /// - 1 SEUL GameObject + 1 SEUL Mesh dynamique reutilise + 1 SEUL materiau partage GPU-instanced
    ///   (`Mat_VoxelCutGuide_Unified` avec palette 4x1 RGBA32 Point) -> 1 seul Draw Call & ZERO GC!
    /// - VERT (`RoleProtectedTarget`, contour +0.004 m + leger voile translucide) : affiche TOUTES les
    ///   pieces utiles alignees cote a cote ou bout a bout dans la planche, strictement protegees.
    /// - ROUGE VIF (1 voxel, `RoleKerfSeparator`) : fin trait de scie rouge separant chaque piece verte
    ///   + anneau de coupe actif (0.008 m) indiquant la prochaine coupe a executer.
    /// - ROUGE SEMI-TRANSPARENT (`alpha 0.45`, `RoleRemovableWaste`) : colore UNIQUEMENT les chutes
    ///   inutilisables (bouts et bords a jeter) sans JAMAIS recouvrir ni masquer les pieces vertes!
    /// </summary>
    [DisallowMultipleComponent]
    public class VoxelCutGuideRenderer : MonoBehaviour
    {
        private const float GreenOutPad    = 0.0040f; // +0.004 m autour des pieces vertes -> ZERO Z-fighting!
        private const float GreenTintPad   = 0.0032f; // Leger voile vert translucide sur le dessus des pieces
        private const float GreenEdgeThick = 0.0052f; // Arete nette des contours verts
        private const float WasteFacePad   = 0.0042f; // Decale les faces de chutes rouges hors du bois -> ZERO Z-fighting!
        private const float KerfFacePad    = 0.0052f; // Trait de scie rouge 1 voxel bien detache entre pieces vertes
        private const float RingThick      = 0.0080f; // Anneau/trait de coupe actif 8 mm
        private const float RingOutPad     = 0.0068f;

        // Centres UV sur la palette 4x1 RGBA32 (Point filtering)
        private static readonly Vector2 UvGreenFrame  = new Vector2(0.125f, 0.5f); // Pixel 0 : Vert contour vif
        private static readonly Vector2 UvGreenVolume = new Vector2(0.375f, 0.5f); // Pixel 1 : Vert translucide doux
        private static readonly Vector2 UvRedWaste    = new Vector2(0.625f, 0.5f); // Pixel 2 : Rouge chute alpha 0.45
        private static readonly Vector2 UvRedKerf     = new Vector2(0.875f, 0.5f); // Pixel 3 : Rouge vif trait/anneau

        public VoxelGuidePhase ActivePhase { get; private set; } = VoxelGuidePhase.None;
        public bool IsGuideVisible => _guideGo != null && _guideGo.activeSelf;
        public int RenderedGreenPieceCount { get; private set; }
        public int RenderedRedWasteQuadCount { get; private set; }
        public int RenderedRedKerfQuadCount { get; private set; }

        private GameObject _guideGo;
        private MeshFilter _mf;
        private MeshRenderer _mr;
        private Mesh _guideMesh;

        // 1 SEUL materiau partage GPU-instanced + palette 4x1 (ZERO allocation par piece / par frame!)
        private static Material s_unifiedGuideMat;
        private static Texture2D s_paletteTex;

        // Buffers statiques pre-alloues (reutilises a chaque mise a jour -> ZERO GC!)
        private static readonly List<Vector3> s_verts   = new List<Vector3>(2048);
        private static readonly List<Vector3> s_normals = new List<Vector3>(2048);
        private static readonly List<Vector2> s_uvs     = new List<Vector2>(2048);
        private static readonly List<int>     s_tris    = new List<int>(3072);

        private void OnDestroy()
        {
            if (_guideMesh != null)
            {
                Destroy(_guideMesh);
                _guideMesh = null;
            }
        }

        public void HideGuide()
        {
            ActivePhase = VoxelGuidePhase.None;
            RenderedGreenPieceCount = 0;
            RenderedRedWasteQuadCount = 0;
            RenderedRedKerfQuadCount = 0;
            if (_guideGo != null && _guideGo.activeSelf)
                _guideGo.SetActive(false);
        }

        /// <summary>
        /// Rendu multi-pieces complet directement depuis la grille micro-voxels :
        /// - Toutes les pieces utiles planifiees en VERT (+0.004 m, contours nets + leger voile vert)
        /// - Tous les traits de separation (1 voxel) entre pieces vertes en ROUGE VIF
        /// - Uniquement les chutes en trop (bouts/bords/sur-epaisseur) en ROUGE SEMI-TRANSPARENT (alpha 0.45)
        /// - Anneau de coupe actif (8 mm) sur le prochain plan de coupe a executer.
        /// </summary>
        public void RenderMultiPieceLayout(
            VoxelWoodBlock vwb,
            VoxelGuidePhase phase,
            List<PlannedBoardPiece> pieces,
            byte[] roleMask,
            Vector3 activeCutLocalPt,
            Vector3 activeCutLocalNrm,
            bool hasActiveCutPlane)
        {
            if (vwb == null || !vwb.IsInitialized || pieces == null || pieces.Count == 0 || roleMask == null)
            {
                HideGuide();
                return;
            }

            if (!vwb.GetSolidBounds(out int aMinX, out int aMaxX, out int aMinY, out int aMaxY, out int aMinZ, out int aMaxZ))
            {
                HideGuide();
                return;
            }

            EnsureUnifiedMeshObject();
            if (_guideGo == null || _guideMesh == null) return;

            s_verts.Clear();
            s_normals.Clear();
            s_uvs.Clear();
            s_tris.Clear();

            Vector3 origin = vwb.GridOriginLocal;
            float vs = vwb.VoxelSize;

            // 1. TOUTES LES PIECES UTILES EN VERT (contour +0.004 m + subtil voile translucide sur les faces)
            int greenCount = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                PlannedBoardPiece p = pieces[i];
                if (p.IsExtracted) continue;

                // Verifie que la piece possede encore des voxels solides dans la grille actuelle
                if (p.MaxX < aMinX || p.MinX > aMaxX || p.MaxZ < aMinZ || p.MinZ > aMaxZ)
                    continue;

                Vector3 c = BoxCenter(origin, vs, p.MinX, p.MaxX, p.MinY, p.MaxY, p.MinZ, p.MaxZ);
                Vector3 sz = BoxSize(vs, p.MinX, p.MaxX, p.MinY, p.MaxY, p.MinZ, p.MaxZ);

                // Voile vert translucide leger (+0.0032 m -> 0 Z-fighting, veinage bois toujours bien lisible!)
                AppendBox(c, sz + Vector3.one * (GreenTintPad * 2f), UvGreenVolume);
                // Cadre vert net 12 aretes (+0.004 m) delimitant chaque piece au millimetre pres
                AppendWireframeBox(c, sz + Vector3.one * (GreenOutPad * 2f), GreenEdgeThick, UvGreenFrame);
                greenCount++;
            }

            if (greenCount == 0)
            {
                HideGuide();
                return;
            }

            // 2. UNIQUEMENT LES CHUTES ROUGES (alpha 0.45) & TRAITS DE SCIE 1 VOXEL (rouge vif)
            //    Parcours exact des faces exposees des voxels rouges -> ZERO recouvrement sur les pieces vertes!
            int wasteQuads = 0;
            int kerfQuads = 0;
            EmitExactRoleSurfaceQuads(vwb, roleMask, aMinX, aMaxX, aMinY, aMaxY, aMinZ, aMaxZ, ref wasteQuads, ref kerfQuads);

            // 3. ANNEAU DE COUPE ACTIF (8 mm rouge vif) SUR LE PROCHAIN PLAN A SCIER / RABOTER
            if (hasActiveCutPlane)
            {
                Vector3 fullCenter = BoxCenter(origin, vs, aMinX, aMaxX, aMinY, aMaxY, aMinZ, aMaxZ);
                Vector3 fullSize = BoxSize(vs, aMinX, aMaxX, aMinY, aMaxY, aMinZ, aMaxZ);
                AppendCutRing(fullCenter, fullSize, activeCutLocalPt, activeCutLocalNrm, UvRedKerf);
            }

            UploadGuideMesh();

            ActivePhase = phase;
            RenderedGreenPieceCount = greenCount;
            RenderedRedWasteQuadCount = wasteQuads;
            RenderedRedKerfQuadCount = kerfQuads;
            _guideGo.SetActive(true);
        }

        /// <summary>
        /// Methode de compatibilite pour un plan simple (ex. SetTargetCutPlaneMask en coupe unique).
        /// </summary>
        public void RenderSequentialPhase(
            VoxelGuidePhase phase,
            Vector3 gridOriginLocal,
            float voxelSize,
            int aMinX, int aMaxX, int aMinY, int aMaxY, int aMinZ, int aMaxZ,
            int kMinX, int kMaxX, int kMinY, int kMaxY, int kMinZ, int kMaxZ,
            Vector3 cutLocalPt,
            Vector3 cutLocalNrm)
        {
            if (phase == VoxelGuidePhase.None || aMaxX < aMinX || kMaxX < kMinX)
            {
                HideGuide();
                return;
            }

            EnsureUnifiedMeshObject();
            if (_guideGo == null || _guideMesh == null) return;

            s_verts.Clear();
            s_normals.Clear();
            s_uvs.Clear();
            s_tris.Clear();

            Vector3 keepCenter = BoxCenter(gridOriginLocal, voxelSize, kMinX, kMaxX, kMinY, kMaxY, kMinZ, kMaxZ);
            Vector3 keepSize = BoxSize(voxelSize, kMinX, kMaxX, kMinY, kMaxY, kMinZ, kMaxZ);
            AppendBox(keepCenter, keepSize + Vector3.one * (GreenTintPad * 2f), UvGreenVolume);
            AppendWireframeBox(keepCenter, keepSize + Vector3.one * (GreenOutPad * 2f), GreenEdgeThick, UvGreenFrame);

            int wasteQuads = 0;
            if (phase == VoxelGuidePhase.PhaseA_CutLength && aMaxX > kMaxX)
            {
                Vector3 rc = BoxCenter(gridOriginLocal, voxelSize, kMaxX + 1, aMaxX, aMinY, aMaxY, aMinZ, aMaxZ);
                Vector3 rs = BoxSize(voxelSize, kMaxX + 1, aMaxX, aMinY, aMaxY, aMinZ, aMaxZ) + Vector3.one * (WasteFacePad * 2f);
                AppendBox(rc, rs, UvRedWaste);
                wasteQuads = 6;
            }
            else if (phase == VoxelGuidePhase.PhaseB_RefineWidth && (aMinZ < kMinZ || aMaxZ > kMaxZ))
            {
                int eMinZ = aMinZ < kMinZ ? aMinZ : (kMaxZ + 1);
                int eMaxZ = aMinZ < kMinZ ? (kMinZ - 1) : aMaxZ;
                Vector3 rc = BoxCenter(gridOriginLocal, voxelSize, aMinX, aMaxX, aMinY, aMaxY, eMinZ, eMaxZ);
                Vector3 rs = BoxSize(voxelSize, aMinX, aMaxX, aMinY, aMaxY, eMinZ, eMaxZ) + Vector3.one * (WasteFacePad * 2f);
                AppendBox(rc, rs, UvRedWaste);
                wasteQuads = 6;
            }
            else if (phase == VoxelGuidePhase.PhaseB_RefineThickness && aMaxY > kMaxY)
            {
                Vector3 rc = BoxCenter(gridOriginLocal, voxelSize, aMinX, aMaxX, kMaxY + 1, aMaxY, aMinZ, aMaxZ);
                Vector3 rs = BoxSize(voxelSize, aMinX, aMaxX, kMaxY + 1, aMaxY, aMinZ, aMaxZ) + Vector3.one * (WasteFacePad * 2f);
                AppendBox(rc, rs, UvRedWaste);
                wasteQuads = 6;
            }

            Vector3 fullCenter = BoxCenter(gridOriginLocal, voxelSize, aMinX, aMaxX, aMinY, aMaxY, aMinZ, aMaxZ);
            Vector3 fullSize = BoxSize(voxelSize, aMinX, aMaxX, aMinY, aMaxY, aMinZ, aMaxZ);
            AppendCutRing(fullCenter, fullSize, cutLocalPt, cutLocalNrm, UvRedKerf);

            UploadGuideMesh();

            ActivePhase = phase;
            RenderedGreenPieceCount = 1;
            RenderedRedWasteQuadCount = wasteQuads;
            RenderedRedKerfQuadCount = 4;
            _guideGo.SetActive(true);
        }

        /// <summary>
        /// Emet uniquement les faces externes exposees des voxels rouges (RoleRemovableWaste et RoleKerfSeparator),
        /// fusionnees par rangees le long de X pour minimiser le nombre de triangles (60 FPS mobile) tout en
        /// garantissant qu'AUCUNE face rouge ne recouvre un voxel vert!
        /// </summary>
        private static void EmitExactRoleSurfaceQuads(
            VoxelWoodBlock vwb, byte[] roleMask,
            int minX, int maxX, int minY, int maxY, int minZ, int maxZ,
            ref int wasteQuads, ref int kerfQuads)
        {
            int sx = vwb.SizeX, sy = vwb.SizeY, sz = vwb.SizeZ;
            Vector3 origin = vwb.GridOriginLocal;
            float vs = vwb.VoxelSize;

            // Pour chaque face exterieure (+Y, -Y, +Z, -Z, +X, -X), fusionne les runs contigus de meme role!
            // 1) Faces +Y et -Y (fusionnees le long de X -> super compact pour la vue de dessus!)
            for (int z = minZ; z <= maxZ; z++)
            for (int y = minY; y <= maxY; y++)
            {
                int row = (z * sy + y) * sx;
                for (int dirSign = -1; dirSign <= 1; dirSign += 2)
                {
                    int ny = y + dirSign;
                    int x = minX;
                    while (x <= maxX)
                    {
                        byte role = GetExposedRole(vwb, roleMask, sx, sy, sz, row + x, x, ny, z);
                        if (role < MultiPieceBoardLayout.RoleKerfSeparator) { x++; continue; }

                        int runStart = x;
                        x++;
                        while (x <= maxX && GetExposedRole(vwb, roleMask, sx, sy, sz, row + x, x, ny, z) == role)
                            x++;

                        bool isKerf = (role == MultiPieceBoardLayout.RoleKerfSeparator);
                        float pad = isKerf ? KerfFacePad : WasteFacePad;
                        float fy = origin.y + (dirSign > 0 ? (y + 1) * vs + pad : y * vs - pad);
                        float x0 = origin.x + runStart * vs;
                        float x1 = origin.x + x * vs;
                        float z0 = origin.z + z * vs;
                        float z1 = origin.z + (z + 1) * vs;

                        Vector2 uv = isKerf ? UvRedKerf : UvRedWaste;
                        if (dirSign > 0)
                            AppendQuad(new Vector3(x0, fy, z0), new Vector3(x0, fy, z1), new Vector3(x1, fy, z1), new Vector3(x1, fy, z0), Vector3.up, uv);
                        else
                            AppendQuad(new Vector3(x0, fy, z0), new Vector3(x1, fy, z0), new Vector3(x1, fy, z1), new Vector3(x0, fy, z1), Vector3.down, uv);

                        if (isKerf) kerfQuads++; else wasteQuads++;
                    }
                }
            }

            // 2) Faces +Z et -Z (fusionnees le long de X)
            for (int z = minZ; z <= maxZ; z++)
            for (int y = minY; y <= maxY; y++)
            {
                int row = (z * sy + y) * sx;
                for (int dirSign = -1; dirSign <= 1; dirSign += 2)
                {
                    int nz = z + dirSign;
                    int x = minX;
                    while (x <= maxX)
                    {
                        byte role = GetExposedRole(vwb, roleMask, sx, sy, sz, row + x, x, y, nz);
                        if (role < MultiPieceBoardLayout.RoleKerfSeparator) { x++; continue; }

                        int runStart = x;
                        x++;
                        while (x <= maxX && GetExposedRole(vwb, roleMask, sx, sy, sz, row + x, x, y, nz) == role)
                            x++;

                        bool isKerf = (role == MultiPieceBoardLayout.RoleKerfSeparator);
                        float pad = isKerf ? KerfFacePad : WasteFacePad;
                        float fz = origin.z + (dirSign > 0 ? (z + 1) * vs + pad : z * vs - pad);
                        float x0 = origin.x + runStart * vs;
                        float x1 = origin.x + x * vs;
                        float y0 = origin.y + y * vs;
                        float y1 = origin.y + (y + 1) * vs;

                        Vector2 uv = isKerf ? UvRedKerf : UvRedWaste;
                        if (dirSign > 0)
                            AppendQuad(new Vector3(x0, y0, fz), new Vector3(x1, y0, fz), new Vector3(x1, y1, fz), new Vector3(x0, y1, fz), Vector3.forward, uv);
                        else
                            AppendQuad(new Vector3(x0, y0, fz), new Vector3(x0, y1, fz), new Vector3(x1, y1, fz), new Vector3(x1, y0, fz), Vector3.back, uv);

                        if (isKerf) kerfQuads++; else wasteQuads++;
                    }
                }
            }

            // 3) Faces +X et -X (fusionnees le long de Z)
            for (int x = minX; x <= maxX; x++)
            for (int y = minY; y <= maxY; y++)
            {
                for (int dirSign = -1; dirSign <= 1; dirSign += 2)
                {
                    int nx = x + dirSign;
                    int z = minZ;
                    while (z <= maxZ)
                    {
                        int idx = (z * sy + y) * sx + x;
                        byte role = GetExposedRole(vwb, roleMask, sx, sy, sz, idx, nx, y, z);
                        if (role < MultiPieceBoardLayout.RoleKerfSeparator) { z++; continue; }

                        int runStart = z;
                        z++;
                        while (z <= maxZ && GetExposedRole(vwb, roleMask, sx, sy, sz, (z * sy + y) * sx + x, nx, y, z) == role)
                            z++;

                        bool isKerf = (role == MultiPieceBoardLayout.RoleKerfSeparator);
                        float pad = isKerf ? KerfFacePad : WasteFacePad;
                        float fx = origin.x + (dirSign > 0 ? (x + 1) * vs + pad : x * vs - pad);
                        float y0 = origin.y + y * vs;
                        float y1 = origin.y + (y + 1) * vs;
                        float z0 = origin.z + runStart * vs;
                        float z1 = origin.z + z * vs;

                        Vector2 uv = isKerf ? UvRedKerf : UvRedWaste;
                        if (dirSign > 0)
                            AppendQuad(new Vector3(fx, y0, z0), new Vector3(fx, y1, z0), new Vector3(fx, y1, z1), new Vector3(fx, y0, z1), Vector3.right, uv);
                        else
                            AppendQuad(new Vector3(fx, y0, z0), new Vector3(fx, y0, z1), new Vector3(fx, y1, z1), new Vector3(fx, y1, z0), Vector3.left, uv);

                        if (isKerf) kerfQuads++; else wasteQuads++;
                    }
                }
            }
        }

        private static byte GetExposedRole(VoxelWoodBlock vwb, byte[] roleMask, int sx, int sy, int sz, int idx, int nx, int ny, int nz)
        {
            if (!vwb.IsVoxelSolidAtIndex(idx)) return 0;
            byte role = roleMask[idx];
            if (role < MultiPieceBoardLayout.RoleKerfSeparator) return 0;

            // La face est exposee si le voisin est hors grille ou vide (non solide)
            if ((uint)nx < (uint)sx && (uint)ny < (uint)sy && (uint)nz < (uint)sz)
            {
                int nIdx = (nz * sy + ny) * sx + nx;
                if (vwb.IsVoxelSolidAtIndex(nIdx)) return 0;
            }
            return role;
        }

        private static void AppendCutRing(Vector3 fullCenter, Vector3 fullSize, Vector3 cutLocalPt, Vector3 cutLocalNrm, Vector2 uv)
        {
            Vector3 nrm = cutLocalNrm.sqrMagnitude > 0.001f ? cutLocalNrm.normalized : Vector3.right;
            Vector3 refUp = Mathf.Abs(nrm.y) < 0.85f ? Vector3.up : Vector3.forward;
            Vector3 uAxis = Vector3.Cross(refUp, nrm).normalized;
            Vector3 vAxis = Vector3.Cross(nrm, uAxis).normalized;

            float planeDist = Vector3.Dot(fullCenter - cutLocalPt, nrm);
            Vector3 ringCenter = fullCenter - nrm * planeDist;

            float spanU = Mathf.Abs(uAxis.x) * fullSize.x + Mathf.Abs(uAxis.y) * fullSize.y + Mathf.Abs(uAxis.z) * fullSize.z;
            float spanV = Mathf.Abs(vAxis.x) * fullSize.x + Mathf.Abs(vAxis.y) * fullSize.y + Mathf.Abs(vAxis.z) * fullSize.z;
            float halfU = spanU * 0.5f + RingOutPad;
            float halfV = spanV * 0.5f + RingOutPad;

            Quaternion ringRot = Quaternion.LookRotation(uAxis, vAxis);
            AppendOrientedBox(ringCenter + vAxis * halfV, ringRot, new Vector3(RingThick, RingThick, spanU + RingOutPad * 2f + RingThick), uv);
            AppendOrientedBox(ringCenter - vAxis * halfV, ringRot, new Vector3(RingThick, RingThick, spanU + RingOutPad * 2f + RingThick), uv);
            AppendOrientedBox(ringCenter + uAxis * halfU, ringRot, new Vector3(RingThick, spanV + RingOutPad * 2f + RingThick, RingThick), uv);
            AppendOrientedBox(ringCenter - uAxis * halfU, ringRot, new Vector3(RingThick, spanV + RingOutPad * 2f + RingThick, RingThick), uv);
        }

        private static void AppendWireframeBox(Vector3 c, Vector3 sz, float t, Vector2 uv)
        {
            float hx = sz.x * 0.5f;
            float hy = sz.y * 0.5f;
            float hz = sz.z * 0.5f;

            // 4 aretes le long de X
            AppendBox(c + new Vector3(0f, -hy, -hz), new Vector3(sz.x + t, t, t), uv);
            AppendBox(c + new Vector3(0f,  hy, -hz), new Vector3(sz.x + t, t, t), uv);
            AppendBox(c + new Vector3(0f, -hy,  hz), new Vector3(sz.x + t, t, t), uv);
            AppendBox(c + new Vector3(0f,  hy,  hz), new Vector3(sz.x + t, t, t), uv);

            // 4 aretes le long de Y
            AppendBox(c + new Vector3(-hx, 0f, -hz), new Vector3(t, sz.y + t, t), uv);
            AppendBox(c + new Vector3( hx, 0f, -hz), new Vector3(t, sz.y + t, t), uv);
            AppendBox(c + new Vector3(-hx, 0f,  hz), new Vector3(t, sz.y + t, t), uv);
            AppendBox(c + new Vector3( hx, 0f,  hz), new Vector3(t, sz.y + t, t), uv);

            // 4 aretes le long de Z
            AppendBox(c + new Vector3(-hx, -hy, 0f), new Vector3(t, t, sz.z + t), uv);
            AppendBox(c + new Vector3( hx, -hy, 0f), new Vector3(t, t, sz.z + t), uv);
            AppendBox(c + new Vector3(-hx,  hy, 0f), new Vector3(t, t, sz.z + t), uv);
            AppendBox(c + new Vector3( hx,  hy, 0f), new Vector3(t, t, sz.z + t), uv);
        }

        private static void AppendBox(Vector3 c, Vector3 sz, Vector2 uv)
        {
            float hx = sz.x * 0.5f, hy = sz.y * 0.5f, hz = sz.z * 0.5f;
            Vector3 p000 = new Vector3(c.x - hx, c.y - hy, c.z - hz);
            Vector3 p100 = new Vector3(c.x + hx, c.y - hy, c.z - hz);
            Vector3 p110 = new Vector3(c.x + hx, c.y + hy, c.z - hz);
            Vector3 p010 = new Vector3(c.x - hx, c.y + hy, c.z - hz);
            Vector3 p001 = new Vector3(c.x - hx, c.y - hy, c.z + hz);
            Vector3 p101 = new Vector3(c.x + hx, c.y - hy, c.z + hz);
            Vector3 p111 = new Vector3(c.x + hx, c.y + hy, c.z + hz);
            Vector3 p011 = new Vector3(c.x - hx, c.y + hy, c.z + hz);

            AppendQuad(p010, p011, p111, p110, Vector3.up, uv);
            AppendQuad(p000, p100, p101, p001, Vector3.down, uv);
            AppendQuad(p001, p101, p111, p011, Vector3.forward, uv);
            AppendQuad(p000, p010, p110, p100, Vector3.back, uv);
            AppendQuad(p100, p110, p111, p101, Vector3.right, uv);
            AppendQuad(p000, p001, p011, p010, Vector3.left, uv);
        }

        private static void AppendOrientedBox(Vector3 c, Quaternion rot, Vector3 sz, Vector2 uv)
        {
            Vector3 rx = rot * Vector3.right;
            Vector3 ry = rot * Vector3.up;
            Vector3 rz = rot * Vector3.forward;
            Vector3 ex = rx * (sz.x * 0.5f);
            Vector3 ey = ry * (sz.y * 0.5f);
            Vector3 ez = rz * (sz.z * 0.5f);

            Vector3 p000 = c - ex - ey - ez;
            Vector3 p100 = c + ex - ey - ez;
            Vector3 p110 = c + ex + ey - ez;
            Vector3 p010 = c - ex + ey - ez;
            Vector3 p001 = c - ex - ey + ez;
            Vector3 p101 = c + ex - ey + ez;
            Vector3 p111 = c + ex + ey + ez;
            Vector3 p011 = c - ex + ey + ez;

            AppendQuad(p010, p011, p111, p110,  ry, uv);
            AppendQuad(p000, p100, p101, p001, -ry, uv);
            AppendQuad(p001, p101, p111, p011,  rz, uv);
            AppendQuad(p000, p010, p110, p100, -rz, uv);
            AppendQuad(p100, p110, p111, p101,  rx, uv);
            AppendQuad(p000, p001, p011, p010, -rx, uv);
        }

        private static void AppendQuad(Vector3 a, Vector3 b, Vector3 c, Vector3 d, Vector3 nrm, Vector2 uv)
        {
            int v0 = s_verts.Count;
            s_verts.Add(a); s_verts.Add(b); s_verts.Add(c); s_verts.Add(d);
            s_normals.Add(nrm); s_normals.Add(nrm); s_normals.Add(nrm); s_normals.Add(nrm);
            s_uvs.Add(uv); s_uvs.Add(uv); s_uvs.Add(uv); s_uvs.Add(uv);
            s_tris.Add(v0); s_tris.Add(v0 + 1); s_tris.Add(v0 + 2);
            s_tris.Add(v0); s_tris.Add(v0 + 2); s_tris.Add(v0 + 3);
        }

        private void UploadGuideMesh()
        {
            _guideMesh.Clear();
            _guideMesh.SetVertices(s_verts);
            _guideMesh.SetNormals(s_normals);
            _guideMesh.SetUVs(0, s_uvs);
            _guideMesh.SetTriangles(s_tris, 0, calculateBounds: true);
        }

        private void EnsureUnifiedMeshObject()
        {
            if (_guideGo != null) return;
            EnsureSharedUnifiedMaterial();

            _guideGo = new GameObject("VoxelCutGuide_UnifiedMesh");
            _guideGo.transform.SetParent(transform, false);
            _guideGo.transform.localPosition = Vector3.zero;
            _guideGo.transform.localRotation = Quaternion.identity;
            _guideGo.transform.localScale = Vector3.one;

            _mf = _guideGo.AddComponent<MeshFilter>();
            _mr = _guideGo.AddComponent<MeshRenderer>();
            _mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
            _mr.receiveShadows = false;
            _mr.sharedMaterial = s_unifiedGuideMat;

            _guideMesh = new Mesh { name = $"VoxelGuideMesh_{gameObject.name}" };
            _guideMesh.MarkDynamic();
            _mf.sharedMesh = _guideMesh;

            _guideGo.SetActive(false);
        }

        private static void EnsureSharedUnifiedMaterial()
        {
            if (s_unifiedGuideMat != null && s_paletteTex != null) return;

            // Palette 4x1 RGBA32 Point : 1 seul materiau partage pour VERT vif, VERT doux, ROUGE chute 0.45 et ROUGE kerf!
            s_paletteTex = new Texture2D(4, 1, TextureFormat.RGBA32, mipChain: false)
            {
                name = "Tex_VoxelCutGuide_Palette4x1",
                filterMode = FilterMode.Point,
                wrapMode = TextureWrapMode.Clamp
            };
            s_paletteTex.SetPixels(new Color[]
            {
                new Color(0.10f, 0.96f, 0.34f, 0.95f), // Pixel 0 : Contour VERT vif (+0.004 m)
                new Color(0.14f, 0.94f, 0.38f, 0.24f), // Pixel 1 : Voile VERT translucide doux
                new Color(1.00f, 0.12f, 0.10f, 0.45f), // Pixel 2 : Chutes ROUGES semi-transparentes (alpha 0.45)
                new Color(1.00f, 0.04f, 0.04f, 0.96f)  // Pixel 3 : Trait de scie 1 voxel & anneau ROUGE VIF
            });
            s_paletteTex.Apply(updateMipmaps: false, makeNoLongerReadable: true);

            Shader haloSh = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
            s_unifiedGuideMat = new Material(haloSh)
            {
                name = "Mat_VoxelCutGuide_Unified",
                enableInstancing = true
            };
            s_unifiedGuideMat.SetTexture("_BaseMap", s_paletteTex);
            // Avec PulseSpeed=0 et RimPower=0 dans BlueprintHaloMobile :
            // rim = 1.0, pulse = 0.78 -> _BaseColor.a = 1.28 donne alpha exactement egal a texCol.a (0.45 pour rouge!)
            s_unifiedGuideMat.SetColor("_BaseColor", new Color(1.0f, 1.0f, 1.0f, 1.282f));
            s_unifiedGuideMat.SetFloat("_PulseSpeed", 0.0f);
            s_unifiedGuideMat.SetFloat("_RimPower", 0.0f);
            s_unifiedGuideMat.renderQueue = 3018;
        }

        private static Vector3 BoxCenter(Vector3 origin, float vs, int minX, int maxX, int minY, int maxY, int minZ, int maxZ)
        {
            return origin + new Vector3(
                (minX + maxX + 1) * 0.5f * vs,
                (minY + maxY + 1) * 0.5f * vs,
                (minZ + maxZ + 1) * 0.5f * vs);
        }

        private static Vector3 BoxSize(float vs, int minX, int maxX, int minY, int maxY, int minZ, int maxZ)
        {
            return new Vector3(
                (maxX - minX + 1) * vs,
                (maxY - minY + 1) * vs,
                (maxZ - minZ + 1) * vs);
        }
    }
}

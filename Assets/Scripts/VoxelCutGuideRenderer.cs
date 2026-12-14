using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Phase sequentielle active du gabarit voxel sur une planche posee sur l'etabli ou une machine.
    /// Evite de recouvrir toute la planche en rouge en separant la coupe longueur (Phase A)
    /// de l'affinage epaisseur/largeur (Phase B).
    /// </summary>
    public enum VoxelGuidePhase
    {
        None = 0,
        PhaseA_CutLength = 1,      // 1. Couper les bouts rouges (longueur X) — bois central naturel + cadre vert +0.005 m
        PhaseB_RefineWidth = 2,    // 2. Affiner le cote (largeur Z) — liseré rouge lateral uniquement + volume vert visible
        PhaseB_RefineThickness = 3,// 2. Affiner le dessus (epaisseur Y) — fin plan rouge superieur uniquement + volume vert visible
        PhaseB_TurnCylinder = 4    // 2. Affiner/tourner les aretes — volume vert central bien visible
    }

    /// <summary>
    /// Afficheur sequentiel du gabarit micro-voxels sans Z-fighting (60 FPS iPhone 16e Safari iOS WebGL) :
    /// - Reutilise un pool fixe de primitives (12 aretes cadre vert + 1 voile rouge de phase + 4 barres anneau rouge 8mm)
    ///   et 3 materiaux partages GPU-instanced -> ZERO allocation GC par coupe / par frame!
    /// - Phase A : affiche UNIQUEMENT les extremites en exces sur X en rouge (alpha 0.45) + anneau rouge vif (0.008 m),
    ///   tandis que le bois central a garder reste 100 % naturel dans un cadre vert net (+0.005 m).
    /// - Phase B : apres coupe des bouts, affiche UNIQUEMENT un fin plan/lisere rouge sur la face superieure (Y)
    ///   ou laterale (Z), tout en laissant le volume interieur vert parfaitement visible dessous/a cote!
    /// </summary>
    [DisallowMultipleComponent]
    public class VoxelCutGuideRenderer : MonoBehaviour
    {
        private const float KeepFramePad   = 0.005f;  // +0.005 m autour du bois -> ZERO Z-fighting!
        private const float KeepEdgeThick  = 0.0055f; // Epaisseur fine et nette du cadre vert (12 aretes)
        private const float ExcessPad      = 0.0045f;
        private const float RingThick      = 0.008f;  // Anneau/trait de coupe rouge vif 8 mm
        private const float RingOutPad     = 0.0065f;

        public VoxelGuidePhase ActivePhase { get; private set; } = VoxelGuidePhase.None;
        public bool IsGuideVisible => _rootGo != null && _rootGo.activeSelf;

        private GameObject _rootGo;
        private readonly GameObject[] _greenFrameEdges = new GameObject[12];
        private GameObject _excessPhaseRedGo;
        private readonly GameObject[] _cutRingBars = new GameObject[4];

        // Materiaux partages GPU-instanced (zero allocation par piece!)
        private static Material s_greenFrameMat;
        private static Material s_excessRedMat;
        private static Material s_cutRingRedMat;

        public void HideGuide()
        {
            ActivePhase = VoxelGuidePhase.None;
            if (_rootGo != null && _rootGo.activeSelf)
                _rootGo.SetActive(false);
        }

        /// <summary>
        /// Met a jour le rendu sequentiel (Phase A ou Phase B) a partir des bornes voxels reelles.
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

            EnsurePooledObjects();
            if (_rootGo == null) return;

            ActivePhase = phase;
            _rootGo.SetActive(true);

            // 1. CADRE VERT NET (+0.005 m) ENTOURANT LE VOLUME A GARDER (bois naturel 100 % visible a l'interieur!)
            //    En Phase A : encadre toute la section centrale a garder sur X (avec la hauteur/largeur actuelles de la planche
            //    pour qu'aucun voile rouge ne recouvre le dessus pendant la coupe en longueur!).
            //    En Phase B : encadre exactement le volume cible final (kMin..kMax) bien visible sous le plan rouge!
            Vector3 keepCenter, keepSize;
            if (phase == VoxelGuidePhase.PhaseA_CutLength)
            {
                keepCenter = BoxCenter(gridOriginLocal, voxelSize, kMinX, kMaxX, aMinY, aMaxY, aMinZ, aMaxZ);
                keepSize = BoxSize(voxelSize, kMinX, kMaxX, aMinY, aMaxY, aMinZ, aMaxZ);
            }
            else
            {
                keepCenter = BoxCenter(gridOriginLocal, voxelSize, kMinX, kMaxX, kMinY, kMaxY, kMinZ, kMaxZ);
                keepSize = BoxSize(voxelSize, kMinX, kMaxX, kMinY, kMaxY, kMinZ, kMaxZ);
            }
            UpdateGreenWireframeBox(keepCenter, keepSize + Vector3.one * (KeepFramePad * 2f));

            // 2. ZONE ROUGE SEMI-TRANSPARENTE (alpha 0.45) : STRICTEMENT LIMITEE A LA PHASE ACTIVE!
            bool showRedBox = false;
            Vector3 redCenter = Vector3.zero;
            Vector3 redSize = Vector3.zero;

            if (phase == VoxelGuidePhase.PhaseA_CutLength && aMaxX > kMaxX)
            {
                // Phase A : UNIQUEMENT les bouts en exces sur X (kMaxX+1 .. aMaxX) — ZERO rouge sur le milieu/dessus!
                int eMinX = kMaxX + 1;
                redCenter = BoxCenter(gridOriginLocal, voxelSize, eMinX, aMaxX, aMinY, aMaxY, aMinZ, aMaxZ);
                redSize = BoxSize(voxelSize, eMinX, aMaxX, aMinY, aMaxY, aMinZ, aMaxZ) + Vector3.one * (ExcessPad * 2f);
                showRedBox = true;
            }
            else if (phase == VoxelGuidePhase.PhaseB_RefineWidth && (aMinZ < kMinZ || aMaxZ > kMaxZ))
            {
                // Phase B (Largeur Z) : UNIQUEMENT la fine bande laterale en exces sur Z (arriere -Z ou +Z)
                // en gardant le volume vert parfaitement visible a l'avant face au joueur!
                int eMinZ = aMinZ < kMinZ ? aMinZ : (kMaxZ + 1);
                int eMaxZ = aMinZ < kMinZ ? (kMinZ - 1) : aMaxZ;
                redCenter = BoxCenter(gridOriginLocal, voxelSize, aMinX, aMaxX, aMinY, aMaxY, eMinZ, eMaxZ);
                redSize = BoxSize(voxelSize, aMinX, aMaxX, aMinY, aMaxY, eMinZ, eMaxZ) + Vector3.one * (ExcessPad * 2f);
                showRedBox = true;
            }
            else if (phase == VoxelGuidePhase.PhaseB_RefineThickness && aMaxY > kMaxY)
            {
                // Phase B (Epaisseur Y) : UNIQUEMENT un fin plan/tranche rouge sur la face superieure (kMaxY+1 .. aMaxY)!
                // Le volume vert en dessous reste 100 % degage et lisible!
                int eMinY = kMaxY + 1;
                redCenter = BoxCenter(gridOriginLocal, voxelSize, aMinX, aMaxX, eMinY, aMaxY, aMinZ, aMaxZ);
                Vector3 rawSlab = BoxSize(voxelSize, aMinX, aMaxX, eMinY, aMaxY, aMinZ, aMaxZ);
                redSize = new Vector3(
                    rawSlab.x + ExcessPad * 2f,
                    Mathf.Min(rawSlab.y + 0.004f, voxelSize * 1.4f),
                    rawSlab.z + ExcessPad * 2f);
                // Plaque le fin plan rouge au sommet de la couche a raboter
                float topY = gridOriginLocal.y + (aMaxY + 1) * voxelSize + 0.004f;
                redCenter.y = topY - redSize.y * 0.5f;
                showRedBox = true;
            }
            else if (phase == VoxelGuidePhase.PhaseB_TurnCylinder)
            {
                // Phase B (Tournage cylindrique) : fin liseré rouge sur la face superieure uniquement (sans masquer le cadre vert!)
                redCenter = BoxCenter(gridOriginLocal, voxelSize, aMinX, aMaxX, aMaxY, aMaxY, aMinZ, aMaxZ);
                redCenter.y = gridOriginLocal.y + (aMaxY + 1) * voxelSize + 0.005f;
                Vector3 span = BoxSize(voxelSize, aMinX, aMaxX, aMaxY, aMaxY, aMinZ, aMaxZ);
                redSize = new Vector3(span.x + 0.006f, 0.006f, span.z + 0.006f);
                showRedBox = true;
            }

            if (_excessPhaseRedGo != null)
            {
                _excessPhaseRedGo.SetActive(showRedBox);
                if (showRedBox)
                {
                    _excessPhaseRedGo.transform.localPosition = redCenter;
                    _excessPhaseRedGo.transform.localRotation = Quaternion.identity;
                    _excessPhaseRedGo.transform.localScale = redSize;
                }
            }

            // 3. ANNEAU / LISERE DE COUPE ROUGE VIF EPAIS (0.008 m) SUR LE PLAN EXACT DE LA PHASE ACTIVE!
            Vector3 fullCenter = BoxCenter(gridOriginLocal, voxelSize, aMinX, aMaxX, aMinY, aMaxY, aMinZ, aMaxZ);
            Vector3 fullSize = BoxSize(voxelSize, aMinX, aMaxX, aMinY, aMaxY, aMinZ, aMaxZ);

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
            SetCutRingBar(0, ringCenter + vAxis * halfV, ringRot, new Vector3(RingThick, RingThick, spanU + RingOutPad * 2f + RingThick));
            SetCutRingBar(1, ringCenter - vAxis * halfV, ringRot, new Vector3(RingThick, RingThick, spanU + RingOutPad * 2f + RingThick));
            SetCutRingBar(2, ringCenter + uAxis * halfU, ringRot, new Vector3(RingThick, spanV + RingOutPad * 2f + RingThick, RingThick));
            SetCutRingBar(3, ringCenter - uAxis * halfU, ringRot, new Vector3(RingThick, spanV + RingOutPad * 2f + RingThick, RingThick));
        }

        private void UpdateGreenWireframeBox(Vector3 c, Vector3 sz)
        {
            float hx = sz.x * 0.5f;
            float hy = sz.y * 0.5f;
            float hz = sz.z * 0.5f;
            float t = KeepEdgeThick;

            // 4 aretes le long de X
            SetGreenEdge(0, c + new Vector3(0f, -hy, -hz), new Vector3(sz.x + t, t, t));
            SetGreenEdge(1, c + new Vector3(0f,  hy, -hz), new Vector3(sz.x + t, t, t));
            SetGreenEdge(2, c + new Vector3(0f, -hy,  hz), new Vector3(sz.x + t, t, t));
            SetGreenEdge(3, c + new Vector3(0f,  hy,  hz), new Vector3(sz.x + t, t, t));

            // 4 aretes le long de Y
            SetGreenEdge(4, c + new Vector3(-hx, 0f, -hz), new Vector3(t, sz.y + t, t));
            SetGreenEdge(5, c + new Vector3( hx, 0f, -hz), new Vector3(t, sz.y + t, t));
            SetGreenEdge(6, c + new Vector3(-hx, 0f,  hz), new Vector3(t, sz.y + t, t));
            SetGreenEdge(7, c + new Vector3( hx, 0f,  hz), new Vector3(t, sz.y + t, t));

            // 4 aretes le long de Z
            SetGreenEdge(8,  c + new Vector3(-hx, -hy, 0f), new Vector3(t, t, sz.z + t));
            SetGreenEdge(9,  c + new Vector3( hx, -hy, 0f), new Vector3(t, t, sz.z + t));
            SetGreenEdge(10, c + new Vector3(-hx,  hy, 0f), new Vector3(t, t, sz.z + t));
            SetGreenEdge(11, c + new Vector3( hx,  hy, 0f), new Vector3(t, t, sz.z + t));
        }

        private void SetGreenEdge(int i, Vector3 localPos, Vector3 localScale)
        {
            GameObject go = _greenFrameEdges[i];
            if (go == null) return;
            go.SetActive(true);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.identity;
            go.transform.localScale = localScale;
        }

        private void SetCutRingBar(int i, Vector3 localPos, Quaternion localRot, Vector3 localScale)
        {
            GameObject go = _cutRingBars[i];
            if (go == null) return;
            go.SetActive(true);
            go.transform.localPosition = localPos;
            go.transform.localRotation = localRot;
            go.transform.localScale = localScale;
        }

        private void EnsurePooledObjects()
        {
            if (_rootGo != null) return;
            EnsureSharedMaterials();

            _rootGo = new GameObject("VoxelCutGuide_Sequential");
            _rootGo.transform.SetParent(transform, false);

            for (int i = 0; i < 12; i++)
                _greenFrameEdges[i] = CreateVisualBar($"KeepGreenEdge_{i}", _rootGo.transform, s_greenFrameMat);

            _excessPhaseRedGo = CreateVisualBar("PhaseExcess_Red45", _rootGo.transform, s_excessRedMat);

            for (int i = 0; i < 4; i++)
                _cutRingBars[i] = CreateVisualBar($"CutRing_BrightRed_{i}", _rootGo.transform, s_cutRingRedMat);

            _rootGo.SetActive(false);
        }

        private static GameObject CreateVisualBar(string name, Transform parent, Material mat)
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

        private static void EnsureSharedMaterials()
        {
            Shader haloSh = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (s_greenFrameMat == null)
            {
                s_greenFrameMat = new Material(haloSh) { name = "Mat_VoxelFrame_GreenCrisp", enableInstancing = true };
                s_greenFrameMat.SetColor("_BaseColor", new Color(0.12f, 0.96f, 0.36f, 0.94f));
                s_greenFrameMat.SetFloat("_PulseSpeed", 0.0f);
                s_greenFrameMat.SetFloat("_RimPower", 0.15f);
                s_greenFrameMat.renderQueue = 3018;
            }
            if (s_excessRedMat == null)
            {
                s_excessRedMat = new Material(haloSh) { name = "Mat_VoxelPhaseExcess_Red45", enableInstancing = true };
                s_excessRedMat.SetColor("_BaseColor", new Color(1.00f, 0.12f, 0.10f, 0.45f));
                s_excessRedMat.SetFloat("_PulseSpeed", 2.0f);
                s_excessRedMat.SetFloat("_RimPower", 0.8f);
                s_excessRedMat.renderQueue = 3012;
            }
            if (s_cutRingRedMat == null)
            {
                s_cutRingRedMat = new Material(haloSh) { name = "Mat_VoxelPhaseRing_BrightRed", enableInstancing = true };
                s_cutRingRedMat.SetColor("_BaseColor", new Color(1.00f, 0.05f, 0.05f, 0.98f));
                s_cutRingRedMat.SetFloat("_PulseSpeed", 0.0f);
                s_cutRingRedMat.SetFloat("_RimPower", 0.15f);
                s_cutRingRedMat.renderQueue = 3022;
            }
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

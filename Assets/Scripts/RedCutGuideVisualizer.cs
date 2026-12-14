using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Ligne en pointilles ROUGE VIF directement collee sur le bois pour guider la coupe/taille reelle :
    /// - Affiche des pointilles ROUGE VIF epais et tres lisibles sur le bois tenu en main ou pose sur
    ///   l'etabli / une machine des qu'un plan est actif sur le pupitre.
    /// - Passe brievement au VERT vif lorsque le joueur actionne la coupe/taille alignee (E / clic)
    ///   et marque la piece faconnee (isCraftedPiece = true, piecePartId = etape courante).
    /// - Optimisation 60 FPS iPhone 16e : pool pre-alloue de 28 segments GPU-instanced, ZERO allocation GC par frame!
    /// </summary>
    public class RedCutGuideVisualizer : MonoBehaviour
    {
        public static RedCutGuideVisualizer Instance { get; private set; }

        [Header("Materiaux Serialises WebGL-Safe")]
        public Material redDashMaterial;
        public Material greenFlashMaterial;

        private const int PoolSize = 28;
        private const float DashLen = 0.044f;
        private const float DashGap = 0.022f;
        private const float DashThick = 0.0135f;

        public bool IsRedGuideActive { get; private set; }
        public bool IsFlashingGreen => _greenFlashTimer > 0f;
        public int ActiveRedDashCount { get; private set; }
        public WoodCraftPiece GuidedWoodPiece { get; private set; }
        public Vector3 GuidePlanePoint { get; private set; }
        public Vector3 GuidePlaneNormal { get; private set; }

        private readonly GameObject[] _dashPool = new GameObject[PoolSize];
        private readonly Renderer[] _dashRends = new Renderer[PoolSize];
        private readonly List<Vector3> _loopPts = new List<Vector3>(12);

        private Material _runtimeRedMat;
        private Material _runtimeGreenMat;
        private float _greenFlashTimer;
        private FPSInteractionController _fps;

        private void Awake()
        {
            Instance = this;
            EnsureMaterials();
            BuildPool();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void EnsureMaterials()
        {
            if (redDashMaterial != null)
            {
                _runtimeRedMat = redDashMaterial;
            }
            else
            {
                ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance ?? FindAnyObjectByType<ProgressiveFurnitureBuilder>();
                Shader sh = (prog != null && prog.holoGhostMaterial != null)
                    ? prog.holoGhostMaterial.shader
                    : (Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit"));
                _runtimeRedMat = new Material(sh) { name = "Mat_RedCutGuide_Runtime", enableInstancing = true };
                _runtimeRedMat.SetColor("_BaseColor", new Color(1.00f, 0.08f, 0.08f, 0.98f));
            }

            if (greenFlashMaterial != null)
            {
                _runtimeGreenMat = greenFlashMaterial;
            }
            else
            {
                ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance ?? FindAnyObjectByType<ProgressiveFurnitureBuilder>();
                if (prog != null && prog.dashGreenMaterial != null)
                    _runtimeGreenMat = prog.dashGreenMaterial;
                else
                {
                    _runtimeGreenMat = new Material(_runtimeRedMat) { name = "Mat_GreenCutFlash_Runtime", enableInstancing = true };
                    _runtimeGreenMat.SetColor("_BaseColor", new Color(0.14f, 1.00f, 0.36f, 0.98f));
                }
            }
        }

        private void BuildPool()
        {
            GameObject root = new GameObject("RedCutGuide_DashPool");
            root.transform.SetParent(transform, false);
            for (int i = 0; i < PoolSize; i++)
            {
                GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                seg.name = $"RedCutDash_{i}";
                Destroy(seg.GetComponent<Collider>());
                seg.transform.SetParent(root.transform, false);
                Renderer r = seg.GetComponent<Renderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.sharedMaterial = _runtimeRedMat;
                seg.SetActive(false);
                _dashPool[i] = seg;
                _dashRends[i] = r;
            }
        }

        public void RefreshGuideNow()
        {
            LateUpdate();
        }

        /// <summary>
        /// Passe brievement les pointilles rouges au VERT vif au moment d'une coupe/taille reussie
        /// et tamponne la piece comme faconnee pour l'etape active du plan!
        /// </summary>
        public void NotifyCutValidatedOnWood(WoodCraftPiece piece)
        {
            _greenFlashTimer = 0.45f;
            if (piece != null)
                piece.MarkAsCraftedForCurrentStep();
            ApplyDashColors(true);
        }

        /// <summary>
        /// Permet aux tests automatises ou interactions directes d'afficher immediatement les pointilles rouges sur un bois.
        /// </summary>
        public void ForceShowRedGuideOnWood(WoodCraftPiece wood)
        {
            if (wood == null) { HideAll(); return; }
            RenderRedGuideOnPiece(wood, isFaceContour: false);
        }

        private void LateUpdate()
        {
            if (_greenFlashTimer > 0f)
            {
                _greenFlashTimer = Mathf.Max(0f, _greenFlashTimer - Time.deltaTime);
                if (_greenFlashTimer <= 0f)
                    ApplyDashColors(false);
            }

            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            if (prog == null || !prog.IsGuidedActive || prog.CurrentState != ProgressiveStepState.AwaitingPiece || !prog.CurrentStepRequirement.HasValue)
            {
                if (_greenFlashTimer <= 0f) HideAll();
                return;
            }

            FurniturePartRequirement step = prog.CurrentStepRequirement.Value;
            if (step.Category == CraftPartCategory.PlaqueDeVerre)
            {
                if (_greenFlashTimer <= 0f) HideAll();
                return;
            }

            if (_fps == null) _fps = FindAnyObjectByType<FPSInteractionController>();
            WoodCraftPiece target = ResolveTargetWoodToGuide(step);
            if (target == null)
            {
                if (_greenFlashTimer <= 0f) HideAll();
                return;
            }

            // Si le joueur tient le Rabot ou le Ciseau (ou mode Raboteuse/CNC), affiche un contour rouge sur la face superieure ;
            // sinon affiche une ligne de coupe rouge complete tout autour du bois!
            bool faceContour = false;
            if (_fps != null && _fps.EquippedTool != null &&
                (_fps.EquippedTool.toolType == WorkshopToolType.RabotBois || _fps.EquippedTool.toolType == WorkshopToolType.CiseauBois))
            {
                faceContour = true;
            }
            RenderRedGuideOnPiece(target, faceContour);
        }

        private WoodCraftPiece ResolveTargetWoodToGuide(FurniturePartRequirement step)
        {
            string expectedId = ProgressiveFurnitureBuilder.Instance != null
                ? ProgressiveFurnitureBuilder.Instance.GetExpectedPartIdForCurrentStep()
                : "";

            // 1. Bois tenu en main par le joueur (non encore taille pour cette etape)
            if (_fps != null && _fps.HeldObject != null)
            {
                WoodCraftPiece held = _fps.HeldObject.GetComponent<WoodCraftPiece>();
                if (IsRawOrPendingForStep(held, expectedId)) return held;
            }

            // 2. Bois vise par la camera avec un outil manuel (Scie a main, Rabot, Ciseau)
            if (_fps != null && _fps.playerCamera != null && _fps.EquippedTool != null)
            {
                WorkshopToolType tt = _fps.EquippedTool.toolType;
                if (tt == WorkshopToolType.ScieAMain || tt == WorkshopToolType.RabotBois || tt == WorkshopToolType.CiseauBois)
                {
                    Ray ray = new Ray(_fps.playerCamera.transform.position, _fps.playerCamera.transform.forward);
                    if (Physics.Raycast(ray, out RaycastHit hit, 4.2f, ~0, QueryTriggerInteraction.Ignore))
                    {
                        WoodCraftPiece aimed = hit.collider.GetComponentInParent<WoodCraftPiece>();
                        if (IsRawOrPendingForStep(aimed, expectedId)) return aimed;
                    }
                }
            }

            // 3. Bois monte sur Tour a bois ou CNC
            if (WoodLatheMachine.Instance != null && IsRawOrPendingForStep(WoodLatheMachine.Instance.MountedBeam, expectedId))
                return WoodLatheMachine.Instance.MountedBeam;
            if (CNCMachine.Instance != null && IsRawOrPendingForStep(CNCMachine.Instance.MountedPiece, expectedId))
                return CNCMachine.Instance.MountedPiece;

            // 4. Bois pose librement sur la Table de Montage pret a etre taille a la main
            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            if (prog != null)
            {
                WoodCraftPiece onBench = prog.GetFirstRawWoodOnWorkbench();
                if (IsRawOrPendingForStep(onBench, expectedId)) return onBench;
            }

            return null;
        }

        private static bool IsRawOrPendingForStep(WoodCraftPiece w, string expectedId)
        {
            if (w == null || w.IsSnapped) return false;
            if (w.Data != null && w.Data.species == WoodSpecies.Verre) return false;
            if (w.isCraftedPiece && !string.IsNullOrEmpty(expectedId) && w.piecePartId == expectedId)
                return false; // Deja conforme pour cette etape!
            return true;
        }

        private void RenderRedGuideOnPiece(WoodCraftPiece wood, bool isFaceContour)
        {
            Bounds localB = GetWoodLocalBounds(wood);
            bool useGreen = _greenFlashTimer > 0f;

            if (isFaceContour)
            {
                Vector3 topCenter = wood.transform.TransformPoint(new Vector3(localB.center.x, localB.max.y, localB.center.z));
                Vector3 n = wood.transform.up;
                float hx = Mathf.Clamp(localB.extents.x * 0.65f, 0.04f, 0.24f);
                float hz = Mathf.Clamp(localB.extents.z * 0.65f, 0.04f, 0.18f);
                Vector3 u = wood.transform.right * hx;
                Vector3 v = wood.transform.forward * hz;
                Vector3 c = topCenter + n * 0.006f;

                _loopPts.Clear();
                _loopPts.Add(c - u - v);
                _loopPts.Add(c + u - v);
                _loopPts.Add(c + u + v);
                _loopPts.Add(c - u + v);

                GuidePlanePoint = topCenter;
                GuidePlaneNormal = n;
            }
            else
            {
                // Ligne de coupe ROUGE VIF placee au trait exact sur l'axe le plus long du morceau de bois
                Vector3 cutNormal = localB.size.x >= localB.size.z ? wood.transform.right : wood.transform.forward;
                Vector3 localCutPt = localB.center + (localB.size.x >= localB.size.z
                    ? new Vector3(localB.extents.x * 0.20f, 0f, 0f)
                    : new Vector3(0f, 0f, localB.extents.z * 0.20f));
                Vector3 worldCutPt = wood.transform.TransformPoint(localCutPt);

                int count = TrueMeshSlicer3D.ComputePlaneObbIntersectionLoop(
                    wood.transform, localB, worldCutPt, cutNormal, _loopPts, 0.0055f);
                if (count < 3)
                {
                    HideAll();
                    return;
                }
                GuidePlanePoint = worldCutPt;
                GuidePlaneNormal = cutNormal;
            }

            GuidedWoodPiece = wood;
            IsRedGuideActive = true;
            PopulateDashes(_loopPts, useGreen);
        }

        private void PopulateDashes(List<Vector3> pts, bool useGreen)
        {
            int idx = 0;
            float step = DashLen + DashGap;
            Material mat = useGreen ? _runtimeGreenMat : _runtimeRedMat;

            for (int e = 0; e < pts.Count && idx < PoolSize; e++)
            {
                Vector3 a = pts[e];
                Vector3 b = pts[(e + 1) % pts.Count];
                Vector3 edge = b - a;
                float len = edge.magnitude;
                if (len < 0.005f) continue;

                Vector3 dir = edge / len;
                Quaternion rot = Quaternion.LookRotation(dir);

                for (float d = 0f; d < len && idx < PoolSize; d += step)
                {
                    float segLen = Mathf.Min(DashLen, len - d);
                    if (segLen < 0.008f) break;
                    Vector3 mid = a + dir * (d + segLen * 0.5f);

                    GameObject seg = _dashPool[idx];
                    seg.SetActive(true);
                    seg.transform.SetPositionAndRotation(mid, rot);
                    seg.transform.localScale = new Vector3(DashThick, DashThick, segLen);
                    _dashRends[idx].sharedMaterial = mat;
                    idx++;
                }
            }

            ActiveRedDashCount = idx;
            for (int i = idx; i < PoolSize; i++)
                if (_dashPool[i] != null && _dashPool[i].activeSelf)
                    _dashPool[i].SetActive(false);
        }

        private void ApplyDashColors(bool green)
        {
            Material mat = green ? _runtimeGreenMat : _runtimeRedMat;
            for (int i = 0; i < ActiveRedDashCount && i < PoolSize; i++)
                if (_dashRends[i] != null) _dashRends[i].sharedMaterial = mat;
        }

        private void HideAll()
        {
            IsRedGuideActive = false;
            GuidedWoodPiece = null;
            ActiveRedDashCount = 0;
            for (int i = 0; i < PoolSize; i++)
                if (_dashPool[i] != null && _dashPool[i].activeSelf)
                    _dashPool[i].SetActive(false);
        }

        private static Bounds GetWoodLocalBounds(WoodCraftPiece wood)
        {
            BoxCollider bc = wood.GetComponent<BoxCollider>();
            if (bc != null) return new Bounds(bc.center, bc.size);
            MeshFilter mf = wood.GetComponentInChildren<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) return mf.sharedMesh.bounds;
            return new Bounds(Vector3.zero, new Vector3(0.4f, 0.08f, 0.14f));
        }
    }
}

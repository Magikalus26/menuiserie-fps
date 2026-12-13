using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Trait de coupe visuel en pointilles en temps reel (WoodCutPreviewLine) :
    /// - Affiche une ligne en pointilles lumineuse bien nette (alternance blanc/orange ou vert quand alignee
    ///   avec le repere du plan pose sur le pupitre) DIRECTEMENT collee sur les faces du bois avant la coupe!
    /// - Fonctionne sur :
    ///   1) Les machines a scier (Scie sur table, Scie a onglet, Scie a ruban) des que le bois s'approche.
    ///   2) Les outils a main (Scie egoine = ligne de coupe complete autour du bois ; Rabot & Ciseau = contour
    ///      en pointilles de la zone qui sera retiree/chanfreinee).
    /// - Optimisation 60 FPS iPhone 16e : pool pre-alloue de 36 segments de pointilles (ZERO allocation par frame!).
    /// </summary>
    public class WoodCutPreviewLine : MonoBehaviour
    {
        public static WoodCutPreviewLine Instance { get; private set; }

        private const int DashPoolSize = 36;
        private const float MachinePreviewRadius = 1.85f;
        private const float DashLength = 0.036f;
        private const float DashGap = 0.022f;
        private const float DashThickness = 0.0085f;

        public bool HasActivePreview { get; private set; }
        public bool IsAlignedWithBlueprint { get; private set; }
        public WoodCraftPiece TargetWood { get; private set; }
        public Vector3 PreviewPlanePoint { get; private set; }
        public Vector3 PreviewPlaneNormal { get; private set; }
        public int ActiveDashCount { get; private set; }

        private readonly GameObject[] _dashPool = new GameObject[DashPoolSize];
        private readonly Renderer[] _dashRenderers = new Renderer[DashPoolSize];
        private readonly List<Vector3> _loopPts = new List<Vector3>(12);

        private Material _matWhite;
        private Material _matOrange;
        private Material _matGreen;
        private FPSInteractionController _fps;

        private void Awake()
        {
            Instance = this;
            CreateMaterials();
            CreateDashPool();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void CreateMaterials()
        {
            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance ?? FindAnyObjectByType<ProgressiveFurnitureBuilder>();
            if (prog != null && prog.dashWhiteMaterial != null && prog.dashGreenMaterial != null)
            {
                _matWhite = prog.dashWhiteMaterial;
                _matGreen = prog.dashGreenMaterial;
                _matOrange = new Material(_matWhite) { name = "Mat_CutDash_Orange", enableInstancing = true };
                _matOrange.SetColor("_BaseColor", new Color(1.0f, 0.48f, 0.08f, 0.96f));
                return;
            }

            Shader sh = Shader.Find("MenuiserieFPS/BlueprintHaloMobile")
                     ?? Shader.Find("Universal Render Pipeline/Unlit")
                     ?? Shader.Find("Universal Render Pipeline/Lit");

            _matWhite = new Material(sh) { name = "Mat_CutDash_White", enableInstancing = true };
            _matWhite.SetColor("_BaseColor", new Color(1.0f, 1.0f, 1.0f, 0.96f));

            _matOrange = new Material(sh) { name = "Mat_CutDash_Orange", enableInstancing = true };
            _matOrange.SetColor("_BaseColor", new Color(1.0f, 0.48f, 0.08f, 0.96f));

            _matGreen = new Material(sh) { name = "Mat_CutDash_Green", enableInstancing = true };
            _matGreen.SetColor("_BaseColor", new Color(0.18f, 1.0f, 0.46f, 0.96f));
        }

        private void CreateDashPool()
        {
            GameObject poolRoot = new GameObject("WoodCutPreview_DashPool");
            poolRoot.transform.SetParent(transform, false);

            for (int i = 0; i < DashPoolSize; i++)
            {
                GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                seg.name = $"CutDash_{i}";
                Destroy(seg.GetComponent<Collider>());
                seg.transform.SetParent(poolRoot.transform, false);
                Renderer r = seg.GetComponent<Renderer>();
                r.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                r.receiveShadows = false;
                r.sharedMaterial = (i % 2 == 0) ? _matWhite : _matOrange;
                seg.SetActive(false);

                _dashPool[i] = seg;
                _dashRenderers[i] = r;
            }
        }

        private void HideAllDashes()
        {
            HasActivePreview = false;
            IsAlignedWithBlueprint = false;
            TargetWood = null;
            ActiveDashCount = 0;
            for (int i = 0; i < DashPoolSize; i++)
                if (_dashPool[i] != null && _dashPool[i].activeSelf)
                    _dashPool[i].SetActive(false);
        }

        private void LateUpdate()
        {
            if (_fps == null) _fps = FindAnyObjectByType<FPSInteractionController>();
            if (_fps == null || !_fps.GameplayEnabled)
            {
                HideAllDashes();
                return;
            }

            // CAS 1 : Le joueur tient un morceau de bois en main et s'approche d'une machine (Scie table / Onglet / Ruban / Raboteuse / Tour / CNC)
            WoodCraftPiece heldWood = _fps.HeldObject != null ? _fps.HeldObject.GetComponent<WoodCraftPiece>() : null;
            if (heldWood != null && !heldWood.IsSnapped && (heldWood.Data == null || heldWood.Data.species != WoodSpecies.Verre))
            {
                if (TryComputeMachineBladePlane(heldWood, out Vector3 bladePt, out Vector3 bladeNrm))
                {
                    RenderPlaneSliceDashes(heldWood, bladePt, bladeNrm);
                    return;
                }
                if (TryRenderShapingMachineContour(heldWood))
                {
                    return;
                }
            }

            // CAS 2 : Le joueur tient un outil a main (Scie a main, Rabot, Ciseau) et vise un morceau de bois
            if (_fps.EquippedTool != null && _fps.playerCamera != null)
            {
                WorkshopToolType tt = _fps.EquippedTool.toolType;
                if (tt == WorkshopToolType.ScieAMain || tt == WorkshopToolType.RabotBois || tt == WorkshopToolType.CiseauBois)
                {
                    Ray ray = new Ray(_fps.playerCamera.transform.position, _fps.playerCamera.transform.forward);
                    if (Physics.Raycast(ray, out RaycastHit hit, 4.0f, ~0, QueryTriggerInteraction.Ignore))
                    {
                        WoodCraftPiece w = hit.collider.GetComponentInParent<WoodCraftPiece>();
                        if (w != null && !w.IsSnapped && (w.Data == null || w.Data.species != WoodSpecies.Verre))
                        {
                            if (tt == WorkshopToolType.ScieAMain)
                            {
                                // Plan de coupe perpendiculaire a l'axe long du bois (ou oriente selon la camera), passant exactement par hit.point!
                                Vector3 cutNormal = ComputeBestHandSawNormal(w, _fps.playerCamera.transform);
                                RenderPlaneSliceDashes(w, hit.point, cutNormal);
                                return;
                            }
                            else
                            {
                                // Rabot ou Ciseau : contour en pointilles sur la face visee autour de hit.point!
                                float patchSize = tt == WorkshopToolType.RabotBois ? 0.14f : 0.085f;
                                RenderFaceContourDashes(w, hit.point, hit.normal, patchSize);
                                return;
                            }
                        }
                    }
                }
            }

            HideAllDashes();
        }

        /// <summary>
        /// Permet aux tests automatises / interactions de forcer une mise a jour immediate du trait de coupe en pointilles.
        /// </summary>
        public void ForcePreviewPlaneOnWood(WoodCraftPiece wood, Vector3 worldPlanePoint, Vector3 worldPlaneNormal)
        {
            if (wood == null) { HideAllDashes(); return; }
            RenderPlaneSliceDashes(wood, worldPlanePoint, worldPlaneNormal);
        }

        public void ForceFaceContourOnWood(WoodCraftPiece wood, Vector3 hitPt, Vector3 hitNrm, float halfSize)
        {
            if (wood == null) { HideAllDashes(); return; }
            RenderFaceContourDashes(wood, hitPt, hitNrm, halfSize);
        }

        private bool TryRenderShapingMachineContour(WoodCraftPiece wood)
        {
            Vector3 wPos = wood.transform.position;
            Bounds lb = GetWoodLocalBounds(wood);
            Vector3 centerWorld = wood.transform.TransformPoint(lb.center);

            // 1. Degauchisseuse-Raboteuse : trait horizontal en pointilles sur le dessus a retirer
            PlanerMachine planer = PlanerMachine.Instance;
            if (planer != null && planer.gameObject.activeInHierarchy &&
                Vector3.Distance(wPos, planer.transform.position + Vector3.up * 0.90f) < MachinePreviewRadius)
            {
                Vector3 shavePt = wood.transform.TransformPoint(new Vector3(lb.center.x, lb.max.y - Mathf.Min(0.015f, lb.size.y * 0.18f), lb.center.z));
                RenderPlaneSliceDashes(wood, shavePt, wood.transform.up);
                return true;
            }

            // 2. Tour a bois : contour circulaire/octogonal en pointilles autour de la zone a arrondir
            WoodLatheMachine lathe = WoodLatheMachine.Instance;
            if (lathe != null && lathe.gameObject.activeInHierarchy &&
                Vector3.Distance(wPos, lathe.transform.position + Vector3.up * 1.0f) < MachinePreviewRadius)
            {
                RenderLatheRingContour(wood, lb);
                return true;
            }

            // 3. Fraiseuse CNC : contour en pointilles sur la face superieure ou la fraise va usiner
            CNCMachine cnc = CNCMachine.Instance;
            if (cnc != null && cnc.gameObject.activeInHierarchy &&
                Vector3.Distance(wPos, cnc.transform.position + Vector3.up * 0.90f) < MachinePreviewRadius)
            {
                Vector3 topCenter = wood.transform.TransformPoint(new Vector3(lb.center.x, lb.max.y, lb.center.z));
                float patch = Mathf.Clamp(Mathf.Min(lb.size.x, lb.size.z) * 0.35f, 0.045f, 0.18f);
                RenderFaceContourDashes(wood, topCenter, wood.transform.up, patch);
                return true;
            }

            return false;
        }

        private void RenderLatheRingContour(WoodCraftPiece wood, Bounds lb)
        {
            float r = Mathf.Max(0.025f, Mathf.Min(lb.size.y, lb.size.z) * 0.48f) + 0.005f;
            _loopPts.Clear();
            const int sides = 10;
            for (int i = 0; i < sides; i++)
            {
                float a = (i / (float)sides) * Mathf.PI * 2f;
                Vector3 localP = lb.center + new Vector3(0f, Mathf.Cos(a) * r, Mathf.Sin(a) * r);
                _loopPts.Add(wood.transform.TransformPoint(localP));
            }

            bool blueprintAligned = BlueprintGuidanceSystem.Instance != null && BlueprintGuidanceSystem.Instance.HasActiveBlueprint;
            HasActivePreview = true;
            IsAlignedWithBlueprint = blueprintAligned;
            TargetWood = wood;
            PreviewPlanePoint = wood.transform.TransformPoint(lb.center);
            PreviewPlaneNormal = wood.transform.right;
            PopulateDashesAlongClosedLoop(_loopPts, blueprintAligned);
        }

        private bool TryComputeMachineBladePlane(WoodCraftPiece wood, out Vector3 planePt, out Vector3 planeNrm)
        {
            planePt = Vector3.zero;
            planeNrm = Vector3.right;
            Vector3 wPos = wood.transform.position;
            float bestDist = MachinePreviewRadius;
            bool found = false;

            // 1. Scie sur table
            TableSawMachine saw = TableSawMachine.Instance;
            if (saw != null && saw.gameObject.activeInHierarchy)
            {
                Vector3 bp = saw.sawBlade != null ? saw.sawBlade.position : saw.transform.position + Vector3.up * 0.90f;
                float d = Vector3.Distance(wPos, bp);
                if (d < bestDist)
                {
                    bestDist = d;
                    float ang = WoodCuttingSettings.Instance != null ? WoodCuttingSettings.Instance.freeCutAngleDegrees : 0f;
                    planePt = bp;
                    planeNrm = Quaternion.AngleAxis(ang, saw.transform.up) * saw.transform.right;
                    found = true;
                }
            }

            // 2. Scie a onglet (angle 45 / 30 / 90 deg)
            MiterSawMachine miter = MiterSawMachine.Instance;
            if (miter != null && miter.gameObject.activeInHierarchy)
            {
                Vector3 bp = miter.sawBlade != null ? miter.sawBlade.position : miter.transform.position + Vector3.up * 0.92f;
                float d = Vector3.Distance(wPos, bp);
                if (d < bestDist)
                {
                    bestDist = d;
                    float ang = miter.CutMode == MiterCutMode.Onglet45 ? 45f : (miter.CutMode == MiterCutMode.Biseau30 ? 30f : 0f);
                    planePt = bp;
                    planeNrm = Quaternion.AngleAxis(ang, miter.transform.up) * miter.transform.right;
                    found = true;
                }
            }

            // 3. Scie a ruban
            BandSawMachine band = BandSawMachine.Instance;
            if (band != null && band.gameObject.activeInHierarchy)
            {
                Vector3 bp = band.bladeVisual != null ? band.bladeVisual.position : band.transform.position + Vector3.up * 0.96f;
                float d = Vector3.Distance(wPos, bp);
                if (d < bestDist)
                {
                    bestDist = d;
                    planePt = bp;
                    planeNrm = band.transform.right;
                    found = true;
                }
            }

            return found;
        }

        private static Vector3 ComputeBestHandSawNormal(WoodCraftPiece wood, Transform camT)
        {
            BoxCollider bc = wood.GetComponent<BoxCollider>();
            Vector3 sz = bc != null ? Vector3.Scale(bc.size, wood.transform.lossyScale) : new Vector3(1f, 0.05f, 0.15f);
            // Choisit l'axe principal le plus aligne avec la direction droite de la camera (ou l'axe long du bois)
            Vector3 axisX = wood.transform.right;
            Vector3 axisZ = wood.transform.forward;
            float dotX = Mathf.Abs(Vector3.Dot(camT.right, axisX));
            float dotZ = Mathf.Abs(Vector3.Dot(camT.right, axisZ));
            if (sz.x > sz.z * 1.4f && dotX > 0.35f) return axisX;
            if (sz.z > sz.x * 1.4f && dotZ > 0.35f) return axisZ;
            return dotX >= dotZ ? axisX : axisZ;
        }

        private void RenderPlaneSliceDashes(WoodCraftPiece wood, Vector3 worldPt, Vector3 worldNrm)
        {
            Bounds localB = GetWoodLocalBounds(wood);
            int loopCount = TrueMeshSlicer3D.ComputePlaneObbIntersectionLoop(
                wood.transform, localB, worldPt, worldNrm, _loopPts, 0.003f);

            // Si la lame ne traverse pas encore le bois (bois encore un peu decale), projette sur le centre du bois pour guider le placement!
            if (loopCount < 3)
            {
                Vector3 centerWorld = wood.transform.TransformPoint(localB.center);
                loopCount = TrueMeshSlicer3D.ComputePlaneObbIntersectionLoop(
                    wood.transform, localB, centerWorld, worldNrm, _loopPts, 0.003f);
                worldPt = centerWorld;
            }

            if (loopCount < 3)
            {
                HideAllDashes();
                return;
            }

            // Detecte si la ligne de coupe est alignee avec le repere vert du plan actif sur le pupitre!
            bool blueprintAligned = IsNearBlueprintTargetCut(wood, worldPt);

            HasActivePreview = true;
            IsAlignedWithBlueprint = blueprintAligned;
            TargetWood = wood;
            PreviewPlanePoint = worldPt;
            PreviewPlaneNormal = worldNrm.normalized;

            PopulateDashesAlongClosedLoop(_loopPts, blueprintAligned);
        }

        private void RenderFaceContourDashes(WoodCraftPiece wood, Vector3 hitPt, Vector3 hitNrm, float halfSize)
        {
            Vector3 n = hitNrm.normalized;
            Vector3 refAxis = Mathf.Abs(n.y) < 0.9f ? Vector3.up : Vector3.right;
            Vector3 u = Vector3.Cross(refAxis, n).normalized * halfSize;
            Vector3 v = Vector3.Cross(n, u).normalized * halfSize;
            Vector3 c = hitPt + n * 0.004f;

            _loopPts.Clear();
            _loopPts.Add(c - u - v);
            _loopPts.Add(c + u - v);
            _loopPts.Add(c + u + v);
            _loopPts.Add(c - u + v);

            bool blueprintAligned = BlueprintGuidanceSystem.Instance != null && BlueprintGuidanceSystem.Instance.HasActiveBlueprint;
            HasActivePreview = true;
            IsAlignedWithBlueprint = blueprintAligned;
            TargetWood = wood;
            PreviewPlanePoint = hitPt;
            PreviewPlaneNormal = n;

            PopulateDashesAlongClosedLoop(_loopPts, blueprintAligned);
        }

        private void PopulateDashesAlongClosedLoop(List<Vector3> pts, bool useGreen)
        {
            int dashIdx = 0;
            float step = DashLength + DashGap;

            for (int e = 0; e < pts.Count && dashIdx < DashPoolSize; e++)
            {
                Vector3 a = pts[e];
                Vector3 b = pts[(e + 1) % pts.Count];
                Vector3 edge = b - a;
                float len = edge.magnitude;
                if (len < 0.005f) continue;

                Vector3 dir = edge / len;
                Quaternion rot = Quaternion.LookRotation(dir);

                for (float d = 0f; d < len && dashIdx < DashPoolSize; d += step)
                {
                    float segLen = Mathf.Min(DashLength, len - d);
                    if (segLen < 0.006f) break;

                    Vector3 mid = a + dir * (d + segLen * 0.5f);
                    GameObject seg = _dashPool[dashIdx];
                    seg.SetActive(true);
                    seg.transform.SetPositionAndRotation(mid, rot);
                    seg.transform.localScale = new Vector3(DashThickness, DashThickness, segLen);
                    _dashRenderers[dashIdx].sharedMaterial = useGreen
                        ? (dashIdx % 2 == 0 ? _matGreen : _matWhite)
                        : (dashIdx % 2 == 0 ? _matWhite : _matOrange);
                    dashIdx++;
                }
            }

            ActiveDashCount = dashIdx;
            for (int i = dashIdx; i < DashPoolSize; i++)
                if (_dashPool[i].activeSelf) _dashPool[i].SetActive(false);
        }

        private static bool IsNearBlueprintTargetCut(WoodCraftPiece wood, Vector3 worldPlanePt)
        {
            bool hasPlan = (PupitreBlueprintSlot.Instance != null && PupitreBlueprintSlot.Instance.HasMountedPlan)
                        || (BlueprintGuidanceSystem.Instance != null && BlueprintGuidanceSystem.Instance.HasActiveBlueprint);
            if (!hasPlan) return false;

            WoodCarvingGuideOverlay ov = wood.GetComponent<WoodCarvingGuideOverlay>();
            if (ov == null || !ov.IsGuideVisible) return false;

            Bounds b = GetWoodLocalBounds(wood);
            Vector3 localPt = wood.transform.InverseTransformPoint(worldPlanePt);
            float u = Mathf.InverseLerp(b.min.x, b.max.x, localPt.x);
            // Aligne si dans la fenetre du trait de coupe cible (autour de 0.42..0.74)
            return u >= 0.42f && u <= 0.74f;
        }

        private static Bounds GetWoodLocalBounds(WoodCraftPiece wood)
        {
            BoxCollider bc = wood.GetComponent<BoxCollider>();
            if (bc != null) return new Bounds(bc.center, bc.size);
            MeshFilter mf = wood.GetComponentInChildren<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) return mf.sharedMesh.bounds;
            return new Bounds(Vector3.zero, new Vector3(0.8f, 0.04f, 0.16f));
        }
    }
}

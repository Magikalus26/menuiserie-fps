using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Transfert du trace rouge directement a plat sur la surface de la planche (facon Made by Hand) :
    /// - Mode Guide (plan pose sur Atelier_Pupitre_Plan) : imprime automatiquement sur tout bois brut
    ///   pose sur l'etabli ou une machine les lignes en pointilles ROUGE VIF parfaitement alignees avec
    ///   les bords de la planche + une petite etiquette diegetique (ex. "Pied arriere — Chene").
    /// - Mode Libre (aucun plan) : le joueur peut tracer librement son propre trait rouge au crayon
    ///   de menuisier ou outil choisi directement sur la planche.
    /// - Progression de coupe en direct : les tirets parcourus par la lame/outil passent au VERT vif!
    /// - Optimisation 60 FPS iPhone 16e : pool pre-alloue de 24 tirets GPU-instanced, ZERO GC par frame.
    /// </summary>
    public class BlueprintWoodTracer : MonoBehaviour
    {
        public static BlueprintWoodTracer Instance { get; private set; }

        [Header("Materiaux Serialises WebGL-Safe")]
        public Material redStencilMaterial;
        public Material greenTracedMaterial;

        private const int PoolSize = 24;
        private const float DashLength = 0.028f;
        private const float DashGap = 0.014f;
        private const float DashWidth = 0.016f;
        private const float DashHeight = 0.008f;

        public bool HasActiveTrace { get; private set; }
        public bool IsFreeCustomTrace { get; private set; }
        public WoodCraftPiece TracedWood { get; private set; }
        public Vector3 TraceStartWorld { get; private set; }
        public Vector3 TraceEndWorld { get; private set; }
        public Vector3 TracePlanePoint { get; private set; }
        public Vector3 TracePlaneNormal { get; private set; }
        public string TraceLabelText { get; private set; } = "";
        public int ActiveDashCount { get; private set; }
        public float CutProgress01 { get; private set; }

        private readonly GameObject[] _dashPool = new GameObject[PoolSize];
        private readonly Renderer[] _dashRends = new Renderer[PoolSize];
        private GameObject _stencilLabelGo;
        private TextMesh _stencilLabelMesh;

        private Material _runtimeRedMat;
        private Material _runtimeGreenMat;
        private WoodCraftPiece _freeCustomWood;
        private Vector3 _freeCustomLocalPt;
        private Vector3 _freeCustomLocalNormal = Vector3.right;
        private bool _traceOnTrack = true;

        private void Awake()
        {
            Instance = this;
            EnsureMaterials();
            BuildStencilPool();
            HideTrace();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        private void EnsureMaterials()
        {
            if (redStencilMaterial != null)
            {
                _runtimeRedMat = redStencilMaterial;
            }
            else
            {
                Shader sh = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
                _runtimeRedMat = new Material(sh) { name = "Mat_WoodStencil_Red", enableInstancing = true };
                _runtimeRedMat.SetColor("_BaseColor", new Color(1.00f, 0.08f, 0.08f, 0.98f));
            }

            if (greenTracedMaterial != null)
            {
                _runtimeGreenMat = greenTracedMaterial;
            }
            else
            {
                ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance ?? FindAnyObjectByType<ProgressiveFurnitureBuilder>();
                if (prog != null && prog.dashGreenMaterial != null)
                    _runtimeGreenMat = prog.dashGreenMaterial;
                else
                {
                    _runtimeGreenMat = new Material(_runtimeRedMat) { name = "Mat_WoodStencil_Green", enableInstancing = true };
                    _runtimeGreenMat.SetColor("_BaseColor", new Color(0.14f, 1.00f, 0.38f, 0.98f));
                }
            }
        }

        private void BuildStencilPool()
        {
            GameObject root = new GameObject("BlueprintWoodTracer_StencilPool");
            root.transform.SetParent(transform, false);
            for (int i = 0; i < PoolSize; i++)
            {
                GameObject seg = GameObject.CreatePrimitive(PrimitiveType.Cube);
                seg.name = $"StencilDash_{i}";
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

            // Petite etiquette diegetique imprimee a plat directement sur la planche
            _stencilLabelGo = new GameObject("WoodStencil_Label");
            _stencilLabelGo.transform.SetParent(root.transform, false);
            _stencilLabelMesh = _stencilLabelGo.AddComponent<TextMesh>();
            _stencilLabelMesh.fontSize = 36;
            _stencilLabelMesh.characterSize = 0.0046f;
            _stencilLabelMesh.anchor = TextAnchor.MiddleCenter;
            _stencilLabelMesh.alignment = TextAlignment.Center;
            _stencilLabelMesh.fontStyle = FontStyle.Bold;
            _stencilLabelMesh.color = new Color(0.96f, 0.14f, 0.12f, 1f);
            _stencilLabelGo.SetActive(false);
        }

        /// <summary>
        /// Transfere immediatement le gabarit de l'etape active sur une planche/piece posee sur l'etabli ou une machine.
        /// </summary>
        public bool TransferTraceOntoWood(WoodCraftPiece wood)
        {
            if (wood == null || wood.IsSnapped) { HideTrace(); return false; }
            if (wood.Data != null && wood.Data.species == WoodSpecies.Verre) { HideTrace(); return false; }

            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            if (prog != null && prog.IsGuidedActive && prog.CurrentStepRequirement.HasValue)
            {
                FurniturePartRequirement step = prog.CurrentStepRequirement.Value;
                string spName = WoodData.GetDisplayName(step.RequiredSpecies);
                string label = $"{step.Label} — {spName}";
                IsFreeCustomTrace = false;
                _freeCustomWood = null;
                CutProgress01 = 0f;
                _traceOnTrack = true;

                // Projette le gabarit multi-axes coherent (X, Y, Z) et aligne exactement le traceur sur le prochain axe!
                if (UnifiedWoodworkingPipeline.ProjectActiveStepOntoWood(wood))
                    return true;

                RenderFlatStencilOnWood(wood, localOffsetRatio: 0.18f, customLocalNormal: null, label);
                return true;
            }

            // Mode Libre : aucun voxel surligne d'office, la coupe libre reste 100 % libre sur tous les axes!
            VoxelWoodBlock freeVwb = wood.GetComponent<VoxelWoodBlock>();
            if (freeVwb != null) freeVwb.ClearTargetBlueprintMask();
            return TraceFreeCutLine(wood, wood.transform.position, wood.transform.right);
        }

        /// <summary>
        /// Aligne exactement les pointilles rouge->vert sur le plan de coupe actif (X, Z ou Y) de VoxelWoodBlock!
        /// </summary>
        public void SyncToExactCutPlane(WoodCraftPiece wood, Vector3 worldPlanePt, Vector3 worldPlaneNrm, string label)
        {
            if (wood == null) return;
            IsFreeCustomTrace = false;
            _freeCustomWood = null;
            CutProgress01 = 0f;
            _traceOnTrack = true;
            Vector3 localPt = wood.transform.InverseTransformPoint(worldPlanePt);
            Vector3 localNrm = wood.transform.InverseTransformDirection(worldPlaneNrm).normalized;
            if (localNrm.sqrMagnitude < 0.01f) localNrm = Vector3.right;
            RenderFlatStencilOnWood(wood, 0f, localNrm, label, localPt);
        }

        /// <summary>
        /// Mode Libre (sans plan) : trace librement une ligne en pointilles rouges avec le crayon ou l'outil choisi.
        /// </summary>
        public bool TraceFreeCutLine(WoodCraftPiece wood, Vector3 worldHitPoint, Vector3 worldCutNormal)
        {
            if (wood == null || wood.IsSnapped) return false;
            if (wood.Data != null && wood.Data.species == WoodSpecies.Verre) return false;

            IsFreeCustomTrace = true;
            _freeCustomWood = wood;
            _freeCustomLocalPt = wood.transform.InverseTransformPoint(worldHitPoint);
            _freeCustomLocalNormal = wood.transform.InverseTransformDirection(worldCutNormal).normalized;
            if (_freeCustomLocalNormal.sqrMagnitude < 0.01f) _freeCustomLocalNormal = Vector3.right;
            CutProgress01 = 0f;
            _traceOnTrack = true;

            string spName = wood.Data != null ? WoodData.GetDisplayName(wood.Data.species) : "Bois";
            RenderFlatStencilOnWood(wood, 0f, _freeCustomLocalNormal, $"Coupe Libre — {spName}", _freeCustomLocalPt);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, worldHitPoint, 0.5f);
            return true;
        }

        /// <summary>
        /// Met a jour la progression visuelle de la coupe (les tirets deja scies passent au VERT vif!).
        /// </summary>
        public void SetCutProgress(float progress01, bool onTrack)
        {
            CutProgress01 = Mathf.Clamp01(progress01);
            _traceOnTrack = onTrack;
            int greenCount = Mathf.RoundToInt(CutProgress01 * ActiveDashCount);
            for (int i = 0; i < ActiveDashCount && i < PoolSize; i++)
            {
                if (_dashRends[i] != null)
                    _dashRends[i].sharedMaterial = (i < greenCount && onTrack) ? _runtimeGreenMat : _runtimeRedMat;
            }
            if (_stencilLabelMesh != null)
                _stencilLabelMesh.color = (CutProgress01 > 0.05f && onTrack)
                    ? new Color(0.14f, 0.88f, 0.34f, 1f)
                    : new Color(0.96f, 0.14f, 0.12f, 1f);
        }

        public void HideTrace()
        {
            HasActiveTrace = false;
            TracedWood = null;
            ActiveDashCount = 0;
            CutProgress01 = 0f;
            TraceLabelText = "";
            for (int i = 0; i < PoolSize; i++)
                if (_dashPool[i] != null && _dashPool[i].activeSelf)
                    _dashPool[i].SetActive(false);
            if (_stencilLabelGo != null && _stencilLabelGo.activeSelf)
                _stencilLabelGo.SetActive(false);
        }

        private void LateUpdate()
        {
            // Pendant le zoom machine (WorkstationCameraFocus), garde le trace exactement synchronise sur la planche travaillee
            if (WorkstationCameraFocus.Instance != null && WorkstationCameraFocus.Instance.IsFocused && TracedWood != null)
            {
                RefreshCurrentStencilTransform();
                return;
            }

            // En Mode Guide, transfere automatiquement le trace rouge sur la planche posee sur l'etabli ou montee sur une machine!
            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            if (prog != null && prog.IsGuidedActive && prog.CurrentState == ProgressiveStepState.AwaitingPiece && prog.CurrentStepRequirement.HasValue)
            {
                FurniturePartRequirement step = prog.CurrentStepRequirement.Value;
                if (step.Category != CraftPartCategory.PlaqueDeVerre)
                {
                    WoodCraftPiece candidate = FindBestStationWood(prog);
                    if (candidate != null)
                    {
                        string spName = WoodData.GetDisplayName(step.RequiredSpecies);
                        IsFreeCustomTrace = false;

                        VoxelWoodBlock candVwb = candidate.GetComponent<VoxelWoodBlock>();
                        if (candVwb != null && candVwb.HasMultiPieceLayout && candVwb.TryGetNextExcessCutPlane(out Vector3 wPt, out Vector3 wNrm, out _))
                        {
                            int gCnt = candVwb.RemainingPlannedPieceCount;
                            string label = gCnt >= 2
                                ? $"{gCnt} pieces vertes — {spName}"
                                : $"{step.Label} — {spName}";
                            Vector3 lPt = candidate.transform.InverseTransformPoint(wPt);
                            Vector3 lNrm = candidate.transform.InverseTransformDirection(wNrm).normalized;
                            if (lNrm.sqrMagnitude < 0.01f) lNrm = Vector3.right;
                            RenderFlatStencilOnWood(candidate, 0f, lNrm, label, lPt);
                        }
                        else
                        {
                            string label = $"{step.Label} — {spName}";
                            RenderFlatStencilOnWood(candidate, 0.18f, null, label);
                        }
                        return;
                    }
                }
            }
            else if (IsFreeCustomTrace && _freeCustomWood != null && !_freeCustomWood.IsSnapped)
            {
                string spName = _freeCustomWood.Data != null ? WoodData.GetDisplayName(_freeCustomWood.Data.species) : "Bois";
                RenderFlatStencilOnWood(_freeCustomWood, 0f, _freeCustomLocalNormal, $"Coupe Libre — {spName}", _freeCustomLocalPt);
                return;
            }

            if (HasActiveTrace) HideTrace();
        }

        private WoodCraftPiece FindBestStationWood(ProgressiveFurnitureBuilder prog)
        {
            string expectedId = prog.GetExpectedPartIdForCurrentStep();

            // Priorite 1 : Etabli dedie au faconnage manuel (Atelier_Etabli_Faconnage_Manuel)!
            if (ManualCraftingBench.Instance != null)
            {
                WoodCraftPiece onManualBench = ManualCraftingBench.Instance.GetActiveWoodOnBench();
                if (IsUntracedOrRaw(onManualBench, expectedId)) return onManualBench;
            }

            if (WoodLatheMachine.Instance != null && IsUntracedOrRaw(WoodLatheMachine.Instance.MountedBeam, expectedId))
                return WoodLatheMachine.Instance.MountedBeam;
            if (CNCMachine.Instance != null && IsUntracedOrRaw(CNCMachine.Instance.MountedPiece, expectedId))
                return CNCMachine.Instance.MountedPiece;

            WoodCraftPiece onBench = prog.GetFirstRawWoodOnWorkbench();
            if (IsUntracedOrRaw(onBench, expectedId)) return onBench;

            // Detecte aussi une planche brute posee pres de la Scie sur table / Scie a ruban
            Vector3 sawRef = TableSawMachine.Instance != null ? TableSawMachine.Instance.transform.position : Vector3.zero;
            Vector3 benchRef = prog.tabletopAnchor != null ? prog.tabletopAnchor.position : prog.transform.position;
            float bestDist = 1.65f;
            WoodCraftPiece best = null;
            for (int i = 0; i < WoodCraftPiece.ActivePieces.Count; i++)
            {
                WoodCraftPiece w = WoodCraftPiece.ActivePieces[i];
                if (!IsUntracedOrRaw(w, expectedId) || w.transform.parent != null) continue;
                float dBench = Vector3.Distance(w.transform.position, benchRef);
                float dSaw = TableSawMachine.Instance != null ? Vector3.Distance(w.transform.position, sawRef + Vector3.up * 0.90f) : 99f;
                float d = Mathf.Min(dBench, dSaw);
                if (d < bestDist) { bestDist = d; best = w; }
            }
            return best;
        }

        private static bool IsUntracedOrRaw(WoodCraftPiece w, string expectedId)
        {
            if (w == null || w.IsSnapped) return false;
            if (w.Data != null && w.Data.species == WoodSpecies.Verre) return false;
            if (w.isCraftedPiece && !string.IsNullOrEmpty(expectedId) && w.piecePartId == expectedId) return false;
            return true;
        }

        private void RefreshCurrentStencilTransform()
        {
            if (TracedWood == null) return;
            if (IsFreeCustomTrace)
            {
                RenderFlatStencilOnWood(TracedWood, 0f, _freeCustomLocalNormal, TraceLabelText, _freeCustomLocalPt);
            }
            else
            {
                RenderFlatStencilOnWood(TracedWood, 0.18f, null, TraceLabelText);
            }
            SetCutProgress(CutProgress01, _traceOnTrack);
        }

        private void RenderFlatStencilOnWood(
            WoodCraftPiece wood, float localOffsetRatio, Vector3? customLocalNormal, string labelText, Vector3? customLocalPt = null)
        {
            Bounds b = GetWoodLocalBounds(wood);
            bool cutAcrossX = b.size.x >= b.size.z;
            if (customLocalNormal.HasValue)
                cutAcrossX = Mathf.Abs(customLocalNormal.Value.x) >= Mathf.Abs(customLocalNormal.Value.z);

            float topY = b.max.y + 0.0045f;
            Vector3 localStart, localEnd, localMid, localNrm;

            if (cutAcrossX)
            {
                float xCut = customLocalPt.HasValue
                    ? Mathf.Clamp(customLocalPt.Value.x, b.min.x + 0.03f, b.max.x - 0.03f)
                    : b.center.x + b.extents.x * localOffsetRatio;
                localStart = new Vector3(xCut, topY, b.min.z);
                localEnd   = new Vector3(xCut, topY, b.max.z);
                localMid   = new Vector3(xCut, b.center.y, b.center.z);
                localNrm   = Vector3.right;
            }
            else
            {
                float zCut = customLocalPt.HasValue
                    ? Mathf.Clamp(customLocalPt.Value.z, b.min.z + 0.03f, b.max.z - 0.03f)
                    : b.center.z + b.extents.z * localOffsetRatio;
                localStart = new Vector3(b.min.x, topY, zCut);
                localEnd   = new Vector3(b.max.x, topY, zCut);
                localMid   = new Vector3(b.center.x, b.center.y, zCut);
                localNrm   = Vector3.forward;
            }

            Transform wt = wood.transform;
            Vector3 wStart = wt.TransformPoint(localStart);
            Vector3 wEnd   = wt.TransformPoint(localEnd);
            Vector3 edge   = wEnd - wStart;
            float len      = edge.magnitude;
            if (len < 0.02f) { HideTrace(); return; }

            Vector3 dir = edge / len;
            Quaternion dashRot = Quaternion.LookRotation(dir, wt.up);

            int idx = 0;
            float step = DashLength + DashGap;
            int greenCount = Mathf.RoundToInt(CutProgress01 * Mathf.Max(1, Mathf.CeilToInt(len / step)));

            for (float d = 0f; d < len && idx < PoolSize; d += step)
            {
                float segLen = Mathf.Min(DashLength, len - d);
                if (segLen < 0.008f) break;

                Vector3 mid = wStart + dir * (d + segLen * 0.5f);
                GameObject seg = _dashPool[idx];
                seg.SetActive(true);
                seg.transform.SetPositionAndRotation(mid, dashRot);
                seg.transform.localScale = new Vector3(DashWidth, DashHeight, segLen);
                _dashRends[idx].sharedMaterial = (idx < greenCount && _traceOnTrack) ? _runtimeGreenMat : _runtimeRedMat;
                idx++;
            }

            for (int i = idx; i < PoolSize; i++)
                if (_dashPool[i] != null && _dashPool[i].activeSelf)
                    _dashPool[i].SetActive(false);

            // Etiquette diegetique a plat sur le bois a cote du trait rouge!
            if (_stencilLabelGo != null && _stencilLabelMesh != null)
            {
                _stencilLabelGo.SetActive(true);
                _stencilLabelMesh.text = labelText;
                Vector3 labelOffset = cutAcrossX
                    ? new Vector3(-Mathf.Min(0.14f, b.extents.x * 0.48f), topY + 0.004f, b.center.z)
                    : new Vector3(b.center.x, topY + 0.004f, -Mathf.Min(0.12f, b.extents.z * 0.48f));
                _stencilLabelGo.transform.position = wt.TransformPoint(labelOffset);
                _stencilLabelGo.transform.rotation = wt.rotation * Quaternion.Euler(90f, 0f, 0f);
            }

            TracedWood = wood;
            HasActiveTrace = true;
            ActiveDashCount = idx;
            TraceStartWorld = wStart;
            TraceEndWorld = wEnd;
            TracePlanePoint = wt.TransformPoint(localMid);
            TracePlaneNormal = wt.TransformDirection(localNrm).normalized;
            TraceLabelText = labelText;
        }

        private static Bounds GetWoodLocalBounds(WoodCraftPiece wood)
        {
            BoxCollider bc = wood.GetComponent<BoxCollider>();
            if (bc != null) return new Bounds(bc.center, bc.size);
            MeshFilter mf = wood.GetComponentInChildren<MeshFilter>();
            if (mf != null && mf.sharedMesh != null) return mf.sharedMesh.bounds;
            return new Bounds(Vector3.zero, new Vector3(0.60f, 0.06f, 0.16f));
        }
    }
}

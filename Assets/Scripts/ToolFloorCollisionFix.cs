using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Correction physique stricte des outils qui traversaient le sol de l'atelier (60 FPS iPhone 16e, ZERO GC) :
    /// 1. Sol de l'atelier solide (`Batiment_Atelier_Principal` / `Atelier_Sol`) :
    ///    - Garantit un BoxCollider epais (>= 0,60 m vers le bas, sans modifier la hauteur superieure du sol)
    ///      non-trigger (`isTrigger = false`) sur le layer Default/Ground.
    /// 2. Colliders & Rigidbody de TOUS les outils (`PowerDrillTool`) :
    ///    - Garantit un BoxCollider ajuste aux dimensions reelles (`isTrigger = false`, epaisseur min 0,04 m)
    ///      et un Rigidbody en `CollisionDetectionMode.ContinuousDynamic` (gravite active au lacher).
    /// 3. Filet de securite continu (toutes les 0,25 s, ZERO allocation GC) :
    ///    - Si un outil descend sous `sol.y - 0.10 m` (dans l'atelier ou en exterieur), il est immediatement
    ///      replace nettement au-dessus du sol (`sol.y + extents.y + 0.05 m`) avec velocite nulle.
    /// </summary>
    [DefaultExecutionOrder(-20)]
    public class ToolFloorCollisionFix : MonoBehaviour
    {
        public static ToolFloorCollisionFix Instance { get; private set; }

        [Header("Parametres Securite Sol Atelier")]
        public float minFloorThicknessMeters = 0.60f;
        public float safetyCheckInterval = 0.25f;

        public float WorkshopFloorTopY { get; private set; } = 0.081f;
        public float WorkshopFloorThickness { get; private set; }
        public Bounds WorkshopFloorBounds { get; private set; }
        public bool HasWorkshopFloorBounds { get; private set; }
        public int PreparedToolCount { get; private set; }
        public int FloorSafetyRecoveriesCount { get; private set; }

        private readonly List<PowerDrillTool> _tools = new List<PowerDrillTool>(16);
        private static readonly RaycastHit[] s_safetyHits = new RaycastHit[16];
        private float _checkTimer;

        private void Awake()
        {
            Instance = this;
            EnsureWorkshopFloorSolid();
            EnsureAllToolsPhysicsReady();
        }

        private void Start()
        {
            // Deuxieme passe apres les Awake() des autres managers (ex. ShadowBoard)
            EnsureWorkshopFloorSolid();
            EnsureAllToolsPhysicsReady();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Verifie et epaissit vers le bas le BoxCollider du sol de l'atelier (>= 0,60 m, non-trigger)
        /// sans deplacer la surface superieure du sol.
        /// </summary>
        public void EnsureWorkshopFloorSolid()
        {
            GameObject atelier = GameObject.Find("Batiment_Atelier_Principal");
            BoxCollider floorBox = null;

            if (atelier != null)
            {
                BoxCollider[] boxes = atelier.GetComponentsInChildren<BoxCollider>(true);
                float bestArea = 0f;
                for (int i = 0; i < boxes.Length; i++)
                {
                    BoxCollider b = boxes[i];
                    if (b == null) continue;
                    Bounds wb = b.bounds;
                    // Sol rez-de-chaussee de l'atelier : grande dalle horizontale autour de Y = 0..0.30 m
                    if (wb.max.y >= -0.15f && wb.max.y <= 0.35f && wb.size.x >= 6.0f && wb.size.z >= 5.0f)
                    {
                        float area = wb.size.x * wb.size.z;
                        if (area > bestArea)
                        {
                            bestArea = area;
                            floorBox = b;
                        }
                    }
                }
            }

            if (floorBox == null)
            {
                GameObject solObj = GameObject.Find("Atelier_Sol");
                if (solObj != null) floorBox = solObj.GetComponent<BoxCollider>();
            }

            if (floorBox != null)
            {
                floorBox.isTrigger = false;
                floorBox.enabled = true;

                float scaleY = Mathf.Max(0.01f, Mathf.Abs(floorBox.transform.lossyScale.y));
                float curWorldHeight = Mathf.Abs(floorBox.size.y) * scaleY;
                float topWorldY = floorBox.bounds.max.y;

                if (curWorldHeight < minFloorThicknessMeters)
                {
                    // Epaissit UNIQUEMENT vers le bas en conservant strictement topWorldY intact!
                    float desiredLocalH = minFloorThicknessMeters / scaleY;
                    float localTopY = floorBox.center.y + Mathf.Abs(floorBox.size.y) * 0.5f;
                    floorBox.size = new Vector3(floorBox.size.x, desiredLocalH, floorBox.size.z);
                    floorBox.center = new Vector3(floorBox.center.x, localTopY - desiredLocalH * 0.5f, floorBox.center.z);
                }

                Physics.SyncTransforms();
                Bounds updated = floorBox.bounds;
                WorkshopFloorTopY = topWorldY;
                WorkshopFloorThickness = updated.size.y;
                WorkshopFloorBounds = updated;
                HasWorkshopFloorBounds = true;
                return;
            }

            // Repli : cree une dalle collider epaisse sous le plancher de l'atelier
            GameObject fallback = GameObject.Find("Atelier_Sol_Collider_Securite");
            if (fallback == null)
            {
                fallback = new GameObject("Atelier_Sol_Collider_Securite");
                fallback.layer = 0; // Default
                fallback.transform.position = new Vector3(0f, WorkshopFloorTopY - minFloorThicknessMeters * 0.5f, 0f);
                BoxCollider bc = fallback.AddComponent<BoxCollider>();
                bc.size = new Vector3(14.5f, minFloorThicknessMeters, 10.5f);
                bc.isTrigger = false;
                Physics.SyncTransforms();
                WorkshopFloorThickness = minFloorThicknessMeters;
                WorkshopFloorBounds = bc.bounds;
                HasWorkshopFloorBounds = true;
            }
        }

        /// <summary>
        /// Garantit que TOUS les outils (scie, rabot, ciseau, maillet, colle, visseuse, perceuse, pinceau, crayon)
        /// possedent un BoxCollider ajuste (`isTrigger = false`) et un Rigidbody `ContinuousDynamic`.
        /// </summary>
        public void EnsureAllToolsPhysicsReady()
        {
            _tools.Clear();
            PowerDrillTool[] all = FindObjectsByType<PowerDrillTool>(FindObjectsInactive.Include);
            int prepared = 0;

            for (int i = 0; i < all.Length; i++)
            {
                PowerDrillTool tool = all[i];
                if (tool == null) continue;
                // Ignore les articles en rayon du magasin Brico tant qu'ils ne sont pas des outils d'atelier
                if (tool.GetComponent<BricoMerchandiseItem>() != null) continue;
                _tools.Add(tool);
                PrepareSingleTool(tool);
                prepared++;
            }

            PreparedToolCount = prepared;
        }

        public void RegisterTool(PowerDrillTool tool)
        {
            if (tool == null) return;
            if (!_tools.Contains(tool))
                _tools.Add(tool);
        }

        public static void PrepareSingleTool(PowerDrillTool tool)
        {
            if (tool == null) return;

            // 1. BoxCollider ajuste aux dimensions reelles (isTrigger = false, jamais trop fin!)
            BoxCollider bc = tool.GetComponent<BoxCollider>();
            if (bc == null)
            {
                bc = tool.gameObject.AddComponent<BoxCollider>();
                FitBoxColliderToRenderers(tool.gameObject, bc);
            }
            bc.isTrigger = false;
            Vector3 sz = bc.size;
            bc.size = new Vector3(
                Mathf.Max(0.05f, Mathf.Abs(sz.x)),
                Mathf.Max(0.04f, Mathf.Abs(sz.y)),
                Mathf.Max(0.05f, Mathf.Abs(sz.z)));

            Collider[] allCols = tool.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < allCols.Length; i++)
            {
                if (allCols[i] != null)
                {
                    allCols[i].isTrigger = false;
                    if (!tool.IsEquipped) allCols[i].enabled = true;
                }
            }

            // 2. Rigidbody en ContinuousDynamic (kinematic sur le ratelier/en main, gravite active des qu'il est lache!)
            Rigidbody rb = tool.GetComponent<Rigidbody>();
            if (rb == null)
            {
                rb = tool.gameObject.AddComponent<Rigidbody>();
                rb.mass = 0.85f;
                rb.linearDamping = 0.8f;
                rb.angularDamping = 2.2f;
                rb.interpolation = RigidbodyInterpolation.Interpolate;
                rb.isKinematic = true;
                rb.useGravity = false;
            }
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            tool.RefreshCachedComponents();
        }

        private static void FitBoxColliderToRenderers(GameObject go, BoxCollider bc)
        {
            Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
            bool hasBounds = false;
            Bounds worldB = default;
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null || r is ParticleSystemRenderer) continue;
                if (!hasBounds) { worldB = r.bounds; hasBounds = true; }
                else worldB.Encapsulate(r.bounds);
            }

            if (hasBounds)
            {
                Vector3 ls = go.transform.lossyScale;
                Vector3 inv = new Vector3(
                    Mathf.Abs(ls.x) > 0.001f ? 1f / Mathf.Abs(ls.x) : 1f,
                    Mathf.Abs(ls.y) > 0.001f ? 1f / Mathf.Abs(ls.y) : 1f,
                    Mathf.Abs(ls.z) > 0.001f ? 1f / Mathf.Abs(ls.z) : 1f);
                bc.center = go.transform.InverseTransformPoint(worldB.center);
                bc.size = Vector3.Scale(worldB.size, inv);
            }
            else
            {
                bc.center = Vector3.zero;
                bc.size = new Vector3(0.20f, 0.10f, 0.24f);
            }
        }

        private void Update()
        {
            _checkTimer += Time.unscaledDeltaTime;
            if (_checkTimer < safetyCheckInterval) return;
            _checkTimer = 0f;
            EnforceToolFloorSafetyNow();
        }

        /// <summary>
        /// Filet de securite immediat : si un outil non equipe descend sous `sol.y - 0.10 m`,
        /// le replace proprement juste au-dessus du sol (`sol.y + extents.y + 0.05 m`) avec velocite nulle!
        /// </summary>
        public int EnforceToolFloorSafetyNow()
        {
            if (_tools.Count == 0) EnsureAllToolsPhysicsReady();
            int recovered = 0;

            for (int i = 0; i < _tools.Count; i++)
            {
                PowerDrillTool tool = _tools[i];
                if (tool == null || tool.IsEquipped || !tool.gameObject.activeInHierarchy) continue;
                // Ignore les outils ranges dans un tiroir ou sur un panneau mural
                if (tool.transform.parent != null) continue;
                if (tool.homeShadowSlot != null && tool.homeShadowSlot.DockedObject == tool.gameObject) continue;

                Vector3 pos = tool.transform.position;
                float floorY = ResolveFloorYAt(pos, tool.transform, out bool hasFloor);
                if (!hasFloor) continue;

                float bottomOffset = ComputeToolBottomOffset(tool, out float bottomY);
                if (bottomY < floorY - 0.10f || pos.y < floorY - 0.10f)
                {
                    Vector3 safePos = new Vector3(pos.x, floorY + bottomOffset + 0.05f, pos.z);
                    tool.transform.position = safePos;
                    Rigidbody rb = tool.GetComponent<Rigidbody>();
                    if (rb != null)
                    {
                        if (!rb.isKinematic)
                        {
                            rb.linearVelocity = Vector3.zero;
                            rb.angularVelocity = Vector3.zero;
                        }
                        rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                    }
                    tool.EnsureVisibleAndInteractable();
                    Physics.SyncTransforms();
                    recovered++;
                }
            }

            FloorSafetyRecoveriesCount += recovered;
            return recovered;
        }

        private float ResolveFloorYAt(Vector3 pos, Transform ignoredToolRoot, out bool found)
        {
            // 1. Dans l'emprise de l'atelier : hauteur exacte du sol de l'atelier garantie!
            if (HasWorkshopFloorBounds
                && pos.x >= WorkshopFloorBounds.min.x - 0.5f && pos.x <= WorkshopFloorBounds.max.x + 0.5f
                && pos.z >= WorkshopFloorBounds.min.z - 0.5f && pos.z <= WorkshopFloorBounds.max.z + 0.5f
                && pos.y < WorkshopFloorTopY + 2.5f)
            {
                found = true;
                return WorkshopFloorTopY;
            }

            // 2. A l'exterieur (terrain/route) : Raycast vertical depuis +3 m au-dessus
            Vector3 top = new Vector3(pos.x, Mathf.Max(pos.y + 3.0f, 8.0f), pos.z);
            int hits = Physics.RaycastNonAlloc(top, Vector3.down, s_safetyHits, 30.0f, ~0, QueryTriggerInteraction.Ignore);
            float bestY = float.MinValue;
            found = false;
            for (int i = 0; i < hits; i++)
            {
                RaycastHit h = s_safetyHits[i];
                if (h.collider == null) continue;
                if (h.collider.transform == ignoredToolRoot || h.collider.transform.IsChildOf(ignoredToolRoot)) continue;
                if (h.normal.y < 0.45f) continue;
                if (h.point.y <= pos.y + 2.2f && h.point.y > bestY)
                {
                    bestY = h.point.y;
                    found = true;
                }
            }
            return found ? bestY : WorkshopFloorTopY;
        }

        public static float ComputeToolBottomOffset(PowerDrillTool tool, out float currentBottomY)
        {
            currentBottomY = tool.transform.position.y;
            float offset = 0.05f;

            Collider col = tool.GetComponent<BoxCollider>();
            if (col == null) col = tool.GetComponentInChildren<Collider>(false);
            if (col != null && col.enabled)
            {
                Bounds b = col.bounds;
                currentBottomY = b.min.y;
                offset = Mathf.Max(tool.transform.position.y - b.min.y, b.extents.y);
                return Mathf.Clamp(offset, 0.025f, 0.45f);
            }

            Renderer r = tool.GetComponentInChildren<Renderer>(false);
            if (r != null)
            {
                Bounds b = r.bounds;
                currentBottomY = b.min.y;
                offset = Mathf.Max(tool.transform.position.y - b.min.y, b.extents.y);
                return Mathf.Clamp(offset, 0.025f, 0.45f);
            }

            return offset;
        }
    }
}

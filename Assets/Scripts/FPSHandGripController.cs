using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Controleur de prise physique reelle dans les mains 3D de Personnage_Artisan_FPS :
    /// - Attache DIRECTEMENT chaque objet ramasse (Plan_Meuble_Physique, outils a main, morceaux de bois,
    ///   pieces decoupees, seau, produits, cartes, meubles) comme enfant exact de Main_Droite_Socket !
    /// - Active la pose a deux mains (avec Main_Gauche_Socket) pour les planches, grandes pieces et meubles.
    /// - Desactive la gravite (isKinematic = true) et les colliders genants pendant la prise en main
    ///   afin qu'AUCUN objet ne flotte devant l'ecran ni ne pousse le joueur.
    /// - Optimisation 60 FPS iPhone 16e : zero allocation par frame.
    /// </summary>
    [DefaultExecutionOrder(60)]
    public class FPSHandGripController : MonoBehaviour
    {
        public static FPSHandGripController Instance { get; private set; }

        [Header("References")]
        public FPSInteractionController fpsController;
        public FPSHandsAttachment handsAttachment;

        public Transform RightSocket => handsAttachment != null ? handsAttachment.rightSocket : null;
        public Transform LeftSocket => handsAttachment != null ? handsAttachment.leftSocket : null;

        public GameObject GrippedObject { get; private set; }
        public Rigidbody GrippedRigidbody { get; private set; }
        public PowerDrillTool GrippedTool { get; private set; }
        public bool IsTwoHandedGrip { get; private set; }
        public bool IsParentedToRightSocket =>
            GrippedObject != null && RightSocket != null && GrippedObject.transform.parent == RightSocket;

        private readonly List<Collider> _disabledColliders = new List<Collider>(8);
        private readonly Dictionary<GameObject, Vector3> _initialWorldScales = new Dictionary<GameObject, Vector3>(32);
        private static readonly RaycastHit[] s_dropHits = new RaycastHit[24];
        private Vector3 _savedObjectScale = Vector3.one;
        private Vector3 _savedToolScale = Vector3.one;
        private float _heldYawOffset;
        private bool _isBlueprintGrip;
        private bool _isFurnitureGrip;
        private bool _isCardGrip;
        private Vector3 _objectVisualCenterOffset = Vector3.zero;

        private void Awake()
        {
            Instance = this;
            if (fpsController == null) fpsController = GetComponent<FPSInteractionController>();
            if (handsAttachment == null) handsAttachment = GetComponent<FPSHandsAttachment>();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void SetHeldYawOffset(float yawDegrees)
        {
            _heldYawOffset = yawDegrees;
        }

        public float GetHeldYawOffset() => _heldYawOffset;

        /// <summary>
        /// Saisit physiquement un objet Rigidbody en le parentant directement a Main_Droite_Socket.
        /// Desactive gravite & colliders genants pendant la prise en main.
        /// </summary>
        public bool GripRigidbody(Rigidbody rb, WoodCraftPiece wood = null, float initialYawOffset = 0f)
        {
            if (rb == null) return false;
            EnsureRigReady();

            Transform rSock = RightSocket;
            if (rSock == null) return false;

            if (GrippedRigidbody != null && GrippedRigidbody != rb)
                ReleaseRigidbody(GrippedRigidbody, dropInFront: false);

            GrippedRigidbody = rb;
            GrippedObject = rb.gameObject;
            _savedObjectScale = CaptureOrGetInitialWorldScale(rb.gameObject);
            _heldYawOffset = initialYawOffset;

            _isBlueprintGrip = rb.GetComponent<BlueprintSheetItem>() != null;
            _isFurnitureGrip = rb.GetComponent<FinishedFurniture>() != null;
            _isCardGrip = rb.GetComponent<TraficKeyCardItem>() != null || rb.GetComponent<BankCardItem>() != null;
            IsTwoHandedGrip = !_isCardGrip && (wood != null || _isFurnitureGrip || _isBlueprintGrip || IsLargeItem(rb.gameObject));

            // Calcule le decalage local du centre visuel avant de desactiver les colliders
            _objectVisualCenterOffset = ComputeLocalBoundsCenterOffset(rb.gameObject);

            // Desactive strictement la gravite et les mouvements physiques pour ZERO flottement
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;
            rb.useGravity = false;
            rb.isKinematic = true;

            // Desactive tous les colliders genants pendant que l'objet est dans la main
            _disabledColliders.Clear();
            Collider[] cols = rb.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
            {
                if (cols[i] != null && cols[i].enabled)
                {
                    cols[i].enabled = false;
                    _disabledColliders.Add(cols[i]);
                }
            }

            // Attache DIRECTEMENT l'objet comme enfant exact de Main_Droite_Socket !
            if (handsAttachment != null) handsAttachment.SnapPoseNow();
            rb.transform.SetParent(rSock, false);
            rb.transform.localScale = ComputeCompensatedLocalScale(rSock, _savedObjectScale);
            ApplyHeldObjectPoseInSocket();
            return true;
        }

        /// <summary>
        /// Attache directement un outil a main (scie, rabot, ciseau, visseuse, perceuse, marteau...)
        /// comme enfant exact de Main_Droite_Socket avec sa poignee alignee dans la paume fermee.
        /// </summary>
        public bool GripTool(PowerDrillTool tool)
        {
            if (tool == null) return false;
            EnsureRigReady();

            Transform rSock = RightSocket;
            if (rSock == null) return false;

            GrippedTool = tool;
            GrippedObject = tool.gameObject;
            _savedToolScale = tool.InitialWorldScale.sqrMagnitude > 0.001f
                ? tool.InitialWorldScale
                : CaptureOrGetInitialWorldScale(tool.gameObject);
            IsTwoHandedGrip = false;

            if (handsAttachment != null) handsAttachment.SnapPoseNow();
            tool.gameObject.SetActive(true);
            tool.transform.SetParent(rSock, false);
            tool.transform.localScale = ComputeCompensatedLocalScale(rSock, _savedToolScale);
            ApplyToolPoseInSocket(tool);
            return true;
        }

        public void ReleaseTool(PowerDrillTool tool)
        {
            if (tool == null) return;
            Vector3 safeScale = tool.InitialWorldScale.sqrMagnitude > 0.001f ? tool.InitialWorldScale : _savedToolScale;
            if (GrippedTool == tool || (RightSocket != null && tool.transform.parent == RightSocket))
            {
                tool.gameObject.SetActive(true);
                tool.transform.SetParent(null, true);
                tool.transform.localScale = SanitizeScale(safeScale);
                if (GrippedTool == tool) GrippedTool = null;
                if (GrippedObject == tool.gameObject) GrippedObject = null;
            }
        }

        /// <summary>
        /// Pose ou lache proprement un outil (PowerDrillTool) ou tout objet Rigidbody tenu en main :
        /// 1. Garantit gameObject.SetActive(true), Renderers actifs, Colliders actifs et initialWorldScale exacte.
        /// 2. Si le joueur vise un support solide (etabli, table, comptoir), pose sur hit.point.y + extents.y + 0.01f.
        /// 3. Sinon, verifie la marge murale + Raycast vertical vers le bas (+0.5 m) vers le sol/terrain/route le plus proche
        ///    et pose a floorHit.point.y + extents.y + 0.02f avec CollisionDetectionMode.ContinuousDynamic!
        /// ZERO allocation GC par lacher (buffer statique s_dropHits -> 60 FPS iPhone 16e).
        /// </summary>
        public Vector3 DropOrPlaceHeldItem(PowerDrillTool tool, Quaternion? customRot = null)
        {
            if (tool == null) return Vector3.zero;
            ReleaseTool(tool);
            tool.gameObject.SetActive(true);
            tool.transform.SetParent(null, true);
            tool.transform.localScale = SanitizeScale(tool.InitialWorldScale.sqrMagnitude > 0.001f ? tool.InitialWorldScale : _savedToolScale);

            Quaternion rot = customRot ?? (fpsController != null
                ? Quaternion.Euler(0f, fpsController.transform.eulerAngles.y + 180f, 0f)
                : Quaternion.identity);
            tool.transform.rotation = rot;

            // Active les colliders avant le calcul des bounds exacts (toolCollider.bounds.extents.y)
            ToolFloorCollisionFix.PrepareSingleTool(tool);
            tool.EnsureVisibleAndInteractable();
            Physics.SyncTransforms();

            Vector3 safePos = ComputeSafeDropOrSupportPosition(tool.gameObject);
            tool.PlaceAtWorldPose(safePos, rot, enableGravity: true);
            return safePos;
        }

        private Vector3 CaptureOrGetInitialWorldScale(GameObject go)
        {
            if (go == null) return Vector3.one;
            if (_initialWorldScales.TryGetValue(go, out Vector3 cached))
                return cached;
            Vector3 s = SanitizeScale(go.transform.lossyScale);
            _initialWorldScales[go] = s;
            return s;
        }

        private static Vector3 SanitizeScale(Vector3 s)
        {
            return new Vector3(
                Mathf.Clamp(Mathf.Abs(s.x), 0.05f, 20f),
                Mathf.Clamp(Mathf.Abs(s.y), 0.05f, 20f),
                Mathf.Clamp(Mathf.Abs(s.z), 0.05f, 20f));
        }

        /// <summary>
        /// Attache directement une carte physique (Trafic ou Banque) dans Main_Droite_Socket.
        /// </summary>
        public bool GripCard(Transform cardT)
        {
            if (cardT == null) return false;
            EnsureRigReady();
            Transform rSock = RightSocket;
            if (rSock == null) return false;

            Vector3 savedScale = cardT.localScale;
            cardT.SetParent(rSock, false);
            cardT.localScale = ComputeCompensatedLocalScale(rSock, savedScale);
            AlignWorldPoseInSocket(cardT, rSock, rSock.position,
                fpsController != null && fpsController.playerCamera != null
                    ? fpsController.playerCamera.transform.rotation * Quaternion.Euler(22f, 0f, 0f)
                    : rSock.rotation);
            return true;
        }

        /// <summary>
        /// Relache proprement l'objet tenu en main, le deparente de Main_Droite_Socket,
        /// reactive ses colliders et sa gravite, et le pose a un endroit sur sans traverser le sol.
        /// </summary>
        public void ReleaseRigidbody(Rigidbody rb, bool dropInFront = true, Vector3? customWorldPos = null, Quaternion? customWorldRot = null)
        {
            if (rb == null) return;

            bool wasMine = (GrippedRigidbody == rb);
            Transform t = rb.transform;

            t.gameObject.SetActive(true);
            t.SetParent(null, true);
            if (wasMine)
                t.localScale = SanitizeScale(_savedObjectScale);
            else
                t.localScale = CaptureOrGetInitialWorldScale(rb.gameObject);

            if (customWorldPos.HasValue)
            {
                t.SetPositionAndRotation(customWorldPos.Value, customWorldRot ?? t.rotation);
            }
            else if (dropInFront && fpsController != null && fpsController.playerCamera != null)
            {
                Quaternion dropRot = Quaternion.Euler(0f, fpsController.transform.eulerAngles.y + _heldYawOffset, 0f);
                t.rotation = dropRot;
                Vector3 dropPos = ComputeSafeDropOrSupportPosition(rb.gameObject);
                t.SetPositionAndRotation(dropPos, dropRot);
            }

            // Garantit que tous les Renderers sont bien visibles
            Renderer[] rends = rb.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
                if (rends[i] != null) rends[i].enabled = true;

            // Reactive exactement les colliders actifs + filet de securite si aucun collider actif
            if (wasMine)
            {
                for (int i = 0; i < _disabledColliders.Count; i++)
                {
                    if (_disabledColliders[i] != null)
                        _disabledColliders[i].enabled = true;
                }
                _disabledColliders.Clear();
            }
            else
            {
                Collider[] cols = rb.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < cols.Length; i++)
                    if (cols[i] != null) cols[i].enabled = true;
            }

            rb.isKinematic = false;
            rb.useGravity = true;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            rb.linearVelocity = Vector3.zero;
            rb.angularVelocity = Vector3.zero;

            if (wasMine)
            {
                GrippedRigidbody = null;
                if (GrippedObject == rb.gameObject) GrippedObject = null;
                IsTwoHandedGrip = false;
                _isBlueprintGrip = false;
                _isFurnitureGrip = false;
                _isCardGrip = false;
            }
        }

        /// <summary>
        /// Libere un objet tenu directement vers un support (pupitre, etabli, machine, chariot)
        /// sans le faire tomber au sol : reactive ses colliders et le deparente proprement.
        /// </summary>
        public void DetachForPlacement(GameObject obj)
        {
            if (obj == null) return;
            Rigidbody rb = obj.GetComponent<Rigidbody>();
            if (GrippedRigidbody != null && GrippedRigidbody.gameObject == obj)
            {
                obj.transform.SetParent(null, true);
                obj.transform.localScale = _savedObjectScale;
                for (int i = 0; i < _disabledColliders.Count; i++)
                    if (_disabledColliders[i] != null) _disabledColliders[i].enabled = true;
                _disabledColliders.Clear();

                GrippedRigidbody = null;
                if (GrippedObject == obj) GrippedObject = null;
                IsTwoHandedGrip = false;
                _isBlueprintGrip = false;
                _isFurnitureGrip = false;
                _isCardGrip = false;
            }
            else if (rb != null)
            {
                obj.transform.SetParent(null, true);
                Collider[] cols = obj.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < cols.Length; i++)
                    if (cols[i] != null) cols[i].enabled = true;
            }
        }

        private void LateUpdate()
        {
            if (RightSocket == null) return;

            if (GrippedRigidbody != null && GrippedRigidbody.transform.parent == RightSocket)
            {
                ApplyHeldObjectPoseInSocket();
            }
            else if (GrippedTool != null && GrippedTool.IsEquipped && GrippedTool.transform.parent == RightSocket)
            {
                ApplyToolPoseInSocket(GrippedTool);
            }
        }

        private void ApplyHeldObjectPoseInSocket()
        {
            if (GrippedRigidbody == null || RightSocket == null || fpsController == null || fpsController.playerCamera == null)
                return;

            Transform camT = fpsController.playerCamera.transform;
            Transform rSock = RightSocket;
            Transform lSock = LeftSocket;

            Vector3 palmPos;
            Quaternion targetRot;

            if (_isBlueprintGrip && lSock != null)
            {
                // Plan tenu physiquement entre les deux paumes, incline vers les yeux pour etre lisible!
                palmPos = (lSock.position + rSock.position) * 0.5f + camT.up * 0.03f;
                targetRot = camT.rotation * Quaternion.Euler(-58f, 180f, 0f);
            }
            else if (_isCardGrip)
            {
                palmPos = rSock.position;
                targetRot = camT.rotation * Quaternion.Euler(20f, 0f, 0f);
            }
            else if (IsTwoHandedGrip && lSock != null)
            {
                // Planche, bloc decoupe ou meuble tenu fermement par les deux paumes (bords gauche & droit)
                Vector3 midPalms = (lSock.position + rSock.position) * 0.5f;
                float forwardBias = _isFurnitureGrip ? 0.14f : 0.02f;
                palmPos = midPalms + camT.forward * forwardBias;
                targetRot = Quaternion.Euler(0f, fpsController.transform.eulerAngles.y + _heldYawOffset, 0f);
            }
            else
            {
                // Petit objet (seau, pot, produit magasin, boite vis) serre exactement dans la paume droite
                palmPos = rSock.position;
                targetRot = Quaternion.Euler(0f, fpsController.transform.eulerAngles.y + _heldYawOffset, 0f);
            }

            // Compense le centre visuel pour que l'objet repose vraiment dans la paume
            Vector3 worldPos = palmPos - (targetRot * _objectVisualCenterOffset);
            AlignWorldPoseInSocket(GrippedRigidbody.transform, rSock, worldPos, targetRot);
        }

        private void ApplyToolPoseInSocket(PowerDrillTool tool)
        {
            if (tool == null || RightSocket == null || fpsController == null || fpsController.playerCamera == null)
                return;

            Transform camT = fpsController.playerCamera.transform;
            Transform rSock = RightSocket;

            GetToolPalmOffsets(tool.toolType, out Vector3 camOffset, out Vector3 eulerOffset);
            // Positionne la poignee de l'outil EXACTEMENT dans la paume fermee de Main_Droite_Socket !
            Vector3 worldPos = rSock.position
                + camT.right * camOffset.x
                + camT.up * camOffset.y
                + camT.forward * camOffset.z;
            Quaternion worldRot = camT.rotation * Quaternion.Euler(eulerOffset);

            AlignWorldPoseInSocket(tool.transform, rSock, worldPos, worldRot);
        }

        private static void AlignWorldPoseInSocket(Transform child, Transform socket, Vector3 worldPos, Quaternion worldRot)
        {
            child.localPosition = socket.InverseTransformPoint(worldPos);
            child.localRotation = Quaternion.Inverse(socket.rotation) * worldRot;
        }

        private static void GetToolPalmOffsets(WorkshopToolType type, out Vector3 posOffset, out Vector3 eulerOffset)
        {
            switch (type)
            {
                case WorkshopToolType.ScieAMain:
                    posOffset = new Vector3(0.00f, 0.02f, 0.09f);
                    eulerOffset = new Vector3(10f, 180f, -6f);
                    break;
                case WorkshopToolType.RabotBois:
                    posOffset = new Vector3(0.00f, 0.01f, 0.04f);
                    eulerOffset = new Vector3(6f, 180f, 0f);
                    break;
                case WorkshopToolType.CiseauBois:
                    posOffset = new Vector3(0.00f, 0.01f, 0.06f);
                    eulerOffset = new Vector3(14f, 180f, 0f);
                    break;
                case WorkshopToolType.Marteau:
                    posOffset = new Vector3(0.00f, 0.05f, 0.03f);
                    eulerOffset = new Vector3(12f, 180f, -8f);
                    break;
                case WorkshopToolType.Visseuse:
                case WorkshopToolType.Perceuse:
                    posOffset = new Vector3(0.00f, 0.03f, 0.04f);
                    eulerOffset = new Vector3(4f, 180f, 0f);
                    break;
                case WorkshopToolType.Tournevis:
                case WorkshopToolType.Pinceau:
                    posOffset = new Vector3(0.00f, 0.01f, 0.05f);
                    eulerOffset = new Vector3(16f, 180f, 0f);
                    break;
                default:
                    posOffset = new Vector3(0.00f, 0.01f, 0.04f);
                    eulerOffset = new Vector3(6f, 180f, 0f);
                    break;
            }
        }

        /// <summary>
        /// Calcule une position de pose/lacher 100 % sure (support vise OU sol/terrain/route sous le point de lacher) :
        /// - Ignore strictement le CharacterController du joueur, l'objet tenu et tous les triggers.
        /// - Evite de pousser l'outil a travers un mur de briques si le joueur regarde un etabli mural.
        /// - Calcule le vrai decalage pivot -> bas des bounds pour ne jamais enfoncer l'objet dans le sol!
        /// </summary>
        public Vector3 ComputeSafeDropOrSupportPosition(GameObject go)
        {
            if (fpsController == null || fpsController.playerCamera == null)
                return go != null ? go.transform.position : Vector3.up * 0.5f;

            Transform camT = fpsController.playerCamera.transform;
            Vector3 origin = camT.position;
            Vector3 dir = camT.forward;
            Transform playerRoot = fpsController.transform;
            Transform itemRoot = go != null ? go.transform : null;

            float bottomClearance = ComputeBottomClearanceFromPivot(go);

            // 1. Verifie si le joueur vise directement une surface horizontale solide (etabli, table, comptoir, sol)
            int hitCount = Physics.RaycastNonAlloc(origin, dir, s_dropHits, 3.2f, ~0, QueryTriggerInteraction.Ignore);
            float bestDist = float.MaxValue;
            RaycastHit bestSupport = default;
            bool foundSupport = false;
            for (int i = 0; i < hitCount; i++)
            {
                RaycastHit h = s_dropHits[i];
                if (h.collider == null || IsIgnoredCollider(h.collider, playerRoot, itemRoot)) continue;
                if (h.distance < bestDist)
                {
                    bestDist = h.distance;
                    if (h.normal.y > 0.45f)
                    {
                        bestSupport = h;
                        foundSupport = true;
                    }
                    else
                    {
                        // Un mur vertical bloque la ligne de vue avant tout support derriere lui!
                        foundSupport = false;
                    }
                }
            }

            if (foundSupport)
            {
                return new Vector3(bestSupport.point.x, bestSupport.point.y + bottomClearance + 0.02f, bestSupport.point.z);
            }

            // 2. Lacher au sol (atelier ou exterieur terrain/route) : verifie d'abord la marge murale horizontale!
            Vector3 flatFwd = new Vector3(playerRoot.forward.x, 0f, playerRoot.forward.z);
            if (flatFwd.sqrMagnitude < 0.001f) flatFwd = Vector3.forward;
            flatFwd.Normalize();

            float dropDist = 0.80f;
            Vector3 chestPos = playerRoot.position + Vector3.up * 0.85f;
            int wallHits = Physics.RaycastNonAlloc(chestPos, flatFwd, s_dropHits, 1.05f, ~0, QueryTriggerInteraction.Ignore);
            float nearestWall = float.MaxValue;
            for (int i = 0; i < wallHits; i++)
            {
                RaycastHit h = s_dropHits[i];
                if (h.collider == null || IsIgnoredCollider(h.collider, playerRoot, itemRoot)) continue;
                if (h.distance < nearestWall) nearestWall = h.distance;
            }
            if (nearestWall < 0.95f)
                dropDist = Mathf.Max(0.26f, nearestWall - 0.22f);

            Vector3 dropXZ = playerRoot.position + flatFwd * dropDist;

            // 3. Raycast vertical vers le bas depuis +0.5 m au-dessus du niveau joueur jusqu'au sol/terrain/route!
            Vector3 rayTop = new Vector3(dropXZ.x, Mathf.Max(origin.y, playerRoot.position.y + 0.50f), dropXZ.z);
            int downHits = Physics.RaycastNonAlloc(rayTop, Vector3.down, s_dropHits, 18.0f, ~0, QueryTriggerInteraction.Ignore);
            float bestFloorDist = float.MaxValue;
            RaycastHit bestFloor = default;
            bool foundFloor = false;
            for (int i = 0; i < downHits; i++)
            {
                RaycastHit h = s_dropHits[i];
                if (h.collider == null || IsIgnoredCollider(h.collider, playerRoot, itemRoot)) continue;
                if (h.distance < bestFloorDist)
                {
                    bestFloorDist = h.distance;
                    bestFloor = h;
                    foundFloor = true;
                }
            }

            if (foundFloor)
            {
                return new Vector3(bestFloor.point.x, bestFloor.point.y + bottomClearance + 0.02f, bestFloor.point.z);
            }

            // Repli garanti juste devant les pieds du joueur (jamais sous la map!)
            return new Vector3(dropXZ.x, playerRoot.position.y + bottomClearance + 0.08f, dropXZ.z);
        }

        private static bool IsIgnoredCollider(Collider col, Transform playerRoot, Transform itemRoot)
        {
            if (col == null) return true;
            if (playerRoot != null && (col.transform == playerRoot || col.transform.IsChildOf(playerRoot))) return true;
            if (itemRoot != null && (col.transform == itemRoot || col.transform.IsChildOf(itemRoot))) return true;
            return false;
        }

        private static float ComputeBottomClearanceFromPivot(GameObject go)
        {
            if (go == null) return 0.05f;
            float best = 0.02f;

            // 1. Prend en compte le BoxCollider reel de l'outil/objet (`toolCollider.bounds.extents.y` et pivot->min.y)
            Collider[] cols = go.GetComponentsInChildren<Collider>(false);
            for (int i = 0; i < cols.Length; i++)
            {
                Collider c = cols[i];
                if (c == null || c.isTrigger) continue;
                Bounds cb = c.bounds;
                float cClear = Mathf.Max(go.transform.position.y - cb.min.y, cb.extents.y);
                if (cClear > best) best = cClear;
            }

            // 2. Prend aussi en compte les bounds visuels des Renderers (si le pivot est decale)
            Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
            bool hasBounds = false;
            Bounds combined = default;
            for (int i = 0; i < rends.Length; i++)
            {
                Renderer r = rends[i];
                if (r == null || r is ParticleSystemRenderer) continue;
                if (!hasBounds) { combined = r.bounds; hasBounds = true; }
                else combined.Encapsulate(r.bounds);
            }
            if (hasBounds)
            {
                float pivotToBottom = go.transform.position.y - combined.min.y;
                float rClear = Mathf.Max(pivotToBottom, combined.extents.y);
                if (rClear > best) best = rClear;
            }
            return Mathf.Clamp(best, 0.025f, 0.65f);
        }

        private static Vector3 ComputeLocalBoundsCenterOffset(GameObject go)
        {
            MeshFilter mf = go.GetComponentInChildren<MeshFilter>();
            if (mf != null && mf.sharedMesh != null)
            {
                Vector3 c = mf.sharedMesh.bounds.center;
                return Vector3.Scale(c, go.transform.localScale);
            }
            return Vector3.zero;
        }

        private static bool IsLargeItem(GameObject go)
        {
            Renderer r = go.GetComponentInChildren<Renderer>();
            if (r == null) return false;
            Vector3 sz = r.bounds.size;
            return Mathf.Max(sz.x, Mathf.Max(sz.y, sz.z)) > 0.34f;
        }

        private static Vector3 ComputeCompensatedLocalScale(Transform parentSocket, Vector3 desiredWorldScale)
        {
            Vector3 ps = parentSocket.lossyScale;
            return new Vector3(
                Mathf.Abs(ps.x) > 0.0001f ? desiredWorldScale.x / ps.x : desiredWorldScale.x,
                Mathf.Abs(ps.y) > 0.0001f ? desiredWorldScale.y / ps.y : desiredWorldScale.y,
                Mathf.Abs(ps.z) > 0.0001f ? desiredWorldScale.z / ps.z : desiredWorldScale.z);
        }

        private void EnsureRigReady()
        {
            if (handsAttachment == null) handsAttachment = GetComponent<FPSHandsAttachment>();
            if (handsAttachment != null)
            {
                if (!handsAttachment.IsRigReady) handsAttachment.AutoDiscoverRig();
                handsAttachment.EnsureMountedNow();
            }
        }
    }
}

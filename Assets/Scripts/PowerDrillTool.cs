using UnityEngine;

namespace MenuiserieFPS
{
    public enum WorkshopToolType
    {
        None = 0,
        Visseuse = 1,
        Perceuse = 2,
        Tournevis = 3,
        Marteau = 4,
        Tracage = 5,
        Colle = 6,
        SerreJoint = 7,
        Pinceau = 8,
        ScieAMain = 9,
        RabotBois = 10,
        CiseauBois = 11
    }

    /// <summary>
    /// Gere l'animation, la physique et l'utilisation des outils FPS (Visseuse, Perceuse, Tournevis, Marteau).
    /// Pilote la rotation du mandrin (Visseuse_Mandrin), du foret (Perceuse_Foret), la gachette (Visseuse_Gachette)
    /// et le vissage progressif des Vis_Bois jusqu'a localPosition.y = 0.
    /// </summary>
    public class PowerDrillTool : MonoBehaviour
    {
        [Header("Identification de l'outil")]
        public WorkshopToolType toolType = WorkshopToolType.Visseuse;
        public bool isUnlocked = true;

        [Header("Sous-pieces animees")]
        public Transform rotatingPart; // Visseuse_Mandrin ou Perceuse_Foret
        public Transform triggerPart;  // Visseuse_Gachette

        [Header("Parametres d'utilisation")]
        [SerializeField] private float chuckSpinSpeed = 1440f;     // deg/s
        [SerializeField] private float screwDriveSpeed = 0.036f;   // m/s (vis de 3.6 cm en ~1s)
        [SerializeField] private float manualDriveSpeed = 0.020f;  // m/s pour le tournevis manuel
        [SerializeField] private float hammerSwingDuration = 0.24f;

        [Header("Position de repos / Shadow Board")]
        public Vector3 benchRestPosition;
        public Quaternion benchRestRotation;
        public ShadowBoardSlot homeShadowSlot;

        public Vector3 InitialWorldScale { get; private set; } = Vector3.one;
        public bool IsEquipped { get; private set; }
        public bool IsOperating { get; private set; }

        private AudioSource _audioSource;
        private Rigidbody _rb;
        private Vector3 _triggerRestLocalPos;
        private Vector3 _equippedLocalPos;
        private Quaternion _equippedLocalRot;
        private float _hammerTimer;
        private Collider[] _colliders;

        public void RefreshCachedComponents()
        {
            _colliders = GetComponentsInChildren<Collider>(true);
            _rb = GetComponent<Rigidbody>();
        }

        private void Awake()
        {
            benchRestPosition = transform.position;
            benchRestRotation = transform.rotation;
            Vector3 ls = transform.lossyScale;
            InitialWorldScale = new Vector3(
                Mathf.Max(0.05f, Mathf.Abs(ls.x)),
                Mathf.Max(0.05f, Mathf.Abs(ls.y)),
                Mathf.Max(0.05f, Mathf.Abs(ls.z)));
            _colliders = GetComponentsInChildren<Collider>(true);

            // Auto-decouverte des sous-pieces nommees depuis Blender
            if (rotatingPart == null)
            {
                rotatingPart = FindDeepChild(transform, "Visseuse_Mandrin")
                            ?? FindDeepChild(transform, "Perceuse_Foret");
            }
            if (triggerPart == null)
            {
                triggerPart = FindDeepChild(transform, "Visseuse_Gachette");
            }
            if (triggerPart != null)
            {
                _triggerRestLocalPos = triggerPart.localPosition;
            }

            _audioSource = GetComponent<AudioSource>();
            if (_audioSource == null)
            {
                _audioSource = gameObject.AddComponent<AudioSource>();
                _audioSource.spatialBlend = 0.8f;
                _audioSource.loop = true;
                _audioSource.playOnAwake = false;
                _audioSource.volume = 0.45f;
            }

            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
        }

        public void EquipTo(Transform toolHoldPoint)
        {
            // Libere un eventuel tiroir de servante ou ShadowBoard ou l'outil etait pose
            ToolChestDrawer parentDrawer = GetComponentInParent<ToolChestDrawer>();
            if (parentDrawer != null)
                parentDrawer.NotifyItemRemoved(gameObject);

            IsEquipped = true;
            gameObject.SetActive(true);
            SetCollidersEnabled(false);
            ConfigurePhysicsState(kinematic: true, gravity: false);

            if (homeShadowSlot != null && homeShadowSlot.DockedObject == gameObject)
                homeShadowSlot.SetOccupied(false);

            transform.SetParent(toolHoldPoint, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;

            _equippedLocalPos = transform.localPosition;
            _equippedLocalRot = transform.localRotation;

            VarnishingTool vt = GetComponent<VarnishingTool>();
            if (vt != null) vt.CaptureEquippedRestPose();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.5f);
        }

        public void ReturnToBench()
        {
            StopOperating();
            IsEquipped = false;
            gameObject.SetActive(true);
            FPSHandGripController.Instance?.ReleaseTool(this);
            transform.SetParent(null, true);
            transform.localScale = InitialWorldScale;
            ConfigurePhysicsState(kinematic: true, gravity: false);
            if (homeShadowSlot != null && homeShadowSlot.mountPoint != null)
            {
                transform.SetPositionAndRotation(homeShadowSlot.mountPoint.position, homeShadowSlot.mountPoint.rotation);
                homeShadowSlot.SetOccupied(true, gameObject);
            }
            else
            {
                transform.SetPositionAndRotation(benchRestPosition, benchRestRotation);
            }
            EnsureVisibleAndInteractable();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.4f);
        }

        /// <summary>
        /// Pose physiquement l'outil devant le joueur (sur l'etabli, une table ou le sol)
        /// en garantissant son echelle d'origine, sa visibilite, son BoxCollider non-trigger
        /// et son Rigidbody ContinuousDynamic avec velocite remise a zero!
        /// </summary>
        public void PlaceAtWorldPose(Vector3 worldPos, Quaternion worldRot, bool enableGravity = true)
        {
            StopOperating();
            IsEquipped = false;
            if (homeShadowSlot != null && homeShadowSlot.DockedObject == gameObject)
                homeShadowSlot.SetOccupied(false);
            gameObject.SetActive(true);
            FPSHandGripController.Instance?.ReleaseTool(this);
            transform.SetParent(null, true);
            transform.localScale = InitialWorldScale;
            transform.SetPositionAndRotation(worldPos, worldRot);
            EnsureVisibleAndInteractable();
            ConfigurePhysicsState(kinematic: !enableGravity, gravity: enableGravity);
            ToolFloorCollisionFix.Instance?.RegisterTool(this);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, worldPos, 0.45f);
        }

        public void ConfigurePhysicsState(bool kinematic, bool gravity)
        {
            if (_rb == null) _rb = GetComponent<Rigidbody>();
            if (_rb == null)
            {
                ToolFloorCollisionFix.PrepareSingleTool(this);
                _rb = GetComponent<Rigidbody>();
            }
            if (_rb == null) return;

            if (!_rb.isKinematic)
            {
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }
            _rb.isKinematic = kinematic;
            _rb.useGravity = gravity;
            _rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
            if (!kinematic)
            {
                _rb.linearVelocity = Vector3.zero;
                _rb.angularVelocity = Vector3.zero;
            }
        }

        /// <summary>
        /// Garantit que l'outil est 100 % actif, visible (Renderers actives), a son echelle d'origine
        /// et possede au moins un BoxCollider non-trigger actif pour etre repris immediatement avec [E].
        /// </summary>
        public void EnsureVisibleAndInteractable()
        {
            gameObject.SetActive(true);
            if (transform.parent == null)
                transform.localScale = InitialWorldScale;

            Renderer[] rends = GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
                if (rends[i] != null) rends[i].enabled = true;

            _colliders = GetComponentsInChildren<Collider>(true);
            SetCollidersEnabled(true);
            for (int i = 0; i < _colliders.Length; i++)
            {
                if (_colliders[i] != null)
                    _colliders[i].isTrigger = false;
            }
            if (GetComponentInChildren<Collider>(false) == null)
            {
                BoxCollider fallback = gameObject.AddComponent<BoxCollider>();
                fallback.size = new Vector3(0.24f, 0.14f, 0.24f);
                fallback.isTrigger = false;
                _colliders = GetComponentsInChildren<Collider>(true);
            }
        }

        /// <summary>
        /// Accroche l'outil sur un emplacement mural ShadowBoardSlot precis.
        /// </summary>
        public void DockOnShadowSlot(ShadowBoardSlot slot)
        {
            if (slot == null || slot.mountPoint == null)
            {
                ReturnToBench();
                return;
            }
            StopOperating();
            IsEquipped = false;
            gameObject.SetActive(true);
            FPSHandGripController.Instance?.ReleaseTool(this);
            transform.SetParent(null, true);
            transform.localScale = InitialWorldScale;
            ConfigurePhysicsState(kinematic: true, gravity: false);
            transform.SetPositionAndRotation(slot.mountPoint.position, slot.mountPoint.rotation);
            slot.SetOccupied(true, gameObject);
            homeShadowSlot = slot;
            EnsureVisibleAndInteractable();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, slot.mountPoint.position, 0.55f);
        }

        /// <summary>
        /// Range l'outil dans une empreinte en mousse d'un tiroir de la servante metallique.
        /// </summary>
        public void DockInDrawerPocket(Transform pocket)
        {
            if (pocket == null) return;
            StopOperating();
            IsEquipped = false;
            gameObject.SetActive(true);
            FPSHandGripController.Instance?.ReleaseTool(this);
            ConfigurePhysicsState(kinematic: true, gravity: false);
            transform.SetParent(pocket, false);
            transform.localPosition = new Vector3(0f, 0.03f, 0f);
            transform.localRotation = Quaternion.Euler(0f, 90f, 0f);
            SetCollidersEnabled(true);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, pocket.position, 0.55f);
        }

        /// <summary>
        /// Range temporairement l'outil a la ceinture pendant que le QuestBook_Physique est ouvert en main.
        /// </summary>
        public void SetTemporarilyStowedForBook(bool stowed)
        {
            if (stowed) StopOperating();
            gameObject.SetActive(!stowed);
        }

        /// <summary>
        /// Appele a chaque frame pendant que le joueur maintient le clic gauche avec l'outil equipe.
        /// </summary>
        public void UseToolContinuous(ScrewSocket targetedSocket, float dt)
        {
            if (!IsEquipped) return;

            IsOperating = true;

            switch (toolType)
            {
                case WorkshopToolType.Visseuse:
                    SpinMotorizedTool(dt, 1.0f);
                    if (targetedSocket != null && targetedSocket.NeedsPreDrill)
                    {
                        targetedSocket.TriggerSplitWarning();
                    }
                    else if (targetedSocket != null && targetedSocket.HasScrew && !targetedSocket.IsDriven)
                    {
                        targetedSocket.DriveScrew(screwDriveSpeed * dt, 720f * dt);
                        transform.localPosition = _equippedLocalPos + Random.insideUnitSphere * 0.0025f;
                    }
                    else
                    {
                        transform.localPosition = Vector3.Lerp(transform.localPosition, _equippedLocalPos, dt * 18f);
                    }
                    break;

                case WorkshopToolType.Perceuse:
                    SpinMotorizedTool(dt, 1.25f);
                    if (targetedSocket != null && targetedSocket.NeedsPreDrill)
                    {
                        targetedSocket.PreDrill(dt * 1.8f);
                    }
                    transform.localPosition = _equippedLocalPos + Random.insideUnitSphere * 0.002f;
                    break;

                case WorkshopToolType.Tournevis:
                    float twist = Mathf.Sin(Time.time * 16f) * 35f;
                    transform.localRotation = _equippedLocalRot * Quaternion.Euler(0f, 0f, twist);
                    if (targetedSocket != null && targetedSocket.NeedsPreDrill)
                    {
                        targetedSocket.TriggerSplitWarning();
                    }
                    else if (targetedSocket != null && targetedSocket.HasScrew && !targetedSocket.IsDriven)
                    {
                        targetedSocket.DriveScrew(manualDriveSpeed * dt, 360f * dt);
                    }
                    break;

                case WorkshopToolType.Marteau:
                    // Le coup de marteau est gere en impulsion via TriggerHammerSwing()
                    break;
            }
        }

        /// <summary>
        /// Declenche un coup de marteau diegetique au clic gauche.
        /// </summary>
        public void TriggerHammerSwing()
        {
            if (!IsEquipped || (toolType != WorkshopToolType.Marteau
                && toolType != WorkshopToolType.ScieAMain
                && toolType != WorkshopToolType.RabotBois
                && toolType != WorkshopToolType.CiseauBois)) return;
            if (_hammerTimer > 0f) return;

            _hammerTimer = hammerSwingDuration;
            AudioClip clip = toolType == WorkshopToolType.ScieAMain
                ? WorkshopAudioSynthesizer.WoodCutClip
                : WorkshopAudioSynthesizer.HammerHitClip;
            AudioSource.PlayClipAtPoint(clip, transform.position, 0.7f);
        }

        /// <summary>
        /// Action des 3 outils manuels de depart sur une piece de bois :
        /// - ScieAMain : coupe une Planche_Brute / Poutre_Brute en 2 moities sur place.
        /// - RabotBois : degrossit et passe le bois a l'etat Rabote.
        /// - CiseauBois : taille/sculpte les assemblages (passe a l'etat Usine).
        /// </summary>
        public bool TriggerManualWoodworkAction(WoodCraftPiece wood, GameObject demiPlanchePrefab, GameObject demiPoutrePrefab)
        {
            if (!IsEquipped || wood == null || wood.IsSnapped) return false;

            TriggerHammerSwing();
            CareerProgressionManager.Instance?.ConsumeWorkEnergy(2.5f);

            if (toolType == WorkshopToolType.ScieAMain)
            {
                // Decoupe geometrique 3D reelle via WorkstationCameraFocus (sans aplatir le bloc!)
                Vector3 pt = wood.transform.position;
                Vector3 nrm = wood.transform.right;
                BlueprintWoodTracer tracer = BlueprintWoodTracer.Instance;
                if (tracer != null && tracer.HasActiveTrace && tracer.TracedWood == wood)
                {
                    pt = tracer.TracePlanePoint;
                    nrm = tracer.TracePlaneNormal;
                }
                GameObject scrap = WorkstationCameraFocus.SliceWoodAlongPlane(wood.gameObject, pt, nrm, 0.35f, keepLargerOnSource: true);
                if (scrap != null)
                {
                    wood.MarkAsCraftedForCurrentStep();
                    WoodCraftPiece scrapWcp = scrap.GetComponent<WoodCraftPiece>();
                    if (scrapWcp != null) scrapWcp.isWoodScrap = true;
                    return true;
                }
                return false;
            }

            if (toolType == WorkshopToolType.RabotBois)
            {
                VoxelWoodBlock vwb = VoxelWoodBlock.EnsureVoxelized(wood.gameObject);
                if (vwb != null) vwb.PlaneSurfaceLayer(wood.transform.up, layers: 1);
                WoodData wd = wood.GetComponent<WoodData>() ?? wood.gameObject.AddComponent<WoodData>();
                wd.AdvanceState(WoodState.Rabote);
                wood.MarkAsCraftedForCurrentStep();
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCutClip, wood.transform.position, 0.55f);
                return true;
            }

            if (toolType == WorkshopToolType.CiseauBois)
            {
                VoxelWoodBlock vwb = VoxelWoodBlock.EnsureVoxelized(wood.gameObject);
                if (vwb != null) vwb.CarveChiselOrDrill(wood.transform.position, -wood.transform.up, radiusMeters: 0.036f, depthMeters: 0.036f);
                WoodData wd = wood.GetComponent<WoodData>() ?? wood.gameObject.AddComponent<WoodData>();
                wd.AdvanceState(WoodState.Usine);
                wood.MarkAsCraftedForCurrentStep();
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, wood.transform.position, 0.65f);
                return true;
            }

            return false;
        }

        public void StopOperating()
        {
            IsOperating = false;
            if (_audioSource != null && _audioSource.isPlaying)
                _audioSource.Stop();

            if (triggerPart != null)
                triggerPart.localPosition = _triggerRestLocalPos;

            if (IsEquipped)
            {
                transform.localPosition = _equippedLocalPos;
                transform.localRotation = _equippedLocalRot;
                VarnishingTool vt = GetComponent<VarnishingTool>();
                if (vt != null) vt.ResetBrushPose();
            }
        }

        private void Update()
        {
            if (!IsEquipped) return;

            if ((toolType == WorkshopToolType.Marteau
                || toolType == WorkshopToolType.ScieAMain
                || toolType == WorkshopToolType.RabotBois
                || toolType == WorkshopToolType.CiseauBois) && _hammerTimer > 0f)
            {
                _hammerTimer -= Time.deltaTime;
                float t = 1f - Mathf.Clamp01(_hammerTimer / hammerSwingDuration);
                float angle = Mathf.Sin(t * Mathf.PI) * -55f;
                transform.localRotation = _equippedLocalRot * Quaternion.Euler(angle, 0f, 0f);
                if (_hammerTimer <= 0f)
                {
                    transform.localRotation = _equippedLocalRot;
                }
            }
        }

        private void SpinMotorizedTool(float dt, float pitch)
        {
            if (rotatingPart != null)
            {
                // En Unity (apres export FBX -Z Forward / Y Up), l'axe du mandrin/foret est l'axe Z local
                rotatingPart.Rotate(Vector3.forward, chuckSpinSpeed * dt, Space.Self);
            }

            if (triggerPart != null)
            {
                triggerPart.localPosition = Vector3.Lerp(
                    triggerPart.localPosition,
                    _triggerRestLocalPos + new Vector3(0f, 0f, 0.008f),
                    dt * 24f);
            }

            if (_audioSource != null && !_audioSource.isPlaying)
            {
                _audioSource.clip = WorkshopAudioSynthesizer.DrillLoopClip;
                _audioSource.pitch = pitch;
                _audioSource.Play();
            }
        }

        private void SetCollidersEnabled(bool enabled)
        {
            if (_colliders == null) return;
            for (int i = 0; i < _colliders.Length; i++)
            {
                if (_colliders[i] != null)
                    _colliders[i].enabled = enabled;
            }
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            foreach (Transform child in parent)
            {
                if (child.name == targetName) return child;
                Transform found = FindDeepChild(child, targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}

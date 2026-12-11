using System.Collections.Generic;
using UnityEngine;
using UnityEngine.InputSystem;

namespace MenuiserieFPS
{
    public struct InteractionContextInfo
    {
        public bool IsHoldingObject;
        public bool IsHoldingWood;
        public bool HasEquippedTool;
        public bool CanGrabOrInteract;
        public string PrimaryActionLabel;
    }

    /// <summary>
    /// Controleur FPS et manipulation physique 100 % diegetique :
    /// - Clavier/Souris (ZQSD/WASD + Espace + souris + molette 45 deg + touches 1-4)
    /// - Manette PS5 DualSense native via Unity Input System (Sticks, R2, L2/O, L1/R1, Croix, D-Pad)
    /// - Entrees tactiles mobiles iPhone 16e Safari iOS via MobileTouchControls
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class FPSInteractionController : MonoBehaviour
    {
        [Header("References Camera & Points d'accroche")]
        public Transform cameraPivot;
        public Camera playerCamera;
        public Transform handHoldPoint;
        public Transform toolHoldPoint;

        [Header("Deplacement FPS")]
        [SerializeField] private float moveSpeed = 3.6f;
        [SerializeField] private float jumpHeight = 1.15f;
        [SerializeField] private float gravity = -18f;
        public float mouseSensitivity = 0.14f;
        [SerializeField] private float gamepadLookSpeed = 145f;

        [Header("Manipulation Physique")]
        [SerializeField] private float interactDistance = 2.8f;
        [SerializeField] private float holdFollowStrength = 18f;
        [SerializeField] private float maxHoldVelocity = 9f;
        [SerializeField] private float holdDistanceMin = 0.65f;
        [SerializeField] private float holdDistanceDefault = 1.12f;
        [SerializeField] private float rotationStepDegrees = 45f;

        [Header("Outils & Quincaillerie")]
        public List<PowerDrillTool> workshopTools = new List<PowerDrillTool>();
        public GameObject screwPrefab;
        public GameObject demiPlanchePrefab;
        public GameObject demiPoutrePrefab;
        public WoodGluingSystem gluingSystem;
        public FPSHandViewModel handViewModel;

        public bool GameplayEnabled { get; private set; }
        public PowerDrillTool EquippedTool { get; private set; }
        public GameObject HeldObject => _heldRb != null ? _heldRb.gameObject : null;
        public bool IsHoldingObject => _heldRb != null;
        public Collider CurrentHitCollider => _lastHasHit ? _lastHit.collider : null;
        public InteractionContextInfo CurrentContext { get; private set; }

        // Entrees injectees par MobileTouchControls (Safari iOS / ecran tactile)
        public Vector2 TouchMoveInput { get; set; }
        public bool TouchModeActive { get; set; }
        private Vector2 _pendingTouchLookDelta;
        private bool _touchToolUseHeld;

        private CharacterController _cc;
        private float _pitch;
        private float _verticalVelocity;

        // Etat d'objet tenu en main
        private Rigidbody _heldRb;
        private WoodCraftPiece _heldWood;
        private float _heldYawOffset;
        private bool _heldPreviousUseGravity;
        private float _heldPreviousDamping;
        private float _heldPreviousAngularDamping;
        private Quaternion _heldTargetRot;

        // Retour diegetique au survol
        private ScrewSocket _currentHoveredSocket;
        private RaycastHit _lastHit;
        private bool _lastHasHit;

        // Suivi des gachettes analogiques DualSense (front montant)
        private bool _prevR2Pressed;
        private bool _prevL2Pressed;

        private void Awake()
        {
            _cc = GetComponent<CharacterController>();
        }

        public void SetGameplayEnabled(bool enabled)
        {
            GameplayEnabled = enabled;
            if (enabled)
            {
                if (!TouchModeActive)
                {
                    Cursor.lockState = CursorLockMode.Locked;
                    Cursor.visible = false;
                }
                else
                {
                    Cursor.lockState = CursorLockMode.None;
                    Cursor.visible = false;
                }

                if (playerCamera != null)
                    _pitch = NormalizePitch(playerCamera.transform.localEulerAngles.x);
            }
            else
            {
                _touchToolUseHeld = false;
                TouchMoveInput = Vector2.zero;
                _pendingTouchLookDelta = Vector2.zero;
                if (EquippedTool != null)
                    EquippedTool.StopOperating();
                ClearHoverFeedback();
            }
        }

        public void AddTouchLookDelta(Vector2 deltaPixels)
        {
            _pendingTouchLookDelta += deltaPixels;
        }

        public void SetTouchToolUseHeld(bool held)
        {
            if (held && !_touchToolUseHeld && EquippedTool != null && EquippedTool.toolType == WorkshopToolType.Marteau)
            {
                EquippedTool.TriggerHammerSwing();
            }
            _touchToolUseHeld = held;
        }

        public void TriggerTouchPrimaryAction()
        {
            if (!GameplayEnabled) return;
            // Si on vise une machine en tenant une piece de bois, on interagit directement avec la machine
            if (_heldRb != null && _lastHasHit && TryInteractWithMachine(_lastHit.collider))
                return;
            if (_heldRb != null)
            {
                ReleaseHeldObject();
                return;
            }
            TryPrimaryPressAction(_lastHasHit, _lastHit);
        }

        public void TriggerRotateHeldPiece(float direction = 1f)
        {
            if (!GameplayEnabled || _heldRb == null) return;
            _heldYawOffset += Mathf.Sign(direction) * rotationStepDegrees;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, _heldRb.position, 0.25f);
        }

        public void CycleWorkshopTool(int step = 1)
        {
            if (!GameplayEnabled) return;
            const int toolSlots = 12; // 0=None, 1..11=Outils (inclut les 3 outils manuels de depart)
            int current = EquippedTool != null ? (int)EquippedTool.toolType : 0;

            for (int attempt = 1; attempt <= toolSlots; attempt++)
            {
                int next = (current + step * attempt + toolSlots * 4) % toolSlots;
                if (next == 0)
                {
                    if (EquippedTool != null)
                    {
                        EquippedTool.ReturnToBench();
                        EquippedTool = null;
                    }
                    return;
                }

                WorkshopToolType candidate = (WorkshopToolType)next;
                if (IsToolAvailable(candidate))
                {
                    ToggleEquipTool(candidate);
                    return;
                }
            }
        }

        private bool IsToolAvailable(WorkshopToolType type)
        {
            for (int i = 0; i < workshopTools.Count; i++)
            {
                PowerDrillTool t = workshopTools[i];
                if (t != null && t.toolType == type && t.isUnlocked)
                    return true;
            }
            return false;
        }

        private void Update()
        {
            if (!GameplayEnabled) return;

            HandleLook();
            HandleMovement();
            HandleToolSelection();
            HandleRaycastAndInteractions();
            HandleHeldObjectRotationInput();
        }

        private void FixedUpdate()
        {
            if (!GameplayEnabled) return;
            UpdateHeldObjectPhysics();
        }

        private void HandleLook()
        {
            if (cameraPivot == null) return;

            float yaw = 0f;
            float pitchDelta = 0f;

            // 1. Souris desktop (desactivee si on utilise uniquement le tactile pour eviter les doubles entrees)
            if (!TouchModeActive && Mouse.current != null && Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 delta = Mouse.current.delta.ReadValue();
                yaw += delta.x * mouseSensitivity;
                pitchDelta += delta.y * mouseSensitivity;
            }

            // 2. Glisser sur la moitie droite de l'ecran tactile (iPhone 16e Safari iOS)
            if (_pendingTouchLookDelta.sqrMagnitude > 0.0001f)
            {
                float touchSens = mouseSensitivity * 1.45f;
                yaw += _pendingTouchLookDelta.x * touchSens;
                pitchDelta += _pendingTouchLookDelta.y * touchSens;
                _pendingTouchLookDelta = Vector2.zero;
            }

            // 3. Stick droit manette PS5 DualSense / Gamepad
            Gamepad gp = Gamepad.current;
            if (gp != null)
            {
                Vector2 rightStick = gp.rightStick.ReadValue();
                if (rightStick.magnitude > 0.15f)
                {
                    yaw += rightStick.x * gamepadLookSpeed * Time.deltaTime;
                    pitchDelta += rightStick.y * gamepadLookSpeed * Time.deltaTime;
                }
            }

            if (Mathf.Abs(yaw) > 0.0001f)
                transform.Rotate(Vector3.up, yaw);

            if (Mathf.Abs(pitchDelta) > 0.0001f)
            {
                _pitch = Mathf.Clamp(_pitch - pitchDelta, -80f, 80f);
                cameraPivot.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            }
        }

        private void HandleMovement()
        {
            float x = 0f;
            float z = 0f;
            bool jumpPressed = false;

            // 1. Clavier ZQSD/WASD + fleches
            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed || Keyboard.current.upArrowKey.isPressed) z += 1f;
                if (Keyboard.current.sKey.isPressed || Keyboard.current.downArrowKey.isPressed) z -= 1f;
                if (Keyboard.current.dKey.isPressed || Keyboard.current.rightArrowKey.isPressed) x += 1f;
                if (Keyboard.current.aKey.isPressed || Keyboard.current.leftArrowKey.isPressed) x -= 1f;
                if (Keyboard.current.spaceKey.wasPressedThisFrame) jumpPressed = true;
            }

            // 2. Stick virtuel gauche tactile (iPhone 16e)
            if (TouchMoveInput.sqrMagnitude > 0.01f)
            {
                x += TouchMoveInput.x;
                z += TouchMoveInput.y;
            }

            // 3. Stick gauche + Croix (buttonSouth) manette PS5 DualSense
            Gamepad gp = Gamepad.current;
            if (gp != null)
            {
                Vector2 leftStick = gp.leftStick.ReadValue();
                if (leftStick.magnitude > 0.15f)
                {
                    x += leftStick.x;
                    z += leftStick.y;
                }
                if (gp.buttonSouth.wasPressedThisFrame)
                    jumpPressed = true;
            }

            Vector3 move = transform.right * x + transform.forward * z;
            if (move.sqrMagnitude > 1f) move.Normalize();

            if (_cc.isGrounded)
            {
                if (_verticalVelocity < 0f)
                    _verticalVelocity = -2f;

                if (jumpPressed)
                    _verticalVelocity = Mathf.Sqrt(jumpHeight * -2f * gravity);
            }

            _verticalVelocity += gravity * Time.deltaTime;
            _cc.Move((move * moveSpeed + Vector3.up * _verticalVelocity) * Time.deltaTime);
        }

        private void HandleToolSelection()
        {
            // Clavier 1..8 (1-4 outils electriques/main, 5 Tracage, 6 Colle, 7 Serre-joint, 8 Pinceau)
            if (Keyboard.current != null)
            {
                if (Keyboard.current.digit1Key.wasPressedThisFrame || Keyboard.current.numpad1Key.wasPressedThisFrame)
                    ToggleEquipTool(WorkshopToolType.Visseuse);
                else if (Keyboard.current.digit2Key.wasPressedThisFrame || Keyboard.current.numpad2Key.wasPressedThisFrame)
                    ToggleEquipTool(WorkshopToolType.Perceuse);
                else if (Keyboard.current.digit3Key.wasPressedThisFrame || Keyboard.current.numpad3Key.wasPressedThisFrame)
                    ToggleEquipTool(WorkshopToolType.Tournevis);
                else if (Keyboard.current.digit4Key.wasPressedThisFrame || Keyboard.current.numpad4Key.wasPressedThisFrame)
                    ToggleEquipTool(WorkshopToolType.Marteau);
                else if (Keyboard.current.digit5Key.wasPressedThisFrame || Keyboard.current.numpad5Key.wasPressedThisFrame)
                    ToggleEquipTool(WorkshopToolType.Tracage);
                else if (Keyboard.current.digit6Key.wasPressedThisFrame || Keyboard.current.numpad6Key.wasPressedThisFrame)
                    ToggleEquipTool(WorkshopToolType.Colle);
                else if (Keyboard.current.digit7Key.wasPressedThisFrame || Keyboard.current.numpad7Key.wasPressedThisFrame)
                    ToggleEquipTool(WorkshopToolType.SerreJoint);
                else if (Keyboard.current.digit8Key.wasPressedThisFrame || Keyboard.current.numpad8Key.wasPressedThisFrame)
                    ToggleEquipTool(WorkshopToolType.Pinceau);
                else if (Keyboard.current.digit9Key.wasPressedThisFrame || Keyboard.current.numpad9Key.wasPressedThisFrame)
                    ToggleEquipTool(WorkshopToolType.ScieAMain);
                else if (Keyboard.current.digit0Key.wasPressedThisFrame || Keyboard.current.numpad0Key.wasPressedThisFrame)
                    ToggleEquipTool(WorkshopToolType.RabotBois);
                else if (Keyboard.current.rKey.wasPressedThisFrame)
                    ToggleEquipTool(WorkshopToolType.CiseauBois);
            }

            // Manette PS5 DualSense : D-Pad pour selection directe des 4 outils, L1/R1 pour cycler si mains libres
            Gamepad gp = Gamepad.current;
            if (gp != null)
            {
                if (gp.dpad.up.wasPressedThisFrame) ToggleEquipTool(WorkshopToolType.Visseuse);
                else if (gp.dpad.right.wasPressedThisFrame) ToggleEquipTool(WorkshopToolType.Perceuse);
                else if (gp.dpad.down.wasPressedThisFrame) ToggleEquipTool(WorkshopToolType.Tournevis);
                else if (gp.dpad.left.wasPressedThisFrame) ToggleEquipTool(WorkshopToolType.Marteau);
                else if (_heldRb == null)
                {
                    if (gp.rightShoulder.wasPressedThisFrame) CycleWorkshopTool(1);
                    else if (gp.leftShoulder.wasPressedThisFrame) CycleWorkshopTool(-1);
                }
            }
        }

        public void ToggleEquipTool(WorkshopToolType type)
        {
            if (EquippedTool != null && EquippedTool.toolType == type)
            {
                EquippedTool.ReturnToBench();
                EquippedTool = null;
                return;
            }

            PowerDrillTool target = null;
            for (int i = 0; i < workshopTools.Count; i++)
            {
                if (workshopTools[i] != null && workshopTools[i].toolType == type)
                {
                    target = workshopTools[i];
                    break;
                }
            }

            if (target == null || !target.isUnlocked) return;

            if (_heldRb != null)
                ReleaseHeldObject();

            if (EquippedTool != null)
                EquippedTool.ReturnToBench();

            EquippedTool = target;
            EquippedTool.gameObject.SetActive(true);
            EquippedTool.EquipTo(toolHoldPoint);
        }

        private void HandleRaycastAndInteractions()
        {
            if (playerCamera == null) return;

            Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);
            _lastHasHit = Physics.Raycast(ray, out _lastHit, interactDistance, ~0, QueryTriggerInteraction.Collide);

            UpdateHoverFeedback(_lastHasHit ? _lastHit.collider : null);
            UpdateInteractionContext(_lastHasHit ? _lastHit.collider : null);

            if (_heldWood != null)
                _heldWood.UpdateSnapPreview();

            // Souris + Manette PS5 DualSense (R2 = principal, L2 ou Rond = relacher)
            bool mouseLeftPressed = !TouchModeActive && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
            bool mouseLeftHeld = !TouchModeActive && Mouse.current != null && Mouse.current.leftButton.isPressed;
            bool mouseRightPressed = !TouchModeActive && Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;

            Gamepad gp = Gamepad.current;
            bool r2Down = gp != null && gp.rightTrigger.ReadValue() > 0.5f;
            bool l2Down = gp != null && gp.leftTrigger.ReadValue() > 0.5f;
            bool gpPrimaryPressed = r2Down && !_prevR2Pressed;
            bool gpReleasePressed = (l2Down && !_prevL2Pressed) || (gp != null && gp.buttonEast.wasPressedThisFrame);
            _prevR2Pressed = r2Down;
            _prevL2Pressed = l2Down;

            bool primaryPressed = mouseLeftPressed || gpPrimaryPressed;
            bool primaryHeld = mouseLeftHeld || r2Down || _touchToolUseHeld;
            bool releasePressed = mouseRightPressed || gpReleasePressed;

            if (releasePressed && _heldRb != null)
            {
                ReleaseHeldObject();
                return;
            }

            if (primaryPressed)
            {
                if (TryPrimaryPressAction(_lastHasHit, _lastHit))
                    return;
            }

            // Utilisation continue de l'outil equipe (Visseuse, Perceuse, Tournevis, Pinceau de vernis)
            if (EquippedTool != null && _heldRb == null)
            {
                if (primaryHeld)
                {
                    if (EquippedTool.toolType == WorkshopToolType.Pinceau)
                    {
                        FinishedFurniture furn = _lastHasHit ? _lastHit.collider.GetComponentInParent<FinishedFurniture>() : null;
                        VarnishingTool vt = EquippedTool.GetComponent<VarnishingTool>();
                        if (vt != null && furn != null && vt.IsLoadedWithVarnish)
                            vt.ApplyVarnishContinuous(furn, Time.deltaTime);
                    }
                    else
                    {
                        ScrewSocket targetSocket = _lastHasHit ? _lastHit.collider.GetComponentInParent<ScrewSocket>() : null;
                        EquippedTool.UseToolContinuous(targetSocket, Time.deltaTime);
                    }
                }
                else
                {
                    if (EquippedTool.IsOperating)
                        EquippedTool.StopOperating();
                    if (EquippedTool.toolType == WorkshopToolType.Pinceau)
                        EquippedTool.GetComponent<VarnishingTool>()?.ResetBrushPose();
                }
            }
        }

        private bool TryPrimaryPressAction(bool hasHit, RaycastHit hit)
        {
            // 0. Interaction avec les 5 nouvelles machines (CNC, Raboteuse, Tour, Ponceuse, Perceuse a colonne)
            //    fonctionne aussi bien les mains libres qu'en portant une piece de bois !
            if (hasHit && TryInteractWithMachine(hit.collider))
                return true;

            if (_heldRb == null && hasHit)
            {
                // 0b. Actions des nouveaux outils de precision / finition (Tracage, Colle, Serre-Joint, Pinceau)
                if (EquippedTool != null)
                {
                    if (EquippedTool.toolType == WorkshopToolType.Tracage)
                    {
                        WoodCraftPiece wMark = hit.collider.GetComponentInParent<WoodCraftPiece>();
                        MarkingTool mt = EquippedTool.GetComponent<MarkingTool>();
                        if (wMark != null && mt != null && mt.MarkWoodPiece(wMark))
                            return true;
                    }
                    else if (EquippedTool.toolType == WorkshopToolType.Colle)
                    {
                        WoodCraftPiece wGlue = hit.collider.GetComponentInParent<WoodCraftPiece>();
                        if (wGlue != null && gluingSystem != null && gluingSystem.ApplyGlueBead(wGlue))
                            return true;
                    }
                    else if (EquippedTool.toolType == WorkshopToolType.SerreJoint)
                    {
                        WoodCraftPiece wClamp = hit.collider.GetComponentInParent<WoodCraftPiece>();
                        if (wClamp != null && gluingSystem != null && gluingSystem.CanPlaceClampOn(wClamp, out WoodCraftPiece neighbor))
                        {
                            gluingSystem.PlaceClampOnPair(wClamp, neighbor);
                            return true;
                        }
                    }
                    else if (EquippedTool.toolType == WorkshopToolType.Pinceau)
                    {
                        VarnishPotInteractable pot = hit.collider.GetComponentInParent<VarnishPotInteractable>();
                        VarnishingTool vt = EquippedTool.GetComponent<VarnishingTool>();
                        if (pot != null && vt != null)
                        {
                            vt.DipInVarnish(pot.matVernisBrillant);
                            return true;
                        }
                        // Ne pas attraper le meuble pendant qu'on tient le pinceau pret a vernir
                        if (hit.collider.GetComponentInParent<FinishedFurniture>() != null && vt != null && vt.IsLoadedWithVarnish)
                            return true;
                    }
                    else if (EquippedTool.toolType == WorkshopToolType.ScieAMain
                          || EquippedTool.toolType == WorkshopToolType.RabotBois
                          || EquippedTool.toolType == WorkshopToolType.CiseauBois)
                    {
                        WoodCraftPiece wManual = hit.collider.GetComponentInParent<WoodCraftPiece>();
                        if (wManual != null && EquippedTool.TriggerManualWoodworkAction(wManual, demiPlanchePrefab, demiPoutrePrefab))
                        {
                            handViewModel?.TriggerActionPulse(EquippedTool.toolType);
                            return true;
                        }
                        if (EquippedTool.toolType == WorkshopToolType.CiseauBois)
                        {
                            ScrewSocket sPre = hit.collider.GetComponentInParent<ScrewSocket>();
                            if (sPre != null && sPre.NeedsPreDrill)
                            {
                                EquippedTool.TriggerHammerSwing();
                                handViewModel?.TriggerActionPulse(WorkshopToolType.CiseauBois);
                                sPre.PreDrill(1.0f);
                                return true;
                            }
                        }
                    }
                }

                TableSawSwitchProxy sawSwitch = hit.collider.GetComponentInParent<TableSawSwitchProxy>();
                if (sawSwitch != null)
                {
                    sawSwitch.Press();
                    return true;
                }

                ScrewSocket socket = hit.collider.GetComponentInParent<ScrewSocket>();
                if (socket != null && !socket.HasScrew && !socket.IsDriven)
                {
                    socket.InsertScrew();
                    return true;
                }

                PowerDrillTool benchTool = hit.collider.GetComponentInParent<PowerDrillTool>();
                if (benchTool != null && !benchTool.IsEquipped)
                {
                    ToggleEquipTool(benchTool.toolType);
                    return true;
                }

                if (EquippedTool == null || socket == null)
                {
                    WoodCraftPiece wood = hit.collider.GetComponentInParent<WoodCraftPiece>();
                    if (wood != null && !wood.IsSnapped)
                    {
                        GrabRigidbody(wood.Rb, wood);
                        return true;
                    }

                    ScrewBoxInteractable box = hit.collider.GetComponentInParent<ScrewBoxInteractable>();
                    if (box != null)
                    {
                        GrabRigidbody(box.GetComponent<Rigidbody>(), null);
                        return true;
                    }

                    FinishedFurniture furniture = hit.collider.GetComponentInParent<FinishedFurniture>();
                    if (furniture != null && !furniture.isDelivered)
                    {
                        GrabRigidbody(furniture.GetComponent<Rigidbody>(), null);
                        return true;
                    }
                }
            }

            if (EquippedTool != null && (EquippedTool.toolType == WorkshopToolType.Marteau
                || EquippedTool.toolType == WorkshopToolType.ScieAMain
                || EquippedTool.toolType == WorkshopToolType.RabotBois
                || EquippedTool.toolType == WorkshopToolType.CiseauBois))
            {
                EquippedTool.TriggerHammerSwing();
                handViewModel?.TriggerActionPulse(EquippedTool.toolType);
                return true;
            }

            return false;
        }

        private bool TryInteractWithMachine(Collider col)
        {
            if (col == null) return false;
            MachineButtonProxy proxy = col.GetComponentInParent<MachineButtonProxy>();
            if (proxy != null && proxy.Machine != null)
            {
                return proxy.Machine.Interact(this, _heldWood, proxy.actionTag);
            }

            IWorkshopMachineInteractable machine = col.GetComponentInParent<IWorkshopMachineInteractable>();
            if (machine != null)
            {
                return machine.Interact(this, _heldWood, "default");
            }
            return false;
        }

        private void UpdateInteractionContext(Collider col)
        {
            var info = new InteractionContextInfo
            {
                IsHoldingObject = _heldRb != null,
                IsHoldingWood = _heldWood != null,
                HasEquippedTool = EquippedTool != null,
                CanGrabOrInteract = false,
                PrimaryActionLabel = ""
            };

            if (col != null)
            {
                MachineButtonProxy proxy = col.GetComponentInParent<MachineButtonProxy>();
                if (proxy != null && proxy.Machine != null)
                {
                    info.CanGrabOrInteract = true;
                    info.PrimaryActionLabel = proxy.Machine.GetActionLabel(_heldWood, proxy.actionTag);
                    CurrentContext = info;
                    return;
                }

                IWorkshopMachineInteractable machine = col.GetComponentInParent<IWorkshopMachineInteractable>();
                if (machine != null)
                {
                    info.CanGrabOrInteract = true;
                    info.PrimaryActionLabel = machine.GetActionLabel(_heldWood, "default");
                    CurrentContext = info;
                    return;
                }
            }

            if (_heldRb != null)
            {
                info.CanGrabOrInteract = true;
                info.PrimaryActionLabel = "POSER";
            }
            else if (col != null)
            {
                // Etiquettes contextuelles pour les outils Etape 1 (PC & Boutons Tactiles iPhone 16e Safe Area)
                if (EquippedTool != null)
                {
                    if (EquippedTool.toolType == WorkshopToolType.Tracage)
                    {
                        WoodCraftPiece w = col.GetComponentInParent<WoodCraftPiece>();
                        if (w != null && !w.IsSnapped && (w.Data == null || !w.Data.isMarkedForCut))
                        {
                            info.CanGrabOrInteract = true;
                            info.PrimaryActionLabel = "TRACER";
                            CurrentContext = info;
                            return;
                        }
                    }
                    else if (EquippedTool.toolType == WorkshopToolType.Colle)
                    {
                        WoodCraftPiece w = col.GetComponentInParent<WoodCraftPiece>();
                        if (w != null && WoodGluingSystem.IsGlueableBoard(w) && (w.Data == null || !w.Data.hasGlueApplied))
                        {
                            info.CanGrabOrInteract = true;
                            info.PrimaryActionLabel = "APPLIQUER COLLE";
                            CurrentContext = info;
                            return;
                        }
                    }
                    else if (EquippedTool.toolType == WorkshopToolType.SerreJoint)
                    {
                        WoodCraftPiece w = col.GetComponentInParent<WoodCraftPiece>();
                        if (w != null && gluingSystem != null && gluingSystem.CanPlaceClampOn(w, out _))
                        {
                            info.CanGrabOrInteract = true;
                            info.PrimaryActionLabel = "SERRER";
                            CurrentContext = info;
                            return;
                        }
                    }
                    else if (EquippedTool.toolType == WorkshopToolType.Pinceau)
                    {
                        if (col.GetComponentInParent<VarnishPotInteractable>() != null)
                        {
                            info.CanGrabOrInteract = true;
                            info.PrimaryActionLabel = "TREMPER PINCEAU";
                            CurrentContext = info;
                            return;
                        }
                        VarnishingTool vt = EquippedTool.GetComponent<VarnishingTool>();
                        FinishedFurniture furn = col.GetComponentInParent<FinishedFurniture>();
                        if (furn != null && !furn.isVarnished && vt != null && vt.IsLoadedWithVarnish)
                        {
                            info.CanGrabOrInteract = true;
                            info.PrimaryActionLabel = "VERNIR";
                            CurrentContext = info;
                            return;
                        }
                    }
                    else if (EquippedTool.toolType == WorkshopToolType.ScieAMain
                          || EquippedTool.toolType == WorkshopToolType.RabotBois
                          || EquippedTool.toolType == WorkshopToolType.CiseauBois)
                    {
                        WoodCraftPiece w = col.GetComponentInParent<WoodCraftPiece>();
                        if (w != null && !w.IsSnapped)
                        {
                            info.CanGrabOrInteract = true;
                            info.PrimaryActionLabel = EquippedTool.toolType == WorkshopToolType.ScieAMain
                                ? "SCIER A MAIN"
                                : (EquippedTool.toolType == WorkshopToolType.RabotBois ? "RABOTER A MAIN" : "SCULPTER / CISEAU");
                            CurrentContext = info;
                            return;
                        }
                    }
                }

                if (col.GetComponentInParent<TableSawSwitchProxy>() != null)
                {
                    info.CanGrabOrInteract = true;
                    info.PrimaryActionLabel = "SCIE ON/OFF";
                }
                else
                {
                    ScrewSocket sock = col.GetComponentInParent<ScrewSocket>();
                    if (sock != null && !sock.IsDriven)
                    {
                        if (sock.NeedsPreDrill)
                        {
                            info.CanGrabOrInteract = true;
                            info.PrimaryActionLabel = EquippedTool != null && EquippedTool.toolType == WorkshopToolType.Perceuse
                                ? "PERCER AVANT-TROU"
                                : "PRE-PERCER (PERCEUSE)";
                        }
                        else if (!sock.HasScrew)
                        {
                            info.CanGrabOrInteract = true;
                            info.PrimaryActionLabel = "POSER VIS";
                        }
                    }
                    else if (col.GetComponentInParent<PowerDrillTool>() is PowerDrillTool t && !t.IsEquipped)
                    {
                        info.CanGrabOrInteract = true;
                        info.PrimaryActionLabel = "PRENDRE";
                    }
                    else if ((col.GetComponentInParent<WoodCraftPiece>() is WoodCraftPiece w && !w.IsSnapped)
                          || col.GetComponentInParent<ScrewBoxInteractable>() != null
                          || (col.GetComponentInParent<FinishedFurniture>() is FinishedFurniture f && !f.isDelivered))
                    {
                        info.CanGrabOrInteract = true;
                        info.PrimaryActionLabel = "ATTRAPER";
                    }
                }
            }

            CurrentContext = info;
        }

        private void HandleHeldObjectRotationInput()
        {
            if (_heldRb == null) return;

            if (Mouse.current != null)
            {
                float scrollY = Mouse.current.scroll.ReadValue().y;
                if (Mathf.Abs(scrollY) > 0.01f)
                {
                    TriggerRotateHeldPiece(scrollY > 0f ? 1f : -1f);
                }
            }

            // Manette DualSense : L1 / R1 font pivoter la piece de bois par crans de 45 deg
            Gamepad gp = Gamepad.current;
            if (gp != null)
            {
                if (gp.rightShoulder.wasPressedThisFrame) TriggerRotateHeldPiece(1f);
                else if (gp.leftShoulder.wasPressedThisFrame) TriggerRotateHeldPiece(-1f);
            }
        }

        private void GrabRigidbody(Rigidbody rb, WoodCraftPiece wood)
        {
            if (rb == null) return;

            if (wood != null && wood.CurrentRack != null)
                wood.CurrentRack.ReleasePiece(wood);

            ToolChestDrawer parentDrawer = rb.GetComponentInParent<ToolChestDrawer>();
            if (parentDrawer != null)
                parentDrawer.NotifyItemRemoved(rb.gameObject);

            ShadowBoardSlot[] allSlots = FindObjectsByType<ShadowBoardSlot>(FindObjectsInactive.Exclude);
            for (int i = 0; i < allSlots.Length; i++)
            {
                if (allSlots[i].DockedObject == rb.gameObject)
                    allSlots[i].SetOccupied(false);
            }

            if (EquippedTool != null)
            {
                EquippedTool.ReturnToBench();
                EquippedTool = null;
            }

            _heldRb = rb;
            _heldWood = wood;
            _heldPreviousUseGravity = rb.useGravity;
            _heldPreviousDamping = rb.linearDamping;
            _heldPreviousAngularDamping = rb.angularDamping;

            rb.isKinematic = false;
            rb.useGravity = false;
            rb.linearDamping = 10f;
            rb.angularDamping = 10f;
            rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;

            _heldYawOffset = Mathf.Round((rb.rotation.eulerAngles.y - transform.eulerAngles.y) / rotationStepDegrees) * rotationStepDegrees;
            _heldTargetRot = Quaternion.Euler(0f, transform.eulerAngles.y + _heldYawOffset, 0f);

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, rb.position, 0.45f);
        }

        public void ReleaseHeldObject()
        {
            if (_heldRb == null) return;

            WoodCraftPiece wood = _heldWood;
            Rigidbody rb = _heldRb;

            rb.useGravity = _heldPreviousUseGravity;
            rb.linearDamping = _heldPreviousDamping;
            rb.angularDamping = _heldPreviousAngularDamping;

            _heldRb = null;
            _heldWood = null;

            if (wood != null && wood.TryCommitSnap(screwPrefab))
                return;

            if (wood != null)
                wood.HideSnapPreview();
        }

        public void ReleaseIfHolding(GameObject target)
        {
            if (_heldRb != null && _heldRb.gameObject == target)
                ReleaseHeldObject();
        }

        private void UpdateHeldObjectPhysics()
        {
            if (_heldRb == null || playerCamera == null) return;

            Vector3 origin = playerCamera.transform.position;
            Vector3 forward = playerCamera.transform.forward;
            float targetDist = handHoldPoint != null
                ? Vector3.Distance(origin, handHoldPoint.position)
                : holdDistanceDefault;

            Vector3 targetPos = handHoldPoint != null
                ? handHoldPoint.position
                : origin + forward * holdDistanceDefault;

            if (Physics.Raycast(origin, forward, out RaycastHit hit, targetDist, ~0, QueryTriggerInteraction.Ignore))
            {
                if (hit.rigidbody != _heldRb)
                {
                    float safeDist = Mathf.Max(holdDistanceMin, hit.distance - 0.14f);
                    targetPos = origin + forward * safeDist;
                }
            }

            targetPos.y = Mathf.Max(targetPos.y, 0.12f);

            Vector3 toTarget = targetPos - _heldRb.position;
            Vector3 desiredVelocity = toTarget * holdFollowStrength;
            if (desiredVelocity.magnitude > maxHoldVelocity)
                desiredVelocity = desiredVelocity.normalized * maxHoldVelocity;

            _heldRb.linearVelocity = desiredVelocity;

            _heldTargetRot = Quaternion.Euler(0f, transform.eulerAngles.y + _heldYawOffset, 0f);
            Quaternion deltaRot = _heldTargetRot * Quaternion.Inverse(_heldRb.rotation);
            deltaRot.ToAngleAxis(out float angleDeg, out Vector3 axis);
            if (angleDeg > 180f) angleDeg -= 360f;
            if (Mathf.Abs(angleDeg) > 0.5f && axis.sqrMagnitude > 0.0001f)
            {
                _heldRb.angularVelocity = axis.normalized * (angleDeg * Mathf.Deg2Rad * 12f);
            }
            else
            {
                _heldRb.angularVelocity = Vector3.zero;
            }
        }

        private void UpdateHoverFeedback(Collider col)
        {
            ScrewSocket socket = col != null ? col.GetComponentInParent<ScrewSocket>() : null;
            if (socket != _currentHoveredSocket)
            {
                if (_currentHoveredSocket != null)
                    _currentHoveredSocket.SetHovered(false);
                _currentHoveredSocket = socket;
                if (_currentHoveredSocket != null)
                    _currentHoveredSocket.SetHovered(true);
            }
        }

        private void ClearHoverFeedback()
        {
            if (_currentHoveredSocket != null)
            {
                _currentHoveredSocket.SetHovered(false);
                _currentHoveredSocket = null;
            }
        }

        private static float NormalizePitch(float angle)
        {
            if (angle > 180f) angle -= 360f;
            return angle;
        }
    }
}

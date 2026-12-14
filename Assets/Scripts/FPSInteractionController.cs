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
    /// - Clavier PC : ZQSD/WASD (deplacement), Espace (saut), Fleches directionnelles + Souris (camera -85/+85 deg),
    ///   E (interagir / ramasser / utiliser outil), A (fermer / poser / ranger), Molette (pivoter 45 deg), Tab (Quest Book).
    /// - Regle stricte Single-Hand : un seul outil ou objet en main a la fois (aucun inventaire cache 1-4).
    /// - Manette PS5 DualSense native & controles tactiles mobiles iPhone 16e Safari iOS.
    /// </summary>
    [RequireComponent(typeof(CharacterController))]
    public class FPSInteractionController : MonoBehaviour
    {
        [Header("References Camera & Points d'accroche")]
        public Transform cameraPivot;
        public Camera playerCamera;
        public Transform handHoldPoint;
        public Transform toolHoldPoint;

        [Header("Deplacement & Camera FPS")]
        [SerializeField] private float moveSpeed = 3.6f;
        [SerializeField] private float jumpHeight = 1.15f;
        [SerializeField] private float gravity = -18f;
        public float mouseSensitivity = 0.14f;
        public float keyboardLookSpeed = 115f;
        [SerializeField] private float gamepadLookSpeed = 145f;

        [Header("Manipulation Physique")]
        [SerializeField] private float interactDistance = 4.2f;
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
        public FPSHandsAttachment handsAttachment;
        public FPSHandGripController handGripController;

        public bool GameplayEnabled { get; private set; }
        public PowerDrillTool EquippedTool { get; private set; }
        public TraficKeyCardItem HeldKeyCard { get; private set; }
        public GameObject HeldObject => _heldRb != null ? _heldRb.gameObject : null;
        public bool IsHoldingObject => _heldRb != null;
        public Rigidbody HeldRigidbody => _heldRb;
        public BricoShoppingCart PushedCart { get; set; }
        public bool HasAnythingInHand => _heldRb != null || EquippedTool != null || HeldKeyCard != null || PushedCart != null;
        public Collider CurrentHitCollider => _lastHasHit ? _lastHit.collider : null;
        public InteractionContextInfo CurrentContext { get; private set; }

        /// <summary>
        /// Touche A sur clavier AZERTY (touche physique top-left Key.Q dans Unity Input System,
        /// sans aucun conflit avec ZQSD ni WASD). Utilisee pour Fermer / Ranger / Poser.
        /// </summary>
        public static bool IsCloseOrDropKeyPressed()
        {
            Keyboard kb = Keyboard.current;
            return kb != null && kb.qKey.wasPressedThisFrame;
        }

        private PowerDrillTool _stowedToolForBook;
        private TraficKeyCardItem _stowedCardForBook;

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
        private SupermarketItem _currentHoveredSuperItem;
        private RaycastHit _lastHit;
        private bool _lastHasHit;

        // Suivi des gachettes analogiques DualSense (front montant)
        private bool _prevR2Pressed;
        private bool _prevL2Pressed;

        private void Awake()
        {
            _cc = GetComponent<CharacterController>();
            if (handsAttachment == null) handsAttachment = GetComponent<FPSHandsAttachment>();
            if (GetComponent<OutOfBoundsSafety>() == null && FindAnyObjectByType<OutOfBoundsSafety>() == null)
                gameObject.AddComponent<OutOfBoundsSafety>();
            if (GetComponent<ToolFloorCollisionFix>() == null && FindAnyObjectByType<ToolFloorCollisionFix>() == null)
                gameObject.AddComponent<ToolFloorCollisionFix>();
            if (GetComponent<TopRightStepTrackerHUD>() == null && FindAnyObjectByType<TopRightStepTrackerHUD>() == null)
                gameObject.AddComponent<TopRightStepTrackerHUD>();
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
            // Si on vise une machine/caisse en tenant un objet, on interagit directement avec elle
            if (_heldRb != null && _lastHasHit && TryInteractWithMachine(_lastHit.collider))
                return;
            // Si on tient un produit alimentaire paye, E / bouton tactile le consomme pour +NRJ & Boost Atelier
            if (_heldRb != null && _heldRb.TryGetComponent<SupermarketItem>(out SupermarketItem paidFood) && paidFood.isPaid)
            {
                paidFood.ConsumeIfPaid(this);
                return;
            }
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
            if (handGripController != null) handGripController.SetHeldYawOffset(_heldYawOffset);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, _heldRb.position, 0.25f);
        }

        /// <summary>
        /// Rotation exacte de +90 deg (touche R sur PC ou bouton tactile "PIVOTER 90 deg" sur iPhone 16e)
        /// pour aligner instantanement une piece taillee sur la surface de contact verte.
        /// </summary>
        public void TriggerRotateHeldPiece90()
        {
            if (!GameplayEnabled) return;

            // Si aucun objet en main : fait pivoter de 90° la piece posee sur Atelier_Etabli_Faconnage_Manuel (axes X / Z / Y)!
            if (_heldRb == null)
            {
                if (ManualCraftingBench.Instance != null
                    && Vector3.Distance(transform.position, ManualCraftingBench.Instance.transform.position) <= 3.10f)
                {
                    VoxelToolProcessor.RotateWoodOnManualBench(ManualCraftingBench.Instance);
                }
                return;
            }

            _heldYawOffset = Mathf.Repeat(_heldYawOffset + 90f, 360f);
            if (handGripController != null) handGripController.SetHeldYawOffset(_heldYawOffset);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, _heldRb.position, 0.32f);
        }

        /// <summary>
        /// Regle Single-Hand : repose proprement l'outil ou l'objet actuellement en main
        /// (sur un panneau mural vise, dans un tiroir ouvert, ou pose sur la surface devant le joueur).
        /// </summary>
        public void DropOrStowCurrentHandItem()
        {
            if (!GameplayEnabled) return;

            // 1. Si on tient une piece de bois, une boite ou un meuble
            if (_heldRb != null)
            {
                if (_lastHasHit && _lastHit.collider != null)
                {
                    ShadowBoardSlot slot = _lastHit.collider.GetComponentInParent<ShadowBoardSlot>();
                    if (slot != null && !slot.IsOccupied && slot.Interact(this, _heldWood, "drop"))
                        return;

                    ToolChestDrawer drawer = _lastHit.collider.GetComponentInParent<ToolChestDrawer>();
                    if (drawer != null && drawer.IsOpen && _heldWood == null && drawer.TryStoreSmallItem(this, _heldRb.gameObject))
                        return;
                }

                ReleaseHeldObject();
                return;
            }

            // 2. Si on tient la carte de demarrage du Renault Trafic
            if (HeldKeyCard != null)
            {
                PlaceHeldKeyCard();
                return;
            }

            // 3. Si on tient un outil en main
            if (EquippedTool != null)
            {
                PlaceOrDockEquippedTool();
            }
        }

        public bool TryPickUpKeyCard(TraficKeyCardItem card)
        {
            if (card == null || card.IsHeldInHand || card.IsInsertedInVehicle) return false;
            if (HasAnythingInHand)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.35f);
                return false;
            }
            HeldKeyCard = card;
            Transform targetSocket = handGripController != null && handGripController.RightSocket != null
                ? handGripController.RightSocket
                : (toolHoldPoint != null ? toolHoldPoint : handHoldPoint);
            card.PickUpToHand(targetSocket);
            if (handGripController != null) handGripController.GripCard(card.transform);
            return true;
        }

        public void TakeKeyCardDirectly(TraficKeyCardItem card)
        {
            if (card == null) return;
            HeldKeyCard = card;
            Transform targetSocket = handGripController != null && handGripController.RightSocket != null
                ? handGripController.RightSocket
                : (toolHoldPoint != null ? toolHoldPoint : handHoldPoint);
            card.PickUpToHand(targetSocket);
            if (handGripController != null) handGripController.GripCard(card.transform);
        }

        public TraficKeyCardItem ReleaseKeyCardForSlot()
        {
            TraficKeyCardItem c = HeldKeyCard;
            HeldKeyCard = null;
            return c;
        }

        private void PlaceHeldKeyCard()
        {
            if (HeldKeyCard == null) return;
            TraficKeyCardItem card = HeldKeyCard;
            HeldKeyCard = null;

            Vector3 placePos;
            if (_lastHasHit && _lastHit.collider != null && !_lastHit.collider.isTrigger && _lastHit.normal.y > 0.45f)
            {
                placePos = _lastHit.point + Vector3.up * 0.015f;
            }
            else
            {
                Vector3 dropOrigin = playerCamera != null
                    ? playerCamera.transform.position + transform.forward * 0.75f
                    : transform.position + transform.forward * 0.75f + Vector3.up * 1.0f;
                placePos = dropOrigin;
                if (Physics.Raycast(dropOrigin + Vector3.up * 0.25f, Vector3.down, out RaycastHit downHit, 2.5f, ~0, QueryTriggerInteraction.Ignore))
                    placePos = downHit.point + Vector3.up * 0.015f;
            }
            card.PlaceInWorld(placePos, Quaternion.Euler(0f, transform.eulerAngles.y, 0f));
        }

        public void DockEquippedToolOnSlot(ShadowBoardSlot slot)
        {
            if (EquippedTool == null) return;
            PowerDrillTool tool = EquippedTool;
            EquippedTool = null;
            tool.DockOnShadowSlot(slot);
        }

        public void DetachEquippedToolForStorage(PowerDrillTool tool)
        {
            if (EquippedTool == tool)
                EquippedTool = null;
        }

        private void PlaceOrDockEquippedTool()
        {
            if (EquippedTool == null) return;
            PowerDrillTool tool = EquippedTool;

            if (_lastHasHit && _lastHit.collider != null)
            {
                // Priorite 1 : Panneau mural ShadowBoard compatible
                ShadowBoardSlot slot = _lastHit.collider.GetComponentInParent<ShadowBoardSlot>();
                if (slot != null && !slot.IsOccupied && slot.expectedToolType == tool.toolType)
                {
                    DockEquippedToolOnSlot(slot);
                    return;
                }

                // Priorite 2 : Tiroir ouvert de la servante metallique
                ToolChestDrawer drawer = _lastHit.collider.GetComponentInParent<ToolChestDrawer>();
                if (drawer != null && drawer.IsOpen && drawer.TryStoreTool(this, tool))
                    return;
            }

            // Priorite 3 & 4 : Pose securisee par Raycast sur support (etabli/table/comptoir) OU sol/terrain exterieur
            // via FPSHandGripController.DropOrPlaceHeldItem (echelle d'origine, SetActive(true), anti-mur & anti-chute)!
            EquippedTool = null;
            if (handGripController != null)
            {
                handGripController.DropOrPlaceHeldItem(tool);
            }
            else
            {
                Vector3 fallbackPos = transform.position + transform.forward * 0.75f + Vector3.up * 0.25f;
                if (Physics.Raycast(fallbackPos + Vector3.up * 0.5f, Vector3.down, out RaycastHit downHit, 12f, ~0, QueryTriggerInteraction.Ignore))
                    fallbackPos = downHit.point + Vector3.up * 0.05f;
                tool.PlaceAtWorldPose(fallbackPos, Quaternion.Euler(0f, transform.eulerAngles.y + 180f, 0f));
            }
        }

        /// <summary>
        /// Range temporairement l'outil tenu a la ceinture (ou pose l'objet tenu) avant d'ouvrir le QuestBook_Physique,
        /// afin que le joueur ne tienne jamais deux objets simultanement.
        /// </summary>
        public void TemporarilyStowHandForQuestBook()
        {
            if (_heldRb != null)
                ReleaseHeldObject();

            if (EquippedTool != null)
            {
                _stowedToolForBook = EquippedTool;
                _stowedToolForBook.SetTemporarilyStowedForBook(true);
            }

            if (HeldKeyCard != null)
            {
                _stowedCardForBook = HeldKeyCard;
                _stowedCardForBook.gameObject.SetActive(false);
            }
        }

        public void RestoreHandAfterQuestBook()
        {
            if (_stowedToolForBook != null)
            {
                _stowedToolForBook.SetTemporarilyStowedForBook(false);
                _stowedToolForBook = null;
            }
            if (_stowedCardForBook != null)
            {
                _stowedCardForBook.gameObject.SetActive(true);
                _stowedCardForBook = null;
            }
        }

        private void Update()
        {
            if (!GameplayEnabled) return;

            HandleLook();
            HandleMovement();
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

            // 2. Fleches directionnelles clavier PC (orientation fluide de la camera en plus de la souris)
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                float kbYaw = 0f;
                float kbPitch = 0f;
                if (kb.leftArrowKey.isPressed) kbYaw -= 1f;
                if (kb.rightArrowKey.isPressed) kbYaw += 1f;
                if (kb.upArrowKey.isPressed) kbPitch += 1f;
                if (kb.downArrowKey.isPressed) kbPitch -= 1f;

                if (Mathf.Abs(kbYaw) > 0.01f || Mathf.Abs(kbPitch) > 0.01f)
                {
                    yaw += kbYaw * keyboardLookSpeed * Time.deltaTime;
                    pitchDelta += kbPitch * keyboardLookSpeed * Time.deltaTime;
                }
            }

            // 3. Glisser sur la moitie droite de l'ecran tactile (iPhone 16e Safari iOS)
            if (_pendingTouchLookDelta.sqrMagnitude > 0.0001f)
            {
                float touchSens = mouseSensitivity * 1.45f;
                yaw += _pendingTouchLookDelta.x * touchSens;
                pitchDelta += _pendingTouchLookDelta.y * touchSens;
                _pendingTouchLookDelta = Vector2.zero;
            }

            // 4. Stick droit manette PS5 DualSense / Gamepad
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
                _pitch = Mathf.Clamp(_pitch - pitchDelta, -85f, 85f);
                cameraPivot.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            }
        }

        private void HandleMovement()
        {
            float x = 0f;
            float z = 0f;
            bool jumpPressed = false;

            // 1. Clavier ZQSD (AZERTY) et WASD (QWERTY) uniquement + Espace (les fleches pilotent la camera)
            if (Keyboard.current != null)
            {
                if (Keyboard.current.wKey.isPressed) z += 1f;
                if (Keyboard.current.sKey.isPressed) z -= 1f;
                if (Keyboard.current.dKey.isPressed) x += 1f;
                if (Keyboard.current.aKey.isPressed) x -= 1f;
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

        /// <summary>
        /// Regle stricte Single-Hand : ne peut ramasser un outil que si les mains sont entierement libres.
        /// Pour changer d'outil, le joueur doit d'abord poser son outil actuel (touche A ou support mural/tiroir).
        /// </summary>
        public bool TryPickUpTool(PowerDrillTool target)
        {
            if (target == null || !target.isUnlocked || target.IsEquipped) return false;
            if (HasAnythingInHand)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.35f);
                return false;
            }

            EquippedTool = target;
            EquippedTool.gameObject.SetActive(true);
            Transform targetSocket = handGripController != null && handGripController.RightSocket != null
                ? handGripController.RightSocket
                : toolHoldPoint;
            EquippedTool.EquipTo(targetSocket);
            if (handGripController != null)
                handGripController.GripTool(EquippedTool);
            return true;
        }

        /// <summary>
        /// Conserve pour les tests automatises / equipement direct, tout en respectant Single-Hand.
        /// </summary>
        public void ToggleEquipTool(WorkshopToolType type)
        {
            if (EquippedTool != null && EquippedTool.toolType == type)
            {
                PlaceOrDockEquippedTool();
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

            TryPickUpTool(target);
        }

        private void HandleRaycastAndInteractions()
        {
            if (playerCamera == null) return;
            if (PlayerInteractionStateMachine.Instance != null && !PlayerInteractionStateMachine.Instance.IsFreeFPS)
                return;

            Ray ray = new Ray(playerCamera.transform.position, playerCamera.transform.forward);
            _lastHasHit = Physics.Raycast(ray, out _lastHit, interactDistance, ~0, QueryTriggerInteraction.Collide);

            UpdateHoverFeedback(_lastHasHit ? _lastHit.collider : null);
            UpdateInteractionContext(_lastHasHit ? _lastHit.collider : null);

            if (_heldWood != null)
                _heldWood.UpdateSnapPreview();

            // Separation stricte des commandes PC :
            // - E = PRENDRE / POSER / INTERAGIR
            // - A = LACHER / QUITTER
            // - F ou Clic gauche (PC) / Bouton tactile TRAVAILLER (iPhone 16e) = ACTIONNER L'OUTIL EN MAIN!
            bool pointerOverHud = false;
            if (Mouse.current != null && MobileWoodworkingHUD.Instance != null)
                pointerOverHud = MobileWoodworkingHUD.Instance.IsScreenPointOverAnyActiveButton(Mouse.current.position.ReadValue());

            bool mouseLeftPressed = !pointerOverHud && Mouse.current != null && Mouse.current.leftButton.wasPressedThisFrame;
            bool mouseLeftHeld = !pointerOverHud && Mouse.current != null && Mouse.current.leftButton.isPressed;
            bool mouseRightPressed = !TouchModeActive && Mouse.current != null && Mouse.current.rightButton.wasPressedThisFrame;

            Keyboard kb = Keyboard.current;
            bool keyEPressed = kb != null && kb.eKey.wasPressedThisFrame;
            bool keyFPressed = kb != null && kb.fKey.wasPressedThisFrame;
            bool keyFHeld = kb != null && kb.fKey.isPressed;
            bool keyADropPressed = IsCloseOrDropKeyPressed();

            Gamepad gp = Gamepad.current;
            bool r2Down = gp != null && gp.rightTrigger.ReadValue() > 0.5f;
            bool l2Down = gp != null && gp.leftTrigger.ReadValue() > 0.5f;
            bool gpPrimaryPressed = r2Down && !_prevR2Pressed;
            bool gpReleasePressed = (l2Down && !_prevL2Pressed) || (gp != null && gp.buttonEast.wasPressedThisFrame);
            _prevR2Pressed = r2Down;
            _prevL2Pressed = l2Down;

            bool hudWorkHeld = MobileWoodworkingHUD.Instance != null && MobileWoodworkingHUD.Instance.IsWorkButtonHeld;
            bool workPressed = keyFPressed || (EquippedTool != null && mouseLeftPressed) || (EquippedTool != null && gpPrimaryPressed);
            bool workHeld = keyFHeld || mouseLeftHeld || r2Down || _touchToolUseHeld || hudWorkHeld;
            bool interactPressed = keyEPressed || (EquippedTool == null && (mouseLeftPressed || gpPrimaryPressed));
            bool dropOrReleasePressed = keyADropPressed || mouseRightPressed || gpReleasePressed;

            if (dropOrReleasePressed)
            {
                if (HasAnythingInHand)
                {
                    if (PushedCart != null)
                    {
                        PushedCart.SetPushed(this, false);
                        return;
                    }
                    DropOrStowCurrentHandItem();
                    return;
                }
                else if (_lastHasHit && _lastHit.collider != null)
                {
                    SelfCheckoutOS targetOs = _lastHit.collider.GetComponentInParent<SelfCheckoutOS>();
                    if (targetOs != null && targetOs.CurrentState != CheckoutOSState.VEILLE)
                    {
                        targetOs.CancelAndResetSession();
                        return;
                    }
                }
            }

            // 1. Touche [E] (PC) / Bouton PRENDRE-POSER : prendre, poser plan/bois, ouvrir portes/imprimante
            if (interactPressed)
            {
                if (TryPrimaryPressAction(_lastHasHit, _lastHit))
                    return;
            }

            // 2. Touche [F] / Clic gauche (PC) / Bouton tactile TRAVAILLER (iPhone 16e) : actionner l'outil tenu en main!
            if (EquippedTool != null && _heldRb == null)
            {
                if (workPressed || workHeld)
                {
                    PlayerInteractionStateMachine.Instance?.MarkWorkActionHandledThisFrame();
                    if (ProcessToolWorkAction(workPressed, Time.deltaTime))
                        return;
                }
                else
                {
                    ManualCraftingBench.Instance?.StopWorking();
                    if (EquippedTool.IsOperating)
                        EquippedTool.StopOperating();
                    if (EquippedTool.toolType == WorkshopToolType.Pinceau)
                        EquippedTool.GetComponent<VarnishingTool>()?.ResetBrushPose();
                }
            }
        }

        /// <summary>
        /// Indique si le joueur tient un outil en main face a un etabli (Atelier_Etabli_Faconnage_Manuel
        /// ou Atelier_Table_Montage_Etabli) -> affiche le bouton tactile orange/dore "TRAVAILLER" sur iPhone 16e!
        /// </summary>
        public bool IsFacingWorkbenchWithTool()
        {
            if (EquippedTool == null || _heldRb != null) return false;

            if (_lastHasHit && _lastHit.collider != null)
            {
                if (_lastHit.collider.GetComponentInParent<ManualCraftingBench>() != null) return true;
                if (_lastHit.collider.GetComponentInParent<ProgressiveFurnitureBuilder>() != null) return true;
                if (_lastHit.collider.GetComponentInParent<WoodCraftPiece>() != null) return true;
            }

            if (ManualCraftingBench.Instance != null
                && Vector3.Distance(transform.position, ManualCraftingBench.Instance.transform.position) <= 2.85f)
                return true;

            if (ProgressiveFurnitureBuilder.Instance != null
                && Vector3.Distance(transform.position, ProgressiveFurnitureBuilder.Instance.transform.position) <= 2.85f)
                return true;

            return false;
        }

        /// <summary>
        /// Execute l'action de travail de l'outil tenu en main ([F] / Clic gauche / bouton tactile TRAVAILLER).
        /// </summary>
        public bool ProcessToolWorkAction(bool justPressed, float dt)
        {
            if (EquippedTool == null || _heldRb != null) return false;
            WorkshopToolType tt = EquippedTool.toolType;

            // A. Outils manuels (Scie a main, Rabot, Ciseau, Perceuse) sur Atelier_Etabli_Faconnage_Manuel!
            //    Relai automatique : si le joueur vise le plateau de l'etabli OU le VoxelWoodBlock pose dessus
            //    (ou se tient devant l'etabli), redirige immediatement vers ManualWorkbenchSlot.CurrentWorkpiece!
            if (ManualCraftingBench.IsManualCraftingTool(tt) && ManualCraftingBench.Instance != null)
            {
                bool aimingBenchOrWood = _lastHasHit && _lastHit.collider != null && (
                    _lastHit.collider.GetComponentInParent<ManualCraftingBench>() != null
                    || _lastHit.collider.GetComponentInParent<ManualWorkbenchSlot>() != null
                    || _lastHit.collider.GetComponentInParent<VoxelWoodBlock>() != null
                    || _lastHit.collider.GetComponentInParent<WoodCraftPiece>() != null);
                bool nearBench = Vector3.Distance(transform.position, ManualCraftingBench.Instance.transform.position) <= 3.60f;

                if (aimingBenchOrWood || nearBench)
                {
                    if (ManualWorkbenchSlot.Instance != null && ManualWorkbenchSlot.Instance.TryRelayWorkAction(this, tt, justPressed, dt))
                        return true;
                    if (ManualCraftingBench.Instance.WorkHeldToolContinuous(this, tt, dt, justPressed))
                        return true;
                }
            }

            // B. Fixation (Colle, Visseuse, Tournevis, Marteau) sur Atelier_Table_Montage_Etabli en etat AwaitingFastening!
            if ((tt == WorkshopToolType.Colle || tt == WorkshopToolType.Visseuse || tt == WorkshopToolType.Tournevis || tt == WorkshopToolType.Marteau)
                && ProgressiveFurnitureBuilder.Instance != null
                && ProgressiveFurnitureBuilder.Instance.CurrentState == ProgressiveStepState.AwaitingFastening)
            {
                bool nearTable = Vector3.Distance(transform.position, ProgressiveFurnitureBuilder.Instance.transform.position) <= 3.10f;
                if (nearTable && ProgressiveFurnitureBuilder.Instance.TryFastenCurrentPiece(this, tt))
                    return true;
            }

            // C. Tracage libre au crayon (Equerre_Menuisier) sur impulsion F / Clic gauche
            if (tt == WorkshopToolType.Tracage && justPressed && _lastHasHit && _lastHit.collider != null)
            {
                WoodCraftPiece wMark = _lastHit.collider.GetComponentInParent<WoodCraftPiece>();
                if (wMark != null && !wMark.IsSnapped)
                {
                    if (BlueprintWoodTracer.Instance != null)
                    {
                        Vector3 cutNorm = Vector3.ProjectOnPlane(transform.right, Vector3.up);
                        if (cutNorm.sqrMagnitude < 0.01f) cutNorm = wMark.transform.right;
                        BlueprintWoodTracer.Instance.TraceFreeCutLine(wMark, _lastHit.point, cutNorm.normalized);
                    }
                    MarkingTool mt = EquippedTool.GetComponent<MarkingTool>();
                    if (mt != null) mt.MarkWoodPiece(wMark);
                    handsAttachment?.TriggerToolAction(WorkshopToolType.Tracage);
                    return true;
                }
            }

            // D. Pinceau de vernis & Visseuse / Perceuse sur ScrewSocket
            if (tt == WorkshopToolType.Pinceau)
            {
                FinishedFurniture furn = _lastHasHit ? _lastHit.collider.GetComponentInParent<FinishedFurniture>() : null;
                VarnishingTool vt = EquippedTool.GetComponent<VarnishingTool>();
                if (vt != null && furn != null && vt.IsLoadedWithVarnish)
                {
                    vt.ApplyVarnishContinuous(furn, dt);
                    return true;
                }
            }
            else if (tt == WorkshopToolType.Visseuse || tt == WorkshopToolType.Perceuse || tt == WorkshopToolType.Tournevis)
            {
                ScrewSocket targetSocket = _lastHasHit ? _lastHit.collider.GetComponentInParent<ScrewSocket>() : null;
                EquippedTool.UseToolContinuous(targetSocket, dt);
                return true;
            }
            else if (justPressed && (tt == WorkshopToolType.Marteau || ManualCraftingBench.IsManualCraftingTool(tt)))
            {
                EquippedTool.TriggerHammerSwing();
                handViewModel?.TriggerActionPulse(tt);
                handsAttachment?.TriggerToolAction(tt);
                return true;
            }

            return false;
        }

        private bool TryPrimaryPressAction(bool hasHit, RaycastHit hit)
        {
            // -1. Priorite absolue : clic/E exact sur un bouton individuel DiegeticUI de l'imprimante a plans!
            if (BlueprintPrinterRaycast.Instance != null && BlueprintPrinterRaycast.Instance.HoveredButton != null)
            {
                if (BlueprintPrinterRaycast.Instance.TryActivateHoveredButton())
                    return true;
            }

            // 0. Interaction avec les machines / caisses / rayons (mains libres OU avec objet/panier en main!)
            if (hasHit && TryInteractWithMachine(hit.collider))
                return true;

            // 0a. Consommation directe d'un produit alimentaire paye tenu en main (E)
            if (_heldRb != null && _heldRb.TryGetComponent<SupermarketItem>(out SupermarketItem paidFood) && paidFood.isPaid)
            {
                return paidFood.ConsumeIfPaid(this);
            }

            if (_heldRb == null && hasHit)
            {
                // 0b. Actions des nouveaux outils de precision / finition (Tracage, Colle, Serre-Joint, Pinceau)
                if (EquippedTool != null)
                {
                    if (EquippedTool.toolType == WorkshopToolType.Tracage)
                    {
                        WoodCraftPiece wMark = hit.collider.GetComponentInParent<WoodCraftPiece>();
                        if (wMark != null && !wMark.IsSnapped)
                        {
                            // Mode Libre (ou gabarit) : trace une ligne en pointilles rouge vif directement a plat sur la planche!
                            if (BlueprintWoodTracer.Instance != null)
                            {
                                Vector3 cutNorm = Vector3.ProjectOnPlane(transform.right, Vector3.up);
                                if (cutNorm.sqrMagnitude < 0.01f) cutNorm = wMark.transform.right;
                                BlueprintWoodTracer.Instance.TraceFreeCutLine(wMark, hit.point, cutNorm.normalized);
                            }
                            MarkingTool mt = EquippedTool.GetComponent<MarkingTool>();
                            if (mt != null) mt.MarkWoodPiece(wMark);
                            handsAttachment?.TriggerToolAction(WorkshopToolType.Tracage);
                            return true;
                        }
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
                        if (wManual != null && !wManual.IsSnapped)
                        {
                            // Si un trace rouge Made by Hand est imprime sur cette planche brute -> ouvre le Zoom Camera Machine/Etabli!
                            if (!wManual.isCraftedPiece && !wManual.isWoodScrap
                                && BlueprintWoodTracer.Instance != null
                                && BlueprintWoodTracer.Instance.HasActiveTrace
                                && BlueprintWoodTracer.Instance.TracedWood == wManual
                                && WorkstationCameraFocus.Instance != null)
                            {
                                string toolTitle = EquippedTool.toolType == WorkshopToolType.ScieAMain
                                    ? "SCIE A MAIN — COUPE GUIDEE"
                                    : (EquippedTool.toolType == WorkshopToolType.RabotBois ? "RABOT — FACONNAGE GUIDE" : "CISEAU — SCULPTURE GUIDEE");
                                if (PlayerInteractionStateMachine.Instance != null)
                                    PlayerInteractionStateMachine.Instance.RequestEnterWorkstationZoom(wManual, toolTitle);
                                else
                                    WorkstationCameraFocus.Instance.EnterFocus(wManual, toolTitle);
                                return true;
                            }

                            if (EquippedTool.TriggerManualWoodworkAction(wManual, demiPlanchePrefab, demiPoutrePrefab))
                            {
                                EquippedTool.TriggerHammerSwing();
                                handViewModel?.TriggerActionPulse(EquippedTool.toolType);
                                handsAttachment?.TriggerToolAction(EquippedTool.toolType);
                                return true;
                            }
                        }
                        if (EquippedTool.toolType == WorkshopToolType.CiseauBois)
                        {
                            ScrewSocket sPre = hit.collider.GetComponentInParent<ScrewSocket>();
                            if (sPre != null && sPre.NeedsPreDrill)
                            {
                                EquippedTool.TriggerHammerSwing();
                                handViewModel?.TriggerActionPulse(WorkshopToolType.CiseauBois);
                                handsAttachment?.TriggerToolAction(WorkshopToolType.CiseauBois);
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

                TraficKeyCardItem keyCard = hit.collider.GetComponentInParent<TraficKeyCardItem>();
                if (keyCard != null && !keyCard.IsHeldInHand && !keyCard.IsInsertedInVehicle)
                {
                    TryPickUpKeyCard(keyCard);
                    return true;
                }

                PowerDrillTool benchTool = hit.collider.GetComponentInParent<PowerDrillTool>();
                if (benchTool != null && !benchTool.IsEquipped)
                {
                    TryPickUpTool(benchTool);
                    return true;
                }

                // Regle Single-Hand : on ne peut attraper une piece de bois/boite/meuble que mains vides (aucun outil ni carte en main)
                if (EquippedTool == null && HeldKeyCard == null)
                {
                    WoodCraftPiece wood = hit.collider.GetComponentInParent<WoodCraftPiece>();
                    if (wood != null && !wood.IsSnapped)
                    {
                        // Si la planche brute est posee sur l'etabli/machine avec son trace rouge imprime -> lance le zoom coupe fluide!
                        if (!wood.isCraftedPiece && !wood.isWoodScrap
                            && BlueprintWoodTracer.Instance != null
                            && BlueprintWoodTracer.Instance.HasActiveTrace
                            && BlueprintWoodTracer.Instance.TracedWood == wood
                            && WorkstationCameraFocus.Instance != null)
                        {
                            if (PlayerInteractionStateMachine.Instance != null)
                                PlayerInteractionStateMachine.Instance.RequestEnterWorkstationZoom(wood, "ETABLI — COUPE GUIDEE");
                            else
                                WorkstationCameraFocus.Instance.EnterFocus(wood, "ETABLI — COUPE GUIDEE");
                            return true;
                        }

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

                    BricoMerchandiseItem merch = hit.collider.GetComponentInParent<BricoMerchandiseItem>();
                    if (merch != null && merch.Rb != null && !merch.IsInCart)
                    {
                        GrabRigidbody(merch.Rb, merch.GetComponent<WoodCraftPiece>());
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

            // Priorite absolue sur le bouton individuel DiegeticUI survole de l'imprimante a plans!
            if (BlueprintPrinterRaycast.Instance != null && BlueprintPrinterRaycast.Instance.HoveredButton != null)
            {
                info.CanGrabOrInteract = true;
                info.PrimaryActionLabel = BlueprintPrinterRaycast.Instance.GetHoveredLabel();
                CurrentContext = info;
                return;
            }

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
                if (_heldRb.TryGetComponent<SupermarketItem>(out SupermarketItem heldFood) && heldFood.isPaid)
                    info.PrimaryActionLabel = $"MANGER / BOIRE {heldFood.itemName} (+{Mathf.RoundToInt(heldFood.energyRestore)} NRJ)";
                else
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
                        if (w != null && !w.IsSnapped)
                        {
                            info.CanGrabOrInteract = true;
                            info.PrimaryActionLabel = "TRACER COUPE ROUGE [E]";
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
                            bool hasRedTrace = !w.isCraftedPiece && !w.isWoodScrap
                                && BlueprintWoodTracer.Instance != null
                                && BlueprintWoodTracer.Instance.HasActiveTrace
                                && BlueprintWoodTracer.Instance.TracedWood == w;
                            info.PrimaryActionLabel = hasRedTrace
                                ? "FACONNER — COUPE GUIDEE [E]"
                                : (EquippedTool.toolType == WorkshopToolType.ScieAMain
                                    ? "SCIER A MAIN"
                                    : (EquippedTool.toolType == WorkshopToolType.RabotBois ? "RABOTER A MAIN" : "SCULPTER / CISEAU"));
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
                    else if (col.GetComponentInParent<TraficKeyCardItem>() is TraficKeyCardItem kc && !kc.IsHeldInHand && !kc.IsInsertedInVehicle)
                    {
                        info.CanGrabOrInteract = true;
                        info.PrimaryActionLabel = HasAnythingInHand ? "MAINS PLEINES (A POSER)" : "PRENDRE CARTE TRAFIC (E)";
                    }
                    else if (col.GetComponentInParent<PowerDrillTool>() is PowerDrillTool t && !t.IsEquipped)
                    {
                        info.CanGrabOrInteract = true;
                        info.PrimaryActionLabel = HasAnythingInHand ? "MAINS PLEINES (A POSER)" : "PRENDRE (E)";
                    }
                    else if (col.GetComponentInParent<WoodCraftPiece>() is WoodCraftPiece w && !w.IsSnapped)
                    {
                        info.CanGrabOrInteract = true;
                        bool hasRedTrace = !w.isCraftedPiece && !w.isWoodScrap
                            && BlueprintWoodTracer.Instance != null
                            && BlueprintWoodTracer.Instance.HasActiveTrace
                            && BlueprintWoodTracer.Instance.TracedWood == w;
                        if (HasAnythingInHand)
                            info.PrimaryActionLabel = "MAINS PLEINES (A POSER)";
                        else if (hasRedTrace)
                            info.PrimaryActionLabel = "FACONNER — ZOOM COUPE GUIDEE [E]";
                        else
                            info.PrimaryActionLabel = w.isWoodScrap ? "ATTRAPER CHUTE DE BOIS (E)" : "ATTRAPER (E)";
                    }
                    else if (col.GetComponentInParent<ScrewBoxInteractable>() != null
                          || (col.GetComponentInParent<FinishedFurniture>() is FinishedFurniture f && !f.isDelivered)
                          || (col.GetComponentInParent<BricoMerchandiseItem>() is BricoMerchandiseItem m && !m.IsInCart))
                    {
                        info.CanGrabOrInteract = true;
                        info.PrimaryActionLabel = HasAnythingInHand ? "MAINS PLEINES (A POSER)" : "ATTRAPER (E)";
                    }
                }
            }

            CurrentContext = info;
        }

        private void HandleHeldObjectRotationInput()
        {
            if (_heldRb == null) return;

            if (Keyboard.current != null && Keyboard.current.rKey.wasPressedThisFrame)
                TriggerRotateHeldPiece90();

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

        public void PublicGrabRigidbody(Rigidbody rb, WoodCraftPiece wood = null)
        {
            GrabRigidbody(rb, wood);
        }

        private void GrabRigidbody(Rigidbody rb, WoodCraftPiece wood)
        {
            if (rb == null || EquippedTool != null) return;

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

            _heldRb = rb;
            _heldWood = wood;
            if (wood != null)
            {
                wood.isHeld = true;
                // Libere IMMEDIATEMENT le slot de l'etabli de faconnage des qu'une piece est prise en main!
                ManualWorkbenchSlot.Instance?.NotifyPiecePickedUp(wood);
            }
            _heldPreviousUseGravity = rb.useGravity;
            _heldPreviousDamping = rb.linearDamping;
            _heldPreviousAngularDamping = rb.angularDamping;

            _heldYawOffset = Mathf.Round((rb.rotation.eulerAngles.y - transform.eulerAngles.y) / rotationStepDegrees) * rotationStepDegrees;
            _heldTargetRot = Quaternion.Euler(0f, transform.eulerAngles.y + _heldYawOffset, 0f);

            // PRISE PHYSIQUE REELLE DANS MAIN_DROITE_SOCKET (ZERO OBJET FLOTTANT DEVANT LA CAMERA !)
            if (handGripController == null) handGripController = GetComponent<FPSHandGripController>();
            bool grippedPhysically = handGripController != null && handGripController.GripRigidbody(rb, wood, _heldYawOffset);

            if (!grippedPhysically)
            {
                rb.isKinematic = false;
                rb.useGravity = false;
                rb.linearDamping = 10f;
                rb.angularDamping = 10f;
                rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                CharacterController playerCc = GetComponent<CharacterController>();
                if (playerCc != null)
                {
                    Collider[] heldCols = rb.GetComponentsInChildren<Collider>(true);
                    for (int i = 0; i < heldCols.Length; i++)
                        if (heldCols[i] != null) Physics.IgnoreCollision(heldCols[i], playerCc, true);
                }
                if (handHoldPoint != null)
                    rb.position = Vector3.Lerp(rb.position, handHoldPoint.position, 0.55f);
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, rb.position, 0.45f);
        }

        /// <summary>
        /// Vide uniquement les references de prise quand un support (pupitre / table de montage / machine)
        /// prend directement possession de l'objet sans le relacher au sol.
        /// </summary>
        public void ClearHeldReferenceOnly(GameObject target)
        {
            if (_heldRb != null && _heldRb.gameObject == target)
            {
                if (_heldWood != null) _heldWood.isHeld = false;
                _heldRb = null;
                _heldWood = null;
            }
        }

        public void ReleaseHeldObject()
        {
            if (_heldRb == null) return;

            WoodCraftPiece wood = _heldWood;
            Rigidbody rb = _heldRb;

            if (handGripController != null && handGripController.GrippedRigidbody == rb)
            {
                handGripController.ReleaseRigidbody(rb, dropInFront: true);
            }
            else
            {
                rb.useGravity = _heldPreviousUseGravity;
                rb.linearDamping = _heldPreviousDamping;
                rb.angularDamping = _heldPreviousAngularDamping;

                CharacterController playerCc = GetComponent<CharacterController>();
                if (playerCc != null)
                {
                    Collider[] heldCols = rb.GetComponentsInChildren<Collider>(true);
                    for (int i = 0; i < heldCols.Length; i++)
                        if (heldCols[i] != null) Physics.IgnoreCollision(heldCols[i], playerCc, false);
                }
            }

            if (_heldWood != null) _heldWood.isHeld = false;
            _heldRb = null;
            _heldWood = null;

            if (wood != null && wood.TryCommitSnap(screwPrefab))
                return;

            if (wood != null)
                wood.HideSnapPreview();

            // Si on pose un meuble fabrique a l'atelier dans l'une de ses maisons (ou sur sa terrasse), on stabilise et sauvegarde !
            FinishedFurniture placedFurn = rb != null ? rb.GetComponent<FinishedFurniture>() : null;
            if (placedFurn != null)
                PlayerHouseController.TryRegisterPlacedFurnitureInAnyHouse(placedFurn);

            QuestProgressTracker.Instance?.CheckPaidPlanksInWorkshopZone();
        }

        public void ReleaseIfHolding(GameObject target)
        {
            if (_heldRb != null && _heldRb.gameObject == target)
            {
                if (handGripController != null && handGripController.GrippedRigidbody == _heldRb)
                {
                    handGripController.DetachForPlacement(target);
                    ClearHeldReferenceOnly(target);
                }
                else
                {
                    ReleaseHeldObject();
                }
            }
        }

        private void UpdateHeldObjectPhysics()
        {
            if (_heldRb == null || playerCamera == null) return;
            // Lorsque FPSHandGripController parente directement l'objet a Main_Droite_Socket, AUCUNE physique flottante !
            if (handGripController != null && handGripController.GrippedRigidbody == _heldRb)
                return;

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

            SupermarketItem superItem = col != null ? col.GetComponentInParent<SupermarketItem>() : null;
            if (superItem != _currentHoveredSuperItem)
            {
                if (_currentHoveredSuperItem != null)
                    _currentHoveredSuperItem.SetHovered(false);
                _currentHoveredSuperItem = superItem;
                if (_currentHoveredSuperItem != null)
                    _currentHoveredSuperItem.SetHovered(true);
            }
        }

        private void ClearHoverFeedback()
        {
            if (_currentHoveredSocket != null)
            {
                _currentHoveredSocket.SetHovered(false);
                _currentHoveredSocket = null;
            }
            if (_currentHoveredSuperItem != null)
            {
                _currentHoveredSuperItem.SetHovered(false);
                _currentHoveredSuperItem = null;
            }
        }

        private static float NormalizePitch(float angle)
        {
            if (angle > 180f) angle -= 360f;
            return angle;
        }
    }
}

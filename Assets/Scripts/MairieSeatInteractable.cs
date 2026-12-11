using UnityEngine;
using UnityEngine.InputSystem;

namespace MenuiserieFPS
{
    /// <summary>
    /// Permet au joueur FPS de s'asseoir sur les canapes, fauteuils et chaises de la Mairie :
    /// - E (ou tap tactile iPhone 16e) : s'asseoir confortablement en gardant la vue libre.
    /// - A (touche Fermer / Se lever) ou Espace : se relever proprement devant le siege.
    /// </summary>
    public class MairieSeatInteractable : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static MairieSeatInteractable ActiveSeat { get; private set; }

        public string seatDisplayName = "CHAISE";
        public Vector3 seatLocalOffset = new Vector3(0f, 0.50f, 0f);
        public Vector3 standLocalOffset = new Vector3(0f, 0.05f, 0.85f);
        public Vector3 seatForwardLocal = new Vector3(0f, 0f, 1f);

        public bool IsPlayerSeated => _seatedPlayer != null;

        private FPSInteractionController _seatedPlayer;
        private Vector3 _savedPlayerPos;
        private float _yaw;
        private float _pitch;

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (IsPlayerSeated) return $"SE LEVER ({seatDisplayName}) [A]";
            return $"S'ASSEOIR — {seatDisplayName} [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null) return false;
            if (IsPlayerSeated)
            {
                StandUp();
                return true;
            }
            if (ActiveSeat != null && ActiveSeat != this)
                ActiveSeat.StandUp();

            SitDown(player);
            return true;
        }

        public void SitDown(FPSInteractionController player)
        {
            if (player == null) return;
            _seatedPlayer = player;
            ActiveSeat = this;
            _savedPlayerPos = player.transform.position;

            // Desactive temporairement le deplacement CharacterController tout en gardant la camera libre
            player.SetGameplayEnabled(false);
            CharacterController cc = player.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;

            Vector3 seatWorld = transform.TransformPoint(seatLocalOffset);
            Vector3 lookDir = transform.TransformDirection(seatForwardLocal);
            lookDir.y = 0f;
            if (lookDir.sqrMagnitude < 0.01f) lookDir = transform.forward;

            // Positionne le corps du joueur assis (cameraPivot est a +1.6m, donc on abaisse Y pour un oeil assis a +1.18m)
            player.transform.position = new Vector3(seatWorld.x, seatWorld.y - 0.55f, seatWorld.z);
            player.transform.rotation = Quaternion.LookRotation(lookDir.normalized, Vector3.up);
            _yaw = player.transform.eulerAngles.y;
            _pitch = 4f;
            if (player.playerCamera != null)
                player.playerCamera.transform.localRotation = Quaternion.Euler(_pitch, 0f, 0f);

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, seatWorld, 0.55f);
        }

        public void StandUp()
        {
            if (_seatedPlayer == null) return;
            FPSInteractionController p = _seatedPlayer;
            _seatedPlayer = null;
            if (ActiveSeat == this) ActiveSeat = null;

            Vector3 standPos = transform.TransformPoint(standLocalOffset);
            // Garde la hauteur du sol de la piece ou la position de depart securisee
            standPos.y = Mathf.Max(_savedPlayerPos.y, transform.position.y + 0.04f);

            CharacterController cc = p.GetComponent<CharacterController>();
            if (cc != null) cc.enabled = false;
            p.transform.position = standPos;
            if (cc != null) cc.enabled = true;
            p.SetGameplayEnabled(true);

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, standPos, 0.55f);
        }

        private void Update()
        {
            if (_seatedPlayer == null) return;

            // Regard libre assis (Souris + Fleches directionnelles)
            float dt = Time.deltaTime;
            float lookX = 0f, lookY = 0f;
            Keyboard kb = Keyboard.current;
            if (kb != null)
            {
                if (kb.leftArrowKey.isPressed) lookX -= _seatedPlayer.keyboardLookSpeed * dt;
                if (kb.rightArrowKey.isPressed) lookX += _seatedPlayer.keyboardLookSpeed * dt;
                if (kb.upArrowKey.isPressed) lookY += _seatedPlayer.keyboardLookSpeed * dt;
                if (kb.downArrowKey.isPressed) lookY -= _seatedPlayer.keyboardLookSpeed * dt;
            }
            Mouse mouse = Mouse.current;
            if (mouse != null && Cursor.lockState == CursorLockMode.Locked)
            {
                Vector2 md = mouse.delta.ReadValue();
                lookX += md.x * _seatedPlayer.mouseSensitivity;
                lookY += md.y * _seatedPlayer.mouseSensitivity;
            }
            if (Mathf.Abs(lookX) > 0.001f || Mathf.Abs(lookY) > 0.001f)
            {
                _yaw += lookX;
                _pitch = Mathf.Clamp(_pitch - lookY, -55f, 55f);
                _seatedPlayer.transform.rotation = Quaternion.Euler(0f, _yaw, 0f);
                if (_seatedPlayer.playerCamera != null)
                    _seatedPlayer.playerCamera.transform.localRotation = Quaternion.Euler(_pitch, 0f, 0f);
            }

            // A (touche Fermer/Se lever), Espace ou Echap pour se relever
            if (FPSInteractionController.IsCloseOrDropKeyPressed()
                || (kb != null && (kb.spaceKey.wasPressedThisFrame || kb.escapeKey.wasPressedThisFrame))
                || (Touchscreen.current != null && Touchscreen.current.primaryTouch.tapCount.ReadValue() >= 2))
            {
                StandUp();
            }
        }
    }
}

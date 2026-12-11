using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Porte battante sur charnieres (Armoire_Porte_G / Armoire_Porte_D) :
    /// permet au joueur d'ouvrir et fermer reellement les portes d'une armoire fabriquee.
    /// </summary>
    public class ArticulatedFurnitureDoor : MonoBehaviour, IWorkshopMachineInteractable
    {
        public float openAngleDegrees = -105f;
        public bool IsOpen { get; private set; }

        private Quaternion _closedRot;
        private float _lerp;

        private void Awake()
        {
            _closedRot = transform.localRotation;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            return IsOpen ? "FERMER PORTE ARMOIRE" : "OUVRIR PORTE ARMOIRE";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            ToggleDoor();
            return true;
        }

        public void ToggleDoor()
        {
            IsOpen = !IsOpen;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.55f);
        }

        private void Update()
        {
            float target = IsOpen ? 1f : 0f;
            if (Mathf.Abs(_lerp - target) < 0.001f) return;
            _lerp = Mathf.MoveTowards(_lerp, target, Time.deltaTime * 4.5f);
            transform.localRotation = _closedRot * Quaternion.Euler(0f, openAngleDegrees * _lerp, 0f);
        }
    }
}

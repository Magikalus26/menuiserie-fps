using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Porte battante interactive de batiment (Atelier, Boutique, Caravane, Mairie, Banque, Supermarche, Brico, 5 Maisons).
    /// S'ouvre et se ferme proprement sur sa charniere avec la touche E, clic gauche PC, tap iPhone 16e ou DualSense R2.
    /// Supporte les doubles portes synchronisees via pairedDoor.
    /// </summary>
    public class BuildingDoorInteractable : MonoBehaviour, IWorkshopMachineInteractable
    {
        public string doorLabel = "PORTE";
        public float openAngleY = 95f;
        public float animSpeed = 6.5f;
        public BuildingDoorInteractable pairedDoor;

        public bool IsOpen { get; private set; }

        private Quaternion _closedRot;
        private Quaternion _targetRot;
        private float _openLerp;

        private void Awake()
        {
            _closedRot = transform.localRotation;
            _targetRot = _closedRot;
            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            return IsOpen ? $"FERMER {doorLabel} (E)" : $"OUVRIR {doorLabel} (E)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            SetOpen(!IsOpen, propagateToPair: true);
            return true;
        }

        public void SetOpen(bool open, bool propagateToPair = true, bool immediate = false)
        {
            IsOpen = open;
            _targetRot = IsOpen ? _closedRot * Quaternion.Euler(0f, openAngleY, 0f) : _closedRot;

            if (immediate)
            {
                _openLerp = IsOpen ? 1f : 0f;
                transform.localRotation = _targetRot;
            }
            else if (propagateToPair)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip, transform.position, 0.7f);
            }

            if (propagateToPair && pairedDoor != null && pairedDoor.IsOpen != IsOpen)
                pairedDoor.SetOpen(IsOpen, propagateToPair: false, immediate: immediate);
        }

        private void Update()
        {
            float target = IsOpen ? 1f : 0f;
            if (Mathf.Abs(_openLerp - target) > 0.001f)
            {
                _openLerp = Mathf.MoveTowards(_openLerp, target, Time.deltaTime * animSpeed * 0.45f);
                float smooth = _openLerp * _openLerp * (3f - 2f * _openLerp);
                transform.localRotation = Quaternion.Slerp(_closedRot, _closedRot * Quaternion.Euler(0f, openAngleY, 0f), smooth);
            }
        }
    }
}

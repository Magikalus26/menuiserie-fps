using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Tiroir coulissant interactif sur les meubles fabriques (Commode 4 Tiroirs, Bureau d'Artisan).
    /// Zero Update() lorsque le tiroir est immobile (60 FPS iPhone 16e).
    /// </summary>
    public class ArticulatedFurnitureDrawer : MonoBehaviour, IWorkshopMachineInteractable
    {
        public Vector3 openLocalOffset = new Vector3(0f, 0f, -0.26f);
        public float slideSpeed = 7.5f;
        public string drawerLabel = "TIROIR";

        public bool IsOpen { get; private set; }

        private Vector3 _closedLocalPos;
        private bool _initialized;

        private void Awake()
        {
            _closedLocalPos = transform.localPosition;
            _initialized = true;
            enabled = false;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            return IsOpen ? $"FERMER {drawerLabel} [E]" : $"OUVRIR {drawerLabel} [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (!_initialized)
            {
                _closedLocalPos = transform.localPosition;
                _initialized = true;
            }
            IsOpen = !IsOpen;
            enabled = true;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.55f);
            return true;
        }

        private void Update()
        {
            Vector3 target = IsOpen ? _closedLocalPos + openLocalOffset : _closedLocalPos;
            transform.localPosition = Vector3.Lerp(transform.localPosition, target, Time.deltaTime * slideSpeed);
            if ((transform.localPosition - target).sqrMagnitude < 0.00001f)
            {
                transform.localPosition = target;
                enabled = false;
            }
        }
    }
}

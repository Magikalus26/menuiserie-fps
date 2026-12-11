using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Bouton ou organe physique cliquable individuellement sur les 4 automates de la Banque du Village :
    /// - Animation mecanique d'enfoncement (-0.004 m sur son axe local) + retour fluide.
    /// - BoxCollider elargi (padding +0.006 m sur chaque face) pour faciliter les appuis PC (E/clic) et iPhone 16e (doigt).
    /// - Transmet chaque pression a BankAutomatesOS.
    /// </summary>
    public class BankPhysicalButton : MonoBehaviour, IWorkshopMachineInteractable
    {
        public BankAutomatesOS bankOS;
        public string buttonId;
        public Vector3 pressLocalDir = new Vector3(0f, 0f, 1f);
        public float pressDepthMeters = 0.004f;
        public bool animateDepression = true;

        private Vector3 _restLocalPos;
        private float _pressAnimTimer;
        private Collider _col;

        private void Awake()
        {
            _restLocalPos = transform.localPosition;
            _col = GetComponent<Collider>();
            if (bankOS == null)
                bankOS = GetComponentInParent<BankAutomatesOS>();
        }

        private void Update()
        {
            if (!animateDepression) return;
            if (_pressAnimTimer > 0f)
                _pressAnimTimer = Mathf.Max(0f, _pressAnimTimer - Time.deltaTime);

            Vector3 target = _restLocalPos + (_pressAnimTimer > 0f ? pressLocalDir.normalized * pressDepthMeters : Vector3.zero);
            if ((transform.localPosition - target).sqrMagnitude > 0.0000001f)
                transform.localPosition = Vector3.Lerp(transform.localPosition, target, Time.deltaTime * 28f);
        }

        public void TriggerMechanicalPress()
        {
            if (!animateDepression) return;
            _pressAnimTimer = 0.14f;
            transform.localPosition = _restLocalPos + pressLocalDir.normalized * pressDepthMeters;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (bankOS == null) return buttonId;
            FPSInteractionController fps = UnityEngine.Object.FindAnyObjectByType<FPSInteractionController>();
            bool hasHit = TryGetScreenHitPoint(fps, out Vector3 hitPt);
            return bankOS.GetPhysicalButtonLabel(buttonId, fps, hasHit, hitPt);
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (bankOS == null) return false;
            TriggerMechanicalPress();
            bool hasHit = TryGetScreenHitPoint(player, out Vector3 hitPt);
            return bankOS.HandlePhysicalButtonPress(buttonId, player, hasHit, hitPt, transform.position);
        }

        private bool TryGetScreenHitPoint(FPSInteractionController fps, out Vector3 hitPoint)
        {
            hitPoint = transform.position;
            Camera cam = fps != null && fps.playerCamera != null ? fps.playerCamera : Camera.main;
            if (cam == null) return false;
            Ray ray = cam.ViewportPointToRay(new Vector3(0.5f, 0.5f, 0f));
            if (_col != null && _col.Raycast(ray, out RaycastHit h, 4.5f))
            {
                hitPoint = h.point;
                return true;
            }
            return false;
        }
    }
}

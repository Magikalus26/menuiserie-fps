using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Tiroir coulissant interactif de Servante_Metal_Tiroirs (Tiroir_1 a Tiroir_4).
    /// Glisse proprement par interpolation fluide (Lerp) au clic PC / tap iPhone 16e / R2 DualSense
    /// et permet de ranger ou reprendre de petits consommables dans les inserts en mousse bicolore.
    /// </summary>
    public class ToolChestDrawer : MonoBehaviour, IWorkshopMachineInteractable
    {
        [Header("Parametres de coulissement")]
        public string drawerLabel = "TIROIR";
        public Vector3 openLocalOffset = new Vector3(0f, 0f, 0.34f); // Coulissement vers l'avant (origine a l'arriere)
        [SerializeField] private float slideSpeed = 7.5f;

        [Header("Emplacements mousse bicolore interieurs")]
        public Transform[] foamPockets;

        public bool IsOpen { get; private set; }
        public float OpenRatio { get; private set; }

        private Vector3 _closedLocalPos;
        private Vector3 _targetLocalPos;
        private GameObject[] _storedItems;

        private void Awake()
        {
            _closedLocalPos = transform.localPosition;
            _targetLocalPos = _closedLocalPos;

            if (foamPockets == null || foamPockets.Length == 0)
            {
                GameObject p1 = new GameObject("FoamPocket_L");
                p1.transform.SetParent(transform, false);
                p1.transform.localPosition = new Vector3(-0.16f, -0.02f, 0.22f);
                GameObject p2 = new GameObject("FoamPocket_R");
                p2.transform.SetParent(transform, false);
                p2.transform.localPosition = new Vector3(0.16f, -0.02f, 0.22f);
                foamPockets = new[] { p1.transform, p2.transform };
            }

            _storedItems = new GameObject[foamPockets.Length];
            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (IsOpen && actionTag == "deposit") return "RANGER DANS TIROIR";
            return IsOpen ? $"FERMER {drawerLabel}" : $"OUVRIR {drawerLabel}";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            // Si le tiroir est ouvert et que le joueur tient un outil ou une petite boite, on le range dedans
            if (IsOpen && player != null)
            {
                if (player.EquippedTool != null && TryStoreTool(player, player.EquippedTool))
                    return true;

                if (player.HeldObject != null && heldWood == null && TryStoreSmallItem(player, player.HeldObject))
                    return true;
            }

            ToggleOpen();
            return true;
        }

        public bool TryStoreTool(FPSInteractionController player, PowerDrillTool tool)
        {
            if (!IsOpen || tool == null || foamPockets == null) return false;
            for (int i = 0; i < _storedItems.Length; i++)
            {
                if (_storedItems[i] != null) continue;
                _storedItems[i] = tool.gameObject;
                player?.DetachEquippedToolForStorage(tool);
                tool.DockInDrawerPocket(foamPockets[i]);
                return true;
            }
            return false;
        }

        public void ToggleOpen()
        {
            SetOpen(!IsOpen);
        }

        public void SetOpen(bool open)
        {
            IsOpen = open;
            _targetLocalPos = IsOpen ? _closedLocalPos + openLocalOffset : _closedLocalPos;
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.65f);
        }

        public bool TryStoreSmallItem(FPSInteractionController player, GameObject item)
        {
            if (item == null || foamPockets == null) return false;
            for (int i = 0; i < _storedItems.Length; i++)
            {
                if (_storedItems[i] != null) continue;

                player?.ReleaseIfHolding(item);
                _storedItems[i] = item;

                Rigidbody rb = item.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.isKinematic = true;
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }

                item.transform.SetParent(foamPockets[i], false);
                item.transform.localPosition = Vector3.zero;
                item.transform.localRotation = Quaternion.identity;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, foamPockets[i].position, 0.6f);
                return true;
            }
            return false;
        }

        public void NotifyItemRemoved(GameObject item)
        {
            if (_storedItems == null || item == null) return;
            for (int i = 0; i < _storedItems.Length; i++)
            {
                if (_storedItems[i] == item)
                {
                    _storedItems[i] = null;
                    item.transform.SetParent(null, true);
                }
            }
        }

        private void Update()
        {
            if ((transform.localPosition - _targetLocalPos).sqrMagnitude > 0.000001f)
            {
                transform.localPosition = Vector3.Lerp(transform.localPosition, _targetLocalPos, Time.deltaTime * slideSpeed);
            }
            float maxDist = openLocalOffset.magnitude;
            OpenRatio = maxDist > 0.001f ? Mathf.Clamp01(Vector3.Distance(transform.localPosition, _closedLocalPos) / maxDist) : 0f;
        }
    }
}

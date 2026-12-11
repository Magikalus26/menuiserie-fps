using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Rack de stockage mural horizontal (Rack_Stockage_Bois_Mural).
    /// Permet d'empiler les planches et poutres bien a plat etage par etage (aimantation propre)
    /// pour eviter que le bois ne se courbe.
    /// </summary>
    public class WoodStorageRack : MonoBehaviour, IWorkshopMachineInteractable
    {
        [Header("Etages horizontaux de stockage")]
        public Transform[] tierSlots;

        private WoodCraftPiece[] _storedPieces;

        public int StoredCount
        {
            get
            {
                if (_storedPieces == null) return 0;
                int c = 0;
                for (int i = 0; i < _storedPieces.Length; i++)
                    if (_storedPieces[i] != null) c++;
                return c;
            }
        }

        private void Awake()
        {
            if (tierSlots == null || tierSlots.Length == 0)
            {
                float[] tierHeights = { -0.37f, 0.05f, 0.47f };
                tierSlots = new Transform[tierHeights.Length];
                for (int i = 0; i < tierHeights.Length; i++)
                {
                    GameObject t = new GameObject($"TierSlot_{i + 1}");
                    t.transform.SetParent(transform, false);
                    t.transform.localPosition = new Vector3(0f, tierHeights[i], 0.22f);
                    t.transform.localRotation = Quaternion.identity;
                    tierSlots[i] = t.transform;
                }
            }

            _storedPieces = new WoodCraftPiece[tierSlots.Length];
            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (heldWood != null && FindFirstFreeTier() >= 0)
                return "STOCKER BOIS A PLAT";
            return $"RACK BOIS ({StoredCount}/{tierSlots.Length})";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (heldWood == null) return false;
            return TryStoreWood(player, heldWood);
        }

        public bool TryStoreWood(FPSInteractionController player, WoodCraftPiece piece)
        {
            if (piece == null || piece.IsSnapped) return false;
            int idx = FindFirstFreeTier();
            if (idx < 0) return false;

            player?.ReleaseIfHolding(piece.gameObject);
            _storedPieces[idx] = piece;
            piece.CurrentRack = this;

            if (piece.Rb != null)
            {
                piece.Rb.isKinematic = true;
                piece.Rb.linearVelocity = Vector3.zero;
                piece.Rb.angularVelocity = Vector3.zero;
            }

            piece.transform.SetPositionAndRotation(tierSlots[idx].position, tierSlots[idx].rotation);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, tierSlots[idx].position, 0.7f);
            return true;
        }

        public void ReleasePiece(WoodCraftPiece piece)
        {
            if (_storedPieces == null || piece == null) return;
            for (int i = 0; i < _storedPieces.Length; i++)
            {
                if (_storedPieces[i] == piece)
                {
                    _storedPieces[i] = null;
                    piece.CurrentRack = null;
                }
            }
        }

        private int FindFirstFreeTier()
        {
            if (_storedPieces == null) return -1;
            for (int i = 0; i < _storedPieces.Length; i++)
            {
                if (_storedPieces[i] == null) return i;
            }
            return -1;
        }
    }
}

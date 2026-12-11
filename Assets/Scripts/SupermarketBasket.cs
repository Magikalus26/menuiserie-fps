using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Panier de supermarche physique tenu en main (jusqu'a 8 produits alimentaires).
    /// Respecte la regle Single-Hand : occupe la main du joueur comme un objet unique,
    /// puis se vide automatiquement sur le tapis roulant d'une caisse avec E.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class SupermarketBasket : MonoBehaviour, IWorkshopMachineInteractable
    {
        public const int MaxCapacity = 8;
        public readonly List<SupermarketItem> items = new List<SupermarketItem>();

        private Rigidbody _rb;
        public Rigidbody Rb => _rb != null ? _rb : (_rb = GetComponent<Rigidbody>());

        private void Awake()
        {
            _rb = GetComponent<Rigidbody>();
        }

        public bool TryAddItem(SupermarketItem item)
        {
            if (item == null || items.Count >= MaxCapacity || items.Contains(item))
                return false;

            items.Add(item);
            item.isInBasket = true;
            item.isOnShelf = false;
            item.isOnBelt = false;
            item.SetHovered(false);

            if (item.Rb != null)
            {
                item.Rb.isKinematic = true;
                item.Rb.useGravity = false;
            }

            Collider[] cols = item.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
                if (cols[i] != null) cols[i].enabled = false;

            item.transform.SetParent(transform, false);
            int idx = items.Count - 1;
            int col = idx % 2;
            int row = (idx / 2) % 2;
            int layer = idx / 4;
            item.transform.localPosition = new Vector3(
                (col == 0 ? -0.09f : 0.09f),
                0.08f + layer * 0.11f,
                (row == 0 ? -0.07f : 0.07f));
            item.transform.localRotation = Quaternion.identity;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.4f);
            return true;
        }

        public List<SupermarketItem> UnloadAllItems()
        {
            var outList = new List<SupermarketItem>(items);
            items.Clear();
            for (int i = 0; i < outList.Count; i++)
            {
                SupermarketItem it = outList[i];
                if (it == null) continue;
                it.isInBasket = false;
                it.transform.SetParent(null, true);
                Collider[] cols = it.GetComponentsInChildren<Collider>(true);
                for (int c = 0; c < cols.Length; c++)
                    if (cols[c] != null) cols[c].enabled = true;
            }
            return outList;
        }

        public bool HasUnpaidItems()
        {
            for (int i = 0; i < items.Count; i++)
            {
                if (items[i] != null && !items[i].isPaid)
                    return true;
            }
            return false;
        }

        public string GetActionLabel(WoodCraftPiece heldPiece, string actionTag)
        {
            return items.Count > 0
                ? $"PRENDRE PANIER ({items.Count}/{MaxCapacity} ARTICLES)"
                : "PRENDRE PANIER DE COURSES (E)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldPiece, string actionTag)
        {
            if (player == null || player.HasAnythingInHand) return false;
            Rb.isKinematic = false;
            player.PublicGrabRigidbody(Rb, null);
            return true;
        }
    }
}

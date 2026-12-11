using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Chariot de magasin diegetique (Chariot_Magasin) pouvant empiler jusqu'a 8 articles/planches avant passage en caisse.
    /// Touche E pour pousser/deposer un article tenu, touche A pour garer le chariot.
    /// </summary>
    public class BricoShoppingCart : MonoBehaviour, IWorkshopMachineInteractable
    {
        public const int MaxCapacity = 8;
        public readonly List<BricoMerchandiseItem> Items = new List<BricoMerchandiseItem>();

        public bool IsPushedByPlayer => _pusher != null;
        public bool IsFull => Items.Count >= MaxCapacity;
        public TextMesh CartCounterText { get; set; }

        private FPSInteractionController _pusher;
        private Vector3 _floorPos;

        private void Start()
        {
            _floorPos = transform.position;
            RefreshCounter();
        }

        private void LateUpdate()
        {
            if (_pusher == null) return;

            if (!_pusher.GameplayEnabled)
            {
                SetPushed(_pusher, false);
                return;
            }

            Vector3 fwd = _pusher.transform.forward;
            fwd.y = 0f;
            if (fwd.sqrMagnitude < 0.001f) fwd = Vector3.forward;
            fwd.Normalize();

            Vector3 targetPos = _pusher.transform.position + fwd * 1.55f;
            targetPos.y = Mathf.Max(0.12f, _pusher.transform.position.y - 0.88f);
            if (Physics.Raycast(targetPos + Vector3.up * 1.2f, Vector3.down, out RaycastHit hit, 2.5f, ~0, QueryTriggerInteraction.Ignore))
                targetPos.y = hit.point.y;
            else
                targetPos.y = _floorPos.y;

            transform.position = Vector3.Lerp(transform.position, targetPos, Time.deltaTime * 11f);
            Quaternion targetRot = Quaternion.LookRotation(fwd, Vector3.up);
            transform.rotation = Quaternion.Slerp(transform.rotation, targetRot, Time.deltaTime * 11f);
        }

        public void SetPushed(FPSInteractionController player, bool pushed)
        {
            if (pushed)
            {
                if (player == null) return;
                if (player.HasAnythingInHand && player.PushedCart != this)
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.5f);
                    return;
                }
                _pusher = player;
                player.PushedCart = this;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.6f);
            }
            else
            {
                if (_pusher != null && _pusher.PushedCart == this)
                    _pusher.PushedCart = null;
                _pusher = null;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.45f);
            }
        }

        public bool AddItem(BricoMerchandiseItem item)
        {
            if (item == null || IsFull || Items.Contains(item)) return false;

            Items.Add(item);
            item.IsInCart = true;
            if (item.Rb != null)
            {
                item.Rb.isKinematic = true;
                item.Rb.useGravity = false;
            }
            item.transform.SetParent(transform, false);

            int slot = Items.Count - 1;
            int col = slot % 2;
            int row = (slot / 2) % 2;
            int layer = slot / 4;
            item.transform.localPosition = new Vector3((col == 0 ? -0.18f : 0.18f), 0.36f + layer * 0.20f, (row == 0 ? -0.26f : 0.26f));
            item.transform.localRotation = Quaternion.identity;

            RefreshCounter();
            return true;
        }

        public bool HasUnpaidItems()
        {
            CleanupDestroyed();
            for (int i = 0; i < Items.Count; i++)
            {
                if (!Items[i].isPaid) return true;
            }
            return false;
        }

        public List<BricoMerchandiseItem> GetUnpaidItems()
        {
            CleanupDestroyed();
            List<BricoMerchandiseItem> list = new List<BricoMerchandiseItem>();
            for (int i = 0; i < Items.Count; i++)
            {
                if (!Items[i].isPaid) list.Add(Items[i]);
            }
            return list;
        }

        public BricoMerchandiseItem PopLastItem()
        {
            CleanupDestroyed();
            if (Items.Count == 0) return null;
            int last = Items.Count - 1;
            BricoMerchandiseItem item = Items[last];
            Items.RemoveAt(last);
            item.IsInCart = false;
            item.transform.SetParent(null, true);
            if (item.Rb != null)
            {
                item.Rb.isKinematic = false;
                item.Rb.useGravity = true;
            }
            RefreshCounter();
            return item;
        }

        public void RefreshCounter()
        {
            CleanupDestroyed();
            if (CartCounterText == null) return;
            int unpaid = 0;
            for (int i = 0; i < Items.Count; i++)
                if (!Items[i].isPaid) unpaid++;

            CartCounterText.text = $"CHARIOT {Items.Count}/{MaxCapacity}\n" + (unpaid > 0 ? $"{unpaid} A PAYER" : (Items.Count > 0 ? "TOUT PAYE" : "LIBRE [E]"));
        }

        private void CleanupDestroyed()
        {
            for (int i = Items.Count - 1; i >= 0; i--)
            {
                if (Items[i] == null) Items.RemoveAt(i);
            }
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (IsPushedByPlayer)
                return "GARER CHARIOT [A / E]";

            FPSInteractionController player = Object.FindAnyObjectByType<FPSInteractionController>();
            if (player != null && player.HeldRigidbody != null)
            {
                BricoMerchandiseItem heldMerch = player.HeldRigidbody.GetComponent<BricoMerchandiseItem>();
                if (heldMerch != null)
                    return IsFull ? "CHARIOT PLEIN (8/8)" : $"POSER DANS CHARIOT ({Items.Count}/{MaxCapacity}) [E]";
            }

            return Items.Count > 0
                ? $"POUSSER CHARIOT ({Items.Count}/{MaxCapacity}) [E]"
                : "POUSSER CHARIOT MAGASIN [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null) return false;

            if (IsPushedByPlayer)
            {
                SetPushed(player, false);
                return true;
            }

            if (player.HeldRigidbody != null)
            {
                BricoMerchandiseItem heldMerch = player.HeldRigidbody.GetComponent<BricoMerchandiseItem>();
                if (heldMerch != null)
                {
                    if (IsFull)
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.65f);
                        return true;
                    }
                    player.ReleaseHeldObject();
                    AddItem(heldMerch);
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.65f);
                    return true;
                }
            }

            SetPushed(player, true);
            return true;
        }
    }
}

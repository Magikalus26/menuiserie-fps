using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Composant pose directement sur chaque VRAI produit physique jouable expose en rayon dans Magasin_Brico_Grand.
    /// OPTIMISATION 60 FPS IPHONE 16e :
    /// - AUCUNE methode Update() sur ce composant (0 cout CPU par frame meme avec 600+ produits en rayon !).
    /// - Tant qu'il est en rayon : Rigidbody.isKinematic = true, useGravity = false, MonoBehaviour.enabled = false.
    /// - GPU Instancing force sur tous les materiaux partages (SRP Batcher + Instancing).
    /// - Touche E (ou tap iPhone) : saisit directement CET objet (ou le dessus de la pile) en main ou dans le chariot.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class StoreProductItem : BricoMerchandiseItem, IWorkshopMachineInteractable
    {
        public ShelfProductSlot originSlot;
        public ShelfProductStack parentStack;
        public bool isOnShelf = true;
        public bool isSmallDetailProduct;

        private Renderer[] _renderers;
        private bool _culledHidden;

        public static readonly List<StoreProductItem> SmallShelfProducts = new List<StoreProductItem>();

        public void InitializeShelfOptimizations()
        {
            _renderers = GetComponentsInChildren<Renderer>(true);
            EnableGpuInstancingOnRenderers();

            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();

            if (isOnShelf && Rb != null)
            {
                Rb.isKinematic = true;
                Rb.useGravity = false;
            }

            if (isSmallDetailProduct && !SmallShelfProducts.Contains(this))
                SmallShelfProducts.Add(this);

            // Desactive le script tant qu'il est stocke en rayon (zero Update/lifecycle par frame!)
            if (isOnShelf)
                enabled = false;
        }

        private void OnDestroy()
        {
            SmallShelfProducts.Remove(this);
            ActiveItems.Remove(this);
        }

        public void SetCulledHidden(bool hidden)
        {
            if (hidden == _culledHidden) return;
            _culledHidden = hidden;
            if (_renderers == null) _renderers = GetComponentsInChildren<Renderer>(true);
            for (int r = 0; r < _renderers.Length; r++)
            {
                if (_renderers[r] != null)
                    _renderers[r].enabled = !hidden;
            }
        }

        public void DetachFromShelf()
        {
            if (!isOnShelf) return;
            isOnShelf = false;
            enabled = true;
            SetCulledHidden(false);

            transform.SetParent(null, true);
            if (Rb != null)
            {
                Rb.isKinematic = false;
                Rb.useGravity = true;
            }

            if (originSlot != null)
            {
                ShelfProductSlot slot = originSlot;
                originSlot = null;
                slot.NotifyProductTaken(this);
            }
            parentStack = null;
            QuestProgressTracker.Instance?.NotifyBricoProductPicked(this);
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (isOnShelf && category == BricoProductCategory.MachineVoucher && career != null
                && subIndex >= 0 && subIndex < CareerProgressionManager.MachineNames.Length
                && career.IsMachineUnlocked((WorkshopMachineId)subIndex))
            {
                return $"{displayName} (DEJA INSTALLEE)";
            }

            if (!isOnShelf)
            {
                return isPaid
                    ? $"PRENDRE {displayName} [E]"
                    : $"PRENDRE {displayName} ({price} EUR) [E]";
            }

            string stackSuffix = parentStack != null ? $" (pile {parentStack.CurrentCount})" : "";
            FPSInteractionController player = Object.FindAnyObjectByType<FPSInteractionController>();
            if (player != null && player.PushedCart != null)
            {
                return player.PushedCart.IsFull
                    ? "CHARIOT PLEIN (8/8)"
                    : $"METTRE {displayName}{stackSuffix} ({price} EUR) AU CHARIOT [E]";
            }

            if (player != null && player.HasAnythingInHand)
                return "MAINS PLEINES (A POUR POSER)";

            if (category == BricoProductCategory.MachineVoucher || category == BricoProductCategory.WorkshopStorage)
                return $"ACHETER / PRENDRE {displayName} ({price} EUR) [E]";

            return $"PRENDRE {displayName}{stackSuffix} ({price} EUR) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null || IsInCart) return false;

            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (isOnShelf && category == BricoProductCategory.MachineVoucher && career != null
                && subIndex >= 0 && subIndex < CareerProgressionManager.MachineNames.Length
                && career.IsMachineUnlocked((WorkshopMachineId)subIndex))
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.5f);
                return true;
            }

            // Si ce produit fait partie d'une pile de bois/panneaux en rayon, on donne TOUJOURS celui du dessus!
            if (isOnShelf && parentStack != null)
                return parentStack.TakeTopItem(player);

            // Si l'objet est deja paye et qu'il s'agit d'un vrai outil debloque hors rayon, laisser le joueur l'equiper !
            if (!isOnShelf && isPaid)
            {
                PowerDrillTool tool = GetComponent<PowerDrillTool>();
                if (tool != null && tool.isUnlocked && !tool.IsEquipped && !player.HasAnythingInHand)
                {
                    if (player.TryPickUpTool(tool))
                        return true;
                }
            }

            // 1. Si le joueur pousse un chariot de magasin -> place CET objet physique directement dans le chariot!
            if (player.PushedCart != null)
            {
                if (player.PushedCart.IsFull)
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.7f);
                    return true;
                }

                DetachFromShelf();
                player.PushedCart.AddItem(this);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.65f);
                return true;
            }

            // 2. Regle stricte 1 seul objet en main : refuser si le joueur tient deja un objet ou outil
            if (player.HasAnythingInHand)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.55f);
                return true;
            }

            // 3. Prend CET objet physique exact directement dans la main !
            DetachFromShelf();
            player.PublicGrabRigidbody(Rb, GetComponent<WoodCraftPiece>());
            return true;
        }

        private void EnableGpuInstancingOnRenderers()
        {
            if (_renderers == null) return;
            for (int i = 0; i < _renderers.Length; i++)
            {
                Renderer r = _renderers[i];
                if (r == null) continue;
                Material[] shared = r.sharedMaterials;
                for (int m = 0; m < shared.Length; m++)
                {
                    if (shared[m] != null && !shared[m].enableInstancing)
                        shared[m].enableInstancing = true;
                }
            }
        }
    }
}

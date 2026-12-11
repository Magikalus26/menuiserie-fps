using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Composant pose directement sur chaque VRAI produit physique jouable expose en rayon dans Magasin_Brico_Grand.
    /// - Tant qu'il est en rayon : Rigidbody.isKinematic = true (zero calcul physique sur iPhone 16e).
    /// - Touche E (ou tap iPhone) : saisit directement CET objet precis en main (regle 1 objet en main) ou le charge dans le chariot pousse.
    /// - L'emplacement en rayon (ShelfProductSlot) devient vide et se reapprovisionne automatiquement apres 15 s.
    /// - Une fois paye en caisse (isPaid = true), l'objet reste utilisable directement dans le Renault Trafic et l'atelier sans aucune conversion !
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

        private static readonly List<StoreProductItem> SmallShelfProducts = new List<StoreProductItem>();
        private static float _lastCullUpdateTime;
        private static Transform _cachedCamTransform;
        private const float SmallProductCullDistanceSq = 26f * 26f;

        private void Start()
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
        }

        private void OnDisable()
        {
            SmallShelfProducts.Remove(this);
        }

        private void Update()
        {
            // Culling de proximite centralise (execute 1 seule fois toutes les 0.35s pour tous les petits produits -> 60 FPS Safari iOS!)
            if (isSmallDetailProduct && Time.time - _lastCullUpdateTime >= 0.35f)
            {
                _lastCullUpdateTime = Time.time;
                RunProximityCullingPass();
            }
        }

        private static void RunProximityCullingPass()
        {
            if (_cachedCamTransform == null && Camera.main != null)
                _cachedCamTransform = Camera.main.transform;
            if (_cachedCamTransform == null) return;

            Vector3 camPos = _cachedCamTransform.position;
            for (int i = SmallShelfProducts.Count - 1; i >= 0; i--)
            {
                StoreProductItem p = SmallShelfProducts[i];
                if (p == null)
                {
                    SmallShelfProducts.RemoveAt(i);
                    continue;
                }

                // Ne jamais masquer un produit deja pris hors rayon ou dans le chariot!
                bool shouldHide = p.isOnShelf && !p.IsInCart
                    && (p.transform.position - camPos).sqrMagnitude > SmallProductCullDistanceSq;

                if (shouldHide != p._culledHidden)
                {
                    p._culledHidden = shouldHide;
                    if (p._renderers != null)
                    {
                        for (int r = 0; r < p._renderers.Length; r++)
                        {
                            if (p._renderers[r] != null)
                                p._renderers[r].enabled = !shouldHide;
                        }
                    }
                }
            }
        }

        public void DetachFromShelf()
        {
            if (!isOnShelf) return;
            isOnShelf = false;

            if (_culledHidden && _renderers != null)
            {
                _culledHidden = false;
                for (int r = 0; r < _renderers.Length; r++)
                    if (_renderers[r] != null) _renderers[r].enabled = true;
            }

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
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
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

            return $"PRENDRE {displayName}{stackSuffix} ({price} EUR) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null || IsInCart) return false;

            // Si ce produit fait partie d'une pile de bois/panneaux en rayon, on donne TOUJOURS celui du dessus!
            if (isOnShelf && parentStack != null)
                return parentStack.TakeTopItem(player);

            // Si l'objet est deja paye et qu'il s'agit d'un vrai outil debloque hors rayon, laisser le joueur l'equiper ou le prendre !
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

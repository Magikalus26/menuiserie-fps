using UnityEngine;

namespace MenuiserieFPS
{
    public enum BricoProductCategory
    {
        WoodPlank,
        WoodBeam,
        WoodMassif,
        WoodPanel,
        AdvancedMaterial,
        ToolPack,
        Consumable,
        MachineVoucher,
        WorkshopStorage
    }

    /// <summary>
    /// Presentoir interactif d'un rayon dans Magasin_Brico_Grand (Allees 1 a 4).
    /// Appuyer sur E prend l'article en main (regle 1 objet en main) ou le depose directement dans le Chariot pousse (max 8).
    /// </summary>
    public class BricoShelfDisplay : MonoBehaviour, IWorkshopMachineInteractable
    {
        public BricoStoreManager storeManager;
        public string productId;
        public string displayName;
        public int price = 25;
        public BricoProductCategory category = BricoProductCategory.WoodPlank;
        public WoodSpecies woodSpecies = WoodSpecies.Pin;
        public int subIndex;
        public Material previewMaterial;

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (category == BricoProductCategory.MachineVoucher && career != null
                && career.IsMachineUnlocked((WorkshopMachineId)subIndex))
            {
                return $"{displayName} (DEJA INSTALLEE)";
            }
            if (category == BricoProductCategory.ToolPack && career != null
                && career.IsToolUnlocked((WorkshopToolType)subIndex))
            {
                return $"{displayName} (DEJA POSSEDE)";
            }
            return $"PRENDRE {displayName} ({price} EUR) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null || storeManager == null) return false;

            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (category == BricoProductCategory.MachineVoucher && career != null
                && career.IsMachineUnlocked((WorkshopMachineId)subIndex))
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.5f);
                return true;
            }

            if (player.PushedCart != null)
            {
                if (player.PushedCart.IsFull)
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.7f);
                    return true;
                }
                BricoMerchandiseItem cartItem = storeManager.SpawnMerchandiseItem(this, player.PushedCart.transform.position + Vector3.up * 0.6f);
                player.PushedCart.AddItem(cartItem);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.65f);
                return true;
            }

            if (player.HasAnythingInHand)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.55f);
                return true;
            }

            Vector3 spawnPos = player.transform.position + player.transform.forward * 1.1f + Vector3.up * 1.1f;
            BricoMerchandiseItem item = storeManager.SpawnMerchandiseItem(this, spawnPos);
            player.PublicGrabRigidbody(item.Rb, item.GetComponent<WoodCraftPiece>());
            return true;
        }
    }
}

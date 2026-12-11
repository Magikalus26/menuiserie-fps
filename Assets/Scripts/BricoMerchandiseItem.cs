using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Article physique pris en rayon chez Brico Materiaux (planche, outil, consommable ou bon machine).
    /// Porte l'etat isPaid = false tant qu'il n'a pas ete scanne et regle sur une des 5 caisses automatiques.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class BricoMerchandiseItem : MonoBehaviour
    {
        public static readonly List<BricoMerchandiseItem> ActiveItems = new List<BricoMerchandiseItem>();

        public string productId;
        public string displayName = "Article Brico";
        public int price = 25;
        public BricoProductCategory category = BricoProductCategory.WoodPlank;
        public WoodSpecies woodSpecies = WoodSpecies.Pin;
        public int subIndex;
        public bool isScanned;
        public bool isPaid;
        public bool IsInCart { get; set; }
        public SelfCheckoutOS ScannedByCheckout { get; set; }

        public Rigidbody Rb { get; private set; }
        public TextMesh StatusBadgeText { get; set; }

        private void Awake()
        {
            Rb = GetComponent<Rigidbody>();
            if (!ActiveItems.Contains(this))
                ActiveItems.Add(this);
        }

        private void OnDestroy()
        {
            ActiveItems.Remove(this);
        }

        public void RefreshBadge()
        {
            if (StatusBadgeText == null) return;
            if (isPaid)
            {
                StatusBadgeText.text = $"{displayName}\n[PAYE]";
                StatusBadgeText.color = new Color(0.15f, 0.72f, 0.28f);
            }
            else if (isScanned)
            {
                StatusBadgeText.text = $"{displayName}\n{price} EUR [SCANNE]";
                StatusBadgeText.color = new Color(0.16f, 0.62f, 0.98f);
            }
            else
            {
                StatusBadgeText.text = $"{displayName}\n{price} EUR (NON PAYE)";
                StatusBadgeText.color = new Color(0.92f, 0.22f, 0.14f);
            }
        }

        /// <summary>
        /// Valide le paiement de l'article en caisse : passe isPaid = true, debloque outils/machines/materiaux
        /// ou convertit les bois en vraies pieces WoodCraftPiece utilisables dans l'atelier et chargeables dans le Trafic.
        /// </summary>
        public void MarkPaid(BricoStoreManager manager)
        {
            if (isPaid) return;
            isPaid = true;

            CareerProgressionManager career = CareerProgressionManager.Instance;
            switch (category)
            {
                case BricoProductCategory.WoodPlank:
                case BricoProductCategory.WoodBeam:
                case BricoProductCategory.WoodMassif:
                case BricoProductCategory.WoodPanel:
                {
                    WoodCraftPiece wood = GetComponent<WoodCraftPiece>();
                    if (wood != null)
                    {
                        wood.enabled = true;
                        if (wood.Data != null)
                        {
                            wood.Data.species = woodSpecies;
                            wood.Data.ApplySpeciesMaterial();
                        }
                    }
                    break;
                }

                case BricoProductCategory.AdvancedMaterial:
                {
                    if (career != null)
                    {
                        string[] keys = { "plywood", "glass", "fabric", "hinges" };
                        string key = keys[Mathf.Clamp(subIndex, 0, keys.Length - 1)];
                        career.AddAdvancedMaterial(key, 1);
                    }
                    break;
                }

                case BricoProductCategory.ToolPack:
                {
                    PowerDrillTool localTool = GetComponent<PowerDrillTool>();
                    if (localTool != null)
                        localTool.isUnlocked = true;

                    if (career != null)
                    {
                        WorkshopToolType toolType = (WorkshopToolType)subIndex;
                        career.UnlockTool(toolType);
                        if (toolType == WorkshopToolType.Tracage)
                        {
                            career.UnlockTool(WorkshopToolType.Colle);
                            career.UnlockTool(WorkshopToolType.SerreJoint);
                            career.UnlockTool(WorkshopToolType.Pinceau);
                        }
                    }
                    break;
                }

                case BricoProductCategory.Consumable:
                {
                    if (career != null)
                    {
                        if (subIndex == 0) career.AddAdvancedMaterial("hinges", 2);
                        else if (subIndex == 1) career.UnlockTool(WorkshopToolType.Colle);
                        else if (subIndex == 2) career.UnlockTool(WorkshopToolType.Pinceau);
                    }
                    break;
                }

                case BricoProductCategory.MachineVoucher:
                {
                    if (career != null && subIndex >= 0 && subIndex < CareerProgressionManager.MachineNames.Length)
                        career.UnlockMachine((WorkshopMachineId)subIndex);
                    break;
                }

                case BricoProductCategory.WorkshopStorage:
                {
                    if (career != null)
                        career.RefreshDiegeticDisplays();
                    break;
                }
            }

            RefreshBadge();
            if (manager != null)
                manager.OnItemPaid(this);
        }
    }
}

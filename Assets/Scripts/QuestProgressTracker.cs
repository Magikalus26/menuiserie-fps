using System;
using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Suivi evenementiel 100 % reel des actions du joueur pour le Quest Book.
    /// Aucune quete ne peut etre validee sans avoir reellement effectue l'action correspondante en jeu.
    /// Optimisation 60 FPS iPhone 16e : zero mise a jour UI par frame (events purs + verification
    /// spatiale atelier a 1 Hz uniquement lorsque la quete 2.3 est active et non encore accomplie).
    /// </summary>
    public class QuestProgressTracker : MonoBehaviour
    {
        public static QuestProgressTracker Instance { get; private set; }

        public event Action OnProgressChanged;

        // Chapitre 1 : Installation & Caravane
        public float caravanWaterPercent;
        public bool traficEngineStarted;

        // Chapitre 2 : Approvisionnement Brico-Materiaux
        public int bricoPinePlanksPicked;
        public int bricoCheckoutsPaid;
        public bool paidMaterialsBroughtToWorkshop;

        // Chapitre 3 : Premiers Pas a l'Atelier
        public int planksCutOnSaw;
        public int stoolsAssembled;

        // Chapitre 4 : Vente & Gestion Financiere
        public int boutiqueSalesCompleted;
        public bool bankAtmBalanceChecked;

        // Chapitre 5 : Expansion & Immobilier
        public bool advancedMachinePurchased;
        public bool firstHousePurchased;

        private readonly HashSet<StoreProductItem> _countedPickedPlanks = new HashSet<StoreProductItem>();
        private float _workshopProximityTimer;
        private Transform _workshopTransform;

        private void Awake()
        {
            if (Instance != null && Instance != this)
            {
                Destroy(this);
                return;
            }
            Instance = this;
        }

        private void Start()
        {
            GameObject ws = GameObject.Find("Batiment_Atelier_Principal");
            if (ws != null) _workshopTransform = ws.transform;
        }

        private void Update()
        {
            // Verification legere 1 Hz UNIQUEMENT si les materiaux payes n'ont pas encore ete ramenes a l'atelier (Quete 2.3)
            if (bricoCheckoutsPaid > 0 && !paidMaterialsBroughtToWorkshop)
            {
                _workshopProximityTimer += Time.deltaTime;
                if (_workshopProximityTimer >= 1.0f)
                {
                    _workshopProximityTimer = 0f;
                    CheckPaidPlanksInWorkshopZone();
                }
            }
        }

        public void ResetAllProgress()
        {
            caravanWaterPercent = 0f;
            traficEngineStarted = false;
            bricoPinePlanksPicked = 0;
            bricoCheckoutsPaid = 0;
            paidMaterialsBroughtToWorkshop = false;
            planksCutOnSaw = 0;
            stoolsAssembled = 0;
            boutiqueSalesCompleted = 0;
            bankAtmBalanceChecked = false;
            advancedMachinePurchased = false;
            firstHousePurchased = false;
            _countedPickedPlanks.Clear();
            RaiseChanged();
        }

        // =========================================================================
        // EVENEMENTS REELS DECLENCHES PAR LES SCRIPTS DU JEU
        // =========================================================================

        public void NotifyCaravanWaterLevel(float percent)
        {
            if (percent > caravanWaterPercent)
            {
                caravanWaterPercent = Mathf.Clamp(percent, 0f, 100f);
                RaiseChanged();
            }
        }

        public void NotifyTraficEngineStarted()
        {
            if (!traficEngineStarted)
            {
                traficEngineStarted = true;
                RaiseChanged();
            }
        }

        public void NotifyBricoProductPicked(StoreProductItem item)
        {
            if (item == null) return;
            bool isPinePlank = item.category == BricoProductCategory.WoodPlank
                || (item.displayName != null && item.displayName.IndexOf("Planche", StringComparison.OrdinalIgnoreCase) >= 0);
            if (!isPinePlank) return;

            if (_countedPickedPlanks.Add(item))
            {
                bricoPinePlanksPicked++;
                RaiseChanged();
            }
        }

        public void NotifyBricoPurchasePaid(int paidItemCount = 1)
        {
            if (paidItemCount <= 0) paidItemCount = 1;
            bricoCheckoutsPaid += paidItemCount;
            RaiseChanged();
        }

        public void NotifyPaidMaterialInWorkshop()
        {
            if (!paidMaterialsBroughtToWorkshop)
            {
                paidMaterialsBroughtToWorkshop = true;
                RaiseChanged();
            }
        }

        public void NotifyPlankCutOnSaw()
        {
            planksCutOnSaw++;
            RaiseChanged();
        }

        public void NotifyStoolAssembled()
        {
            stoolsAssembled++;
            RaiseChanged();
        }

        public void NotifyBoutiqueSaleCompleted()
        {
            boutiqueSalesCompleted++;
            RaiseChanged();
        }

        public void NotifyBankAtmBalanceChecked()
        {
            if (!bankAtmBalanceChecked)
            {
                bankAtmBalanceChecked = true;
                RaiseChanged();
            }
        }

        public void NotifyMachinePurchased(WorkshopMachineId machineId)
        {
            if (machineId == WorkshopMachineId.Raboteuse
                || machineId == WorkshopMachineId.TourABois
                || machineId == WorkshopMachineId.FraiseuseCNC)
            {
                if (!advancedMachinePurchased)
                {
                    advancedMachinePurchased = true;
                    RaiseChanged();
                }
            }
        }

        public void NotifyHousePurchased(int houseIndex)
        {
            if (houseIndex >= 1 && !firstHousePurchased)
            {
                firstHousePurchased = true;
                RaiseChanged();
            }
        }

        /// <summary>
        /// Detecte physiquement si au moins une planche / piece de bois payee de Brico
        /// a ete ramenee dans la zone de Batiment_Atelier_Principal (ou portee par le joueur a l'interieur).
        /// </summary>
        public bool CheckPaidPlanksInWorkshopZone()
        {
            if (paidMaterialsBroughtToWorkshop) return true;

            Vector3 wsCenter = _workshopTransform != null ? _workshopTransform.position : Vector3.zero;
            // Batiment_Atelier_Principal est centre autour de (0, 0, 0), emprise ~14m x 12m
            for (int i = 0; i < BricoMerchandiseItem.ActiveItems.Count; i++)
            {
                BricoMerchandiseItem item = BricoMerchandiseItem.ActiveItems[i];
                if (item == null || !item.isPaid) continue;
                bool isWood = item.category == BricoProductCategory.WoodPlank
                    || item.category == BricoProductCategory.WoodBeam
                    || item.category == BricoProductCategory.WoodMassif
                    || item.category == BricoProductCategory.WoodPanel
                    || item.GetComponent<WoodCraftPiece>() != null;
                if (!isWood) continue;

                Vector3 p = item.transform.position;
                if (Mathf.Abs(p.x - wsCenter.x) <= 8.5f && Mathf.Abs(p.z - wsCenter.z) <= 8.5f)
                {
                    NotifyPaidMaterialInWorkshop();
                    return true;
                }
            }
            return false;
        }

        /// <summary>
        /// Evalue la progression reelle d'une quete sans jamais autoriser de raccourci manuel.
        /// </summary>
        public int EvaluateGoal(string goalKey)
        {
            CareerProgressionManager career = CareerProgressionManager.Instance;

            switch (goalKey)
            {
                case "caravan_water_50":
                {
                    float livePct = CaravaneWaterSystem.Instance != null
                        ? Mathf.Max(caravanWaterPercent, CaravaneWaterSystem.Instance.WaterLevelPercent)
                        : caravanWaterPercent;
                    return Mathf.RoundToInt(livePct);
                }

                case "trafic_engine_started":
                {
                    if (traficEngineStarted) return 1;
                    if (TraficVehicleController.ActiveVehicle != null && TraficVehicleController.ActiveVehicle.IsEngineRunning)
                    {
                        traficEngineStarted = true;
                        return 1;
                    }
                    return 0;
                }

                case "brico_pick_pine_2":
                    return bricoPinePlanksPicked;

                case "brico_checkout_paid":
                    return bricoCheckoutsPaid > 0 ? 1 : 0;

                case "brico_return_workshop":
                    if (paidMaterialsBroughtToWorkshop) return 1;
                    return (bricoCheckoutsPaid > 0 && CheckPaidPlanksInWorkshopZone()) ? 1 : 0;

                case "workshop_cut_plank":
                    return planksCutOnSaw > 0 ? 1 : 0;

                case "workshop_assemble_stool":
                    return stoolsAssembled > 0 ? 1 : 0;

                case "boutique_first_sale":
                    return boutiqueSalesCompleted > 0 ? 1 : 0;

                case "bank_atm_balance":
                    return bankAtmBalanceChecked ? 1 : 0;

                case "buy_advanced_machine":
                    if (advancedMachinePurchased) return 1;
                    if (career != null && (career.IsMachineUnlocked(WorkshopMachineId.Raboteuse)
                        || career.IsMachineUnlocked(WorkshopMachineId.TourABois)
                        || career.IsMachineUnlocked(WorkshopMachineId.FraiseuseCNC)))
                    {
                        advancedMachinePurchased = true;
                        return 1;
                    }
                    return 0;

                case "buy_maison_1_studio":
                    if (firstHousePurchased) return 1;
                    if (career != null && career.ownedHouseIndex >= 1)
                    {
                        firstHousePurchased = true;
                        return 1;
                    }
                    return 0;

                default:
                    return 0;
            }
        }

        private void RaiseChanged()
        {
            OnProgressChanged?.Invoke();
        }
    }
}

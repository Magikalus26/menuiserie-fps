using System;
using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    public enum WorkshopMachineId
    {
        ScieTable = 0,
        Raboteuse = 1,
        Ponceuse = 2,
        PerceuseColonne = 3,
        TourABois = 4,
        FraiseuseCNC = 5,
        ScieRuban = 6,
        ScieOnglet = 7,
        AspirateurCopeaux = 8
    }

    /// <summary>
    /// Gere la progression carriere du menuisier dans le village ouvert :
    /// - Depart dans Caravane_Joueur_Depart avec 150 EUR et uniquement 3 outils manuels de base
    ///   (Scie a main, Rabot/Couteau a tailler, Ciseau/Gouge a sculpter).
    /// - Verrouillage/deverrouillage des outils electriques et des 6 machines (achetes chez Brico Materiaux).
    /// - Capital cash, compte bancaire, emprunt, energie/endurance, propriete des 5 maisons et du fourgon Trafic.
    /// - Sauvegarde/chargement persistant (PlayerPrefs) lors du sommeil dans la caravane ou la maison achetee.
    /// </summary>
    public class CareerProgressionManager : MonoBehaviour
    {
        public static CareerProgressionManager Instance { get; private set; }

        [Header("Capital & Etat initial")]
        public int startingCash = 150;
        public int cash = 150;
        public int bankBalance = 0;
        public int savingsBalance = 0;
        public int loanDebt = 0;
        public const int MaxProfessionalLoanDebt = 6500;
        public readonly List<string> bankTransactionHistory = new List<string>();
        public int dayNumber = 1;
        [Range(0f, 100f)] public float energy = 100f;
        public int totalFurnitureSold = 0;

        [Header("Proprietes (0 = Caravane, 1..5 = Maison_1..5)")]
        public int ownedHouseIndex = 0;
        public bool ownsVan = false;

        [Header("Stock Materiaux Avances (Contreplaque, Verre, Tissu, Charnieres)")]
        public int plywoodCount = 0;
        public int glassCount = 0;
        public int fabricCount = 0;
        public int hingesCount = 0;

        [Header("Points de sommeil / reapparition (0 = Caravane, 1..5 = Maisons)")]
        public Transform[] homeSpawnPoints = new Transform[6];

        [Header("Machines d'atelier verrouillables (index = WorkshopMachineId)")]
        public GameObject[] machineObjects = new GameObject[9];

        [Header("Registre diegetique du bureau d'atelier")]
        public TextMesh officeLedgerText;
        public TextMesh caravanStatusText;

        [Header("Drain d'endurance & Boost Alimentaire")]
        [SerializeField] private float passiveEnergyDrainPerMinute = 2.2f;
        public float workshopSpeedBoostRemaining = 0f;
        public int homeFridgeStockCount = 0;
        public float WorkshopSpeedMultiplier => workshopSpeedBoostRemaining > 0f ? 1.35f : 1.0f;

        private readonly HashSet<WorkshopToolType> _unlockedTools = new HashSet<WorkshopToolType>();
        private readonly HashSet<WorkshopMachineId> _unlockedMachines = new HashSet<WorkshopMachineId>();

        public event Action OnCareerChanged;

        public static readonly string[] HouseNames =
        {
            "Caravane",
            "Maison 1 - Studio",
            "Maison 2 - Pavillon",
            "Maison 3 - Famille",
            "Maison 4 - Bourgeoise",
            "Maison 5 - Villa"
        };

        public static readonly int[] HousePrices = { 0, 800, 1500, 2600, 4200, 6500 };

        public static readonly string[] MachineNames =
        {
            "Scie sur Table",
            "Degauchisseuse-Raboteuse",
            "Ponceuse a Bande",
            "Perceuse a Colonne",
            "Tour a Bois",
            "Fraiseuse CNC 3 Axes",
            "Scie a Ruban",
            "Scie a Onglet 45°",
            "Aspirateur a Copeaux"
        };

        public static readonly int[] MachinePrices = { 220, 320, 260, 280, 340, 650, 290, 240, 190 };

        private void Awake()
        {
            Instance = this;
            InitializeStarterUnlocks();
        }

        private void Start()
        {
            ApplyUnlockStatesToScene();
            RefreshDiegeticDisplays();
        }

        private void Update()
        {
            if (workshopSpeedBoostRemaining > 0f)
                workshopSpeedBoostRemaining = Mathf.Max(0f, workshopSpeedBoostRemaining - Time.deltaTime);

            FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
            if (fps != null && fps.GameplayEnabled)
            {
                float drainFactor = workshopSpeedBoostRemaining > 0f ? 0.55f : 1.0f;
                energy = Mathf.Clamp(energy - (passiveEnergyDrainPerMinute * drainFactor / 60f) * Time.deltaTime, 5f, 100f);
            }
        }

        public void InitializeStarterUnlocks()
        {
            _unlockedTools.Clear();
            // 3 outils manuels de depart uniquement !
            _unlockedTools.Add(WorkshopToolType.ScieAMain);
            _unlockedTools.Add(WorkshopToolType.RabotBois);
            _unlockedTools.Add(WorkshopToolType.CiseauBois);
            _unlockedTools.Add(WorkshopToolType.Tracage);
            _unlockedTools.Add(WorkshopToolType.Colle);
            _unlockedTools.Add(WorkshopToolType.Visseuse);
            _unlockedTools.Add(WorkshopToolType.Tournevis);

            _unlockedMachines.Clear();
            cash = startingCash;
            bankBalance = 0;
            savingsBalance = 0;
            loanDebt = 0;
            bankTransactionHistory.Clear();
            bankTransactionHistory.Add("J1 | Ouverture compte artisan (0 EUR)");
            dayNumber = 1;
            energy = 100f;
            ownedHouseIndex = 0;
            ownsVan = false;
        }

        public bool IsToolUnlocked(WorkshopToolType tool) => _unlockedTools.Contains(tool);
        public bool IsMachineUnlocked(WorkshopMachineId machine) => _unlockedMachines.Contains(machine);

        public void UnlockTool(WorkshopToolType tool)
        {
            if (_unlockedTools.Add(tool))
            {
                ApplyUnlockStatesToScene();
                NotifyChanged();
            }
        }

        public void UnlockMachine(WorkshopMachineId machine)
        {
            if (_unlockedMachines.Add(machine))
            {
                ApplyUnlockStatesToScene();
                QuestProgressTracker.Instance?.NotifyMachinePurchased(machine);
                NotifyChanged();
            }
        }

        public void UnlockAllForSandbox()
        {
            foreach (WorkshopToolType t in Enum.GetValues(typeof(WorkshopToolType)))
            {
                if (t != WorkshopToolType.None) _unlockedTools.Add(t);
            }
            foreach (WorkshopMachineId m in Enum.GetValues(typeof(WorkshopMachineId)))
            {
                _unlockedMachines.Add(m);
            }
            ApplyUnlockStatesToScene();
            NotifyChanged();
        }

        public void ApplyUnlockStatesToScene()
        {
            // Active / masque les machines selon les achats effectues chez Brico Materiaux
            if (machineObjects != null)
            {
                for (int i = 0; i < machineObjects.Length; i++)
                {
                    if (machineObjects[i] != null)
                        machineObjects[i].SetActive(_unlockedMachines.Contains((WorkshopMachineId)i));
                }
            }

            // Met a jour la disponibilite des outils sur l'etabli / Shadow Boards
            // (NE JAMAIS masquer les vrais produits physiques exposes en rayon dans Magasin_Brico_Grand!)
            PowerDrillTool[] allTools = FindObjectsByType<PowerDrillTool>(FindObjectsInactive.Include);
            for (int i = 0; i < allTools.Length; i++)
            {
                PowerDrillTool t = allTools[i];
                if (t == null) continue;

                StoreProductItem storeProd = t.GetComponent<StoreProductItem>();
                if (storeProd != null)
                {
                    // Les outils exposes en magasin restent TOUJOURS visibles & recuperables en main !
                    // Ils deviennent equipables/utilisables des qu'ils sont payes en caisse (storeProd.isPaid == true).
                    t.isUnlocked = storeProd.isPaid;
                    continue;
                }

                bool unlocked = _unlockedTools.Contains(t.toolType);
                t.isUnlocked = unlocked;
                if (!t.IsEquipped)
                    t.gameObject.SetActive(unlocked);
            }
        }

        public bool CanAfford(int amount) => cash >= amount;

        public bool TrySpendCash(int amount)
        {
            if (amount <= 0) return true;
            if (cash < amount) return false;
            cash -= amount;
            NotifyChanged();
            return true;
        }

        public bool TrySpendBank(int amount)
        {
            if (amount <= 0) return true;
            if (bankBalance < amount) return false;
            bankBalance -= amount;
            NotifyChanged();
            return true;
        }

        public bool TrySpendCardOrCash(int amount)
        {
            if (amount <= 0) return true;
            if (bankBalance >= amount)
            {
                bankBalance -= amount;
                NotifyChanged();
                return true;
            }
            if (cash >= amount)
            {
                cash -= amount;
                NotifyChanged();
                return true;
            }
            if (bankBalance + cash >= amount)
            {
                int rem = amount - bankBalance;
                bankBalance = 0;
                cash -= rem;
                NotifyChanged();
                return true;
            }
            return false;
        }

        public void AddCash(int amount, bool countAsFurnitureSale = false)
        {
            cash += Mathf.Max(0, amount);
            if (countAsFurnitureSale) totalFurnitureSold++;
            NotifyChanged();
        }

        public void RecordBankTransaction(string label)
        {
            if (string.IsNullOrEmpty(label)) return;
            bankTransactionHistory.Insert(0, $"J{dayNumber} | {label}");
            if (bankTransactionHistory.Count > 12)
                bankTransactionHistory.RemoveAt(bankTransactionHistory.Count - 1);
        }

        public bool DepositToBank(int amount)
        {
            int actual = Mathf.Min(amount, cash);
            if (actual <= 0) return false;
            cash -= actual;
            bankBalance += actual;
            RecordBankTransaction($"+{actual} EUR Depot DAB");
            NotifyChanged();
            return true;
        }

        public int DepositAllCashToBank(string label = "Versement Monnayeur")
        {
            int actual = cash;
            if (actual <= 0) return 0;
            cash = 0;
            bankBalance += actual;
            RecordBankTransaction($"+{actual} EUR {label}");
            NotifyChanged();
            return actual;
        }

        public bool CreditBankFromCheque(int amount, string emitter)
        {
            if (amount <= 0) return false;
            bankBalance += amount;
            RecordBankTransaction($"+{amount} EUR Cheque {emitter}");
            NotifyChanged();
            return true;
        }

        public bool WithdrawFromBank(int amount)
        {
            int actual = Mathf.Min(amount, bankBalance);
            if (actual <= 0) return false;
            bankBalance -= actual;
            cash += actual;
            RecordBankTransaction($"-{actual} EUR Retrait DAB");
            NotifyChanged();
            return true;
        }

        public bool TransferCheckingToSavings(int amount)
        {
            int actual = Mathf.Min(amount, bankBalance);
            if (actual <= 0) return false;
            bankBalance -= actual;
            savingsBalance += actual;
            RecordBankTransaction($"-{actual} EUR -> Epargne");
            NotifyChanged();
            return true;
        }

        public bool TransferSavingsToChecking(int amount)
        {
            int actual = Mathf.Min(amount, savingsBalance);
            if (actual <= 0) return false;
            savingsBalance -= actual;
            bankBalance += actual;
            RecordBankTransaction($"+{actual} EUR <- Epargne");
            NotifyChanged();
            return true;
        }

        public bool TakeLoan(int amount, bool creditToBank = false)
        {
            if (amount <= 0 || loanDebt + amount > MaxProfessionalLoanDebt) return false;
            loanDebt += amount;
            if (creditToBank) bankBalance += amount;
            else cash += amount;
            RecordBankTransaction($"+{amount} EUR Pret Pro");
            NotifyChanged();
            return true;
        }

        public bool RepayLoan(int amount)
        {
            if (loanDebt <= 0 || amount <= 0) return false;
            int target = Mathf.Min(amount, loanDebt);
            int fromBank = Mathf.Min(target, bankBalance);
            int remaining = target - fromBank;
            int fromCash = Mathf.Min(remaining, cash);
            int paid = fromBank + fromCash;
            if (paid <= 0) return false;

            bankBalance -= fromBank;
            cash -= fromCash;
            loanDebt -= paid;
            RecordBankTransaction($"-{paid} EUR Remb. Pret");
            NotifyChanged();
            return true;
        }

        public bool BuyHouse(int houseIndex)
        {
            if (houseIndex < 1 || houseIndex >= HousePrices.Length) return false;
            if (houseIndex <= ownedHouseIndex) return false;
            int price = HousePrices[houseIndex];
            if (!TrySpendCash(price)) return false;

            ownedHouseIndex = houseIndex;
            QuestProgressTracker.Instance?.NotifyHousePurchased(houseIndex);
            SaveCareerToPrefs();
            NotifyChanged();
            return true;
        }

        public bool BuyVan(int price = 600)
        {
            if (ownsVan) return false;
            if (!TrySpendCash(price)) return false;
            ownsVan = true;
            SaveCareerToPrefs();
            NotifyChanged();
            return true;
        }

        public void RestoreEnergy(float amount)
        {
            energy = Mathf.Clamp(energy + amount, 0f, 100f);
            NotifyChanged();
        }

        public void ApplyFoodBoost(float energyRestore, float speedBoostSeconds)
        {
            energy = Mathf.Clamp(energy + Mathf.Max(0f, energyRestore), 0f, 100f);
            if (speedBoostSeconds > 0f)
                workshopSpeedBoostRemaining = Mathf.Max(workshopSpeedBoostRemaining, speedBoostSeconds);
            NotifyChanged();
        }

        public void StoreFoodInHomeFridge(int count = 1)
        {
            homeFridgeStockCount += Mathf.Max(1, count);
            NotifyChanged();
        }

        public void ConsumeWorkEnergy(float amount)
        {
            float factor = workshopSpeedBoostRemaining > 0f ? 0.70f : 1.0f;
            energy = Mathf.Clamp(energy - amount * factor, 5f, 100f);
            NotifyChanged();
        }

        public void SleepAndSave(FPSInteractionController player)
        {
            dayNumber++;
            energy = 100f;

            // Remboursement automatique d'un petit interet de pret (5%) si dette active
            if (loanDebt > 0)
            {
                int interest = Mathf.Max(10, Mathf.RoundToInt(loanDebt * 0.05f));
                if (cash >= interest) cash -= interest;
                else loanDebt += interest;
            }

            if (player != null && homeSpawnPoints != null
                && ownedHouseIndex >= 0 && ownedHouseIndex < homeSpawnPoints.Length
                && homeSpawnPoints[ownedHouseIndex] != null)
            {
                Transform sp = homeSpawnPoints[ownedHouseIndex];
                CharacterController cc = player.GetComponent<CharacterController>();
                if (cc != null) cc.enabled = false;
                player.transform.SetPositionAndRotation(sp.position, sp.rotation);
                if (cc != null) cc.enabled = true;
            }

            SaveCareerToPrefs();
            NotifyChanged();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip,
                player != null ? player.transform.position : transform.position, 0.7f);
        }

        public void AddAdvancedMaterial(string kind, int amount = 1)
        {
            if (kind == "plywood") plywoodCount += amount;
            else if (kind == "glass") glassCount += amount;
            else if (kind == "fabric") fabricCount += amount;
            else if (kind == "hinges") hingesCount += amount;
            NotifyChanged();
        }

        public void ConsumeAdvancedMaterials(int plywood, int glass, int fabric, int hinges)
        {
            plywoodCount = Mathf.Max(0, plywoodCount - plywood);
            glassCount = Mathf.Max(0, glassCount - glass);
            fabricCount = Mathf.Max(0, fabricCount - fabric);
            hingesCount = Mathf.Max(0, hingesCount - hinges);
            NotifyChanged();
        }

        public void ApplyLoadedSaveData(SaveGameData data)
        {
            if (data == null) return;
            cash = data.cash;
            bankBalance = data.bankBalance;
            savingsBalance = data.savingsBalance;
            loanDebt = data.loanDebt;
            dayNumber = Mathf.Max(1, data.dayNumber);
            energy = Mathf.Clamp(data.energy, 5f, 100f);
            totalFurnitureSold = data.totalFurnitureSold;
            ownedHouseIndex = Mathf.Clamp(data.ownedHouseIndex, 0, HouseNames.Length - 1);
            ownsVan = data.ownsVan;
            plywoodCount = data.plywoodCount;
            glassCount = data.glassCount;
            fabricCount = data.fabricCount;
            hingesCount = data.hingesCount;

            _unlockedTools.Clear();
            if (data.unlockedTools != null && data.unlockedTools.Count > 0)
            {
                for (int i = 0; i < data.unlockedTools.Count; i++)
                    _unlockedTools.Add((WorkshopToolType)data.unlockedTools[i]);
            }
            else
            {
                _unlockedTools.Add(WorkshopToolType.ScieAMain);
                _unlockedTools.Add(WorkshopToolType.RabotBois);
                _unlockedTools.Add(WorkshopToolType.CiseauBois);
            }
            // Outils de fixation etape par etape et tracage libre toujours disponibles sur l'etabli
            _unlockedTools.Add(WorkshopToolType.Tracage);
            _unlockedTools.Add(WorkshopToolType.Colle);
            _unlockedTools.Add(WorkshopToolType.Visseuse);
            _unlockedTools.Add(WorkshopToolType.Tournevis);

            _unlockedMachines.Clear();
            if (data.unlockedMachines != null)
            {
                for (int i = 0; i < data.unlockedMachines.Count; i++)
                {
                    SavedMachineEntry entry = data.unlockedMachines[i];
                    _unlockedMachines.Add((WorkshopMachineId)entry.machineId);
                    if (machineObjects != null && entry.machineId >= 0 && entry.machineId < machineObjects.Length
                        && machineObjects[entry.machineId] != null && entry.position.sqrMagnitude > 0.01f)
                    {
                        machineObjects[entry.machineId].transform.position = entry.position;
                        machineObjects[entry.machineId].transform.eulerAngles = entry.eulerAngles;
                    }
                }
            }

            ApplyUnlockStatesToScene();
            NotifyChanged();
        }

        public void SaveCareerToPrefs()
        {
            SaveGameManager.Instance?.SaveGame();
            PlayerPrefs.SetInt("Career_Cash", cash);
            PlayerPrefs.SetInt("Career_Bank", bankBalance);
            PlayerPrefs.SetInt("Career_Loan", loanDebt);
            PlayerPrefs.SetInt("Career_Day", dayNumber);
            PlayerPrefs.SetInt("Career_House", ownedHouseIndex);
            PlayerPrefs.SetInt("Career_Van", ownsVan ? 1 : 0);
            PlayerPrefs.Save();
        }

        public string GetCompactHudSummary()
        {
            string house = ownedHouseIndex >= 0 && ownedHouseIndex < HouseNames.Length
                ? HouseNames[ownedHouseIndex] : "Caravane";
            return $"J{dayNumber} | {cash} EUR | NRJ {Mathf.RoundToInt(energy)}% | {house}";
        }

        private void NotifyChanged()
        {
            RefreshDiegeticDisplays();
            OnCareerChanged?.Invoke();
        }

        public void RefreshDiegeticDisplays()
        {
            string house = ownedHouseIndex >= 0 && ownedHouseIndex < HouseNames.Length
                ? HouseNames[ownedHouseIndex] : "Caravane";
            string vanState = ownsVan ? "OUI" : "NON";
            string summary =
                $"REGISTRE ATELIER - JOUR {dayNumber}\n" +
                $"CASH : {cash} EUR | BANQUE : {bankBalance} EUR\n" +
                $"PRET : {loanDebt} EUR | ENERGIE : {Mathf.RoundToInt(energy)}%\n" +
                $"LOGEMENT : {house} | FOURGON : {vanState}\n" +
                $"MACHINES : {_unlockedMachines.Count}/9 | VENTES : {totalFurnitureSold}";

            if (officeLedgerText != null) officeLedgerText.text = summary;
            if (caravanStatusText != null)
                caravanStatusText.text = $"CARAVANE - JOUR {dayNumber}\nENERGIE : {Mathf.RoundToInt(energy)}%\nDORMIR & SAUVEGARDER";
        }
    }
}

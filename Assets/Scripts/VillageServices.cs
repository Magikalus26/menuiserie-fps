using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Centralise tous les services du village ouvert :
    /// - Magasin_Brico_Materiaux (rayons bois, outils electriques/finition, grosses machines + quai de chargement)
    /// - Batiment_Poste_Banque (guichet, ATM depot/retrait, emprunt / remboursement)
    /// - Batiment_Mairie (achat des titres de propriete des 5 maisons du village + fourgon Trafic)
    /// - Batiment_Supermarche (achat nourriture/boissons restaurant l'energie)
    /// - Porte_Garage_Atelier (ouverture coulissante) & Lits Caravane/Maisons (sommeil + sauvegarde)
    /// </summary>
    public class VillageServices : MonoBehaviour
    {
        [Header("Prefabs de bois & quai de chargement Brico Materiaux")]
        public Transform bricoLoadingDockPoint;
        public GameObject plancheBrutePrefab;
        public GameObject poutreBrutePrefab;
        public GameObject boisMassifPrefab;
        public GameObject panneauLargePrefab;
        public GameObject contreplaquePrefab;
        public GameObject verrePrefab;
        public GameObject coussinPrefab;
        public GameObject boiteCharnieresPrefab;

        [Header("Affichages diegetiques 3D dans le village")]
        public TextMesh bricoBoardText;
        public TextMesh bankAtmText;
        public TextMesh mairieBoardText;
        public TextMesh supermarcheBoardText;

        [Header("Porte de garage de l'atelier")]
        public Transform garageDoorTransform;
        [SerializeField] private float garageOpenHeight = 2.85f;
        private Vector3 _garageClosedPos;
        private bool _garageOpen;

        // Selections interactives sur les comptoirs physiques
        private int _selectedWoodIndex;      // 0..3 bois bruts
        private int _selectedAdvMatIndex;    // 0=Contreplaque, 1=Verre, 2=Tissu, 3=Charnieres/Coulisses/Poignees
        private int _selectedToolPackIndex;  // 0=Visseuse, 1=Perceuse, 2=Tournevis+Marteau, 3=Kit Finition
        private int _selectedMachineIndex;   // 0..8 (WorkshopMachineId)
        private int _selectedHouseIndex = 1; // 1..5 (Maison_1..5)
        private int _bricoDockSpawnCounter;

        private readonly List<int> _pendingWoodCart = new List<int>();
        private int _pendingCartTotal;

        private static readonly string[] WoodOfferNames = { "Planche Pin", "Poutre Chene", "Bois Massif Noyer", "Panneau Erable" };
        private static readonly int[] WoodOfferPrices = { 25, 30, 45, 55 };

        private static readonly string[] AdvMatNames = { "Plaque Contreplaque", "Plaque de Verre", "Coussin Tissu", "Boite Charnieres/Poignees" };
        private static readonly string[] AdvMatKeys  = { "plywood", "glass", "fabric", "hinges" };
        private static readonly int[] AdvMatPrices   = { 35, 45, 30, 25 };

        private static readonly string[] ToolPackNames = { "Visseuse sans fil", "Perceuse + Forets", "Tournevis & Marteau", "Kit Tracage/Colle/Vernis" };
        private static readonly int[] ToolPackPrices = { 90, 110, 45, 75 };

        private void Start()
        {
            if (garageDoorTransform != null)
                _garageClosedPos = garageDoorTransform.localPosition;

            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged += RefreshAllDisplays;

            RefreshAllDisplays();
        }

        private void OnDestroy()
        {
            if (CareerProgressionManager.Instance != null)
                CareerProgressionManager.Instance.OnCareerChanged -= RefreshAllDisplays;
        }

        private void Update()
        {
            if (garageDoorTransform != null)
            {
                Vector3 target = _garageClosedPos + (_garageOpen ? new Vector3(0f, garageOpenHeight, 0f) : Vector3.zero);
                garageDoorTransform.localPosition = Vector3.Lerp(garageDoorTransform.localPosition, target, Time.deltaTime * 4.5f);
            }
        }

        public string GetServiceLabel(string actionId, int param)
        {
            CareerProgressionManager career = CareerProgressionManager.Instance;
            switch (actionId)
            {
                case "garage_door":
                    return _garageOpen ? "FERMER GARAGE" : "OUVRIR GARAGE";
                case "sleep_bed":
                    return "DORMIR & SAUVEGARDER";
                case "office_save":
                    return "SAUVEGARDER CARRIERE (PC)";
                case "brico_advmat_cycle":
                    return $"MAT. : {AdvMatNames[_selectedAdvMatIndex]} ({AdvMatPrices[_selectedAdvMatIndex]} EUR)";
                case "brico_advmat_buy":
                    return $"ACHETER {AdvMatNames[_selectedAdvMatIndex]} ({AdvMatPrices[_selectedAdvMatIndex]} EUR)";
                case "brico_wood_cycle":
                    return $"BOIS : {WoodOfferNames[_selectedWoodIndex]} ({WoodOfferPrices[_selectedWoodIndex]} EUR)";
                case "brico_wood_add":
                    return $"AJOUTER {WoodOfferNames[_selectedWoodIndex]} (+{WoodOfferPrices[_selectedWoodIndex]} EUR)";
                case "brico_tool_cycle":
                    return $"OUTIL : {ToolPackNames[_selectedToolPackIndex]} ({ToolPackPrices[_selectedToolPackIndex]} EUR)";
                case "brico_tool_buy":
                    return $"ACHETER {ToolPackNames[_selectedToolPackIndex]} ({ToolPackPrices[_selectedToolPackIndex]} EUR)";
                case "brico_machine_cycle":
                    return $"MACHINE : {CareerProgressionManager.MachineNames[_selectedMachineIndex]}";
                case "brico_machine_buy":
                {
                    WorkshopMachineId mid = (WorkshopMachineId)_selectedMachineIndex;
                    if (career != null && career.IsMachineUnlocked(mid))
                        return "DEJA INSTALLEE";
                    return $"ACHETER {CareerProgressionManager.MachineNames[_selectedMachineIndex]} ({CareerProgressionManager.MachinePrices[_selectedMachineIndex]} EUR)";
                }
                case "brico_checkout":
                    return _pendingCartTotal > 0 ? $"PAYER CHARIOT ({_pendingCartTotal} EUR)" : "CHARIOT VIDE";
                case "bank_deposit":
                    return "DEPOSER 100 EUR";
                case "bank_withdraw":
                    return "RETIRER 100 EUR";
                case "bank_loan":
                    return "EMPRUNTER 500 EUR";
                case "bank_repay":
                    return "REMBOURSER 250 EUR";
                case "mairie_house_cycle":
                    return $"VOIR : {CareerProgressionManager.HouseNames[_selectedHouseIndex]}";
                case "mairie_house_buy":
                    if (career != null && career.ownedHouseIndex >= _selectedHouseIndex)
                        return "DEJA PROPRIETAIRE";
                    return $"ACHETER {CareerProgressionManager.HouseNames[_selectedHouseIndex]} ({CareerProgressionManager.HousePrices[_selectedHouseIndex]} EUR)";
                case "mairie_van_buy":
                    if (career != null && career.ownsVan) return "FOURGON ACHETE";
                    return "ACHETER FOURGON TRAFIC (600 EUR)";
                case "super_snack":
                    return "CAFE & SANDWICH (15 EUR / +40% NRJ)";
                case "super_meal":
                    return "REPAS COMPLET (30 EUR / 100% NRJ)";
                default:
                    return "INTERAGIR";
            }
        }

        public bool ExecuteServiceAction(FPSInteractionController player, string actionId, int param, Vector3 soundPos)
        {
            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (career == null) return false;

            switch (actionId)
            {
                case "garage_door":
                    _garageOpen = !_garageOpen;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, soundPos, 0.8f);
                    return true;

                case "sleep_bed":
                    career.SleepAndSave(player);
                    return true;

                case "office_save":
                    SaveGameManager.Instance?.SaveGame();
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, soundPos, 0.8f);
                    career.RefreshDiegeticDisplays();
                    return true;

                case "brico_advmat_cycle":
                    _selectedAdvMatIndex = (_selectedAdvMatIndex + 1) % AdvMatNames.Length;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, soundPos, 0.6f);
                    RefreshAllDisplays();
                    return true;

                case "brico_advmat_buy":
                {
                    int price = AdvMatPrices[_selectedAdvMatIndex];
                    if (!career.TrySpendCash(price))
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, soundPos, 0.75f);
                        return true;
                    }
                    career.AddAdvancedMaterial(AdvMatKeys[_selectedAdvMatIndex], 1);
                    SpawnAdvancedMaterialOnDock(_selectedAdvMatIndex);
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, soundPos, 0.85f);
                    RefreshAllDisplays();
                    return true;
                }

                case "brico_wood_cycle":
                    _selectedWoodIndex = (_selectedWoodIndex + 1) % WoodOfferNames.Length;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, soundPos, 0.6f);
                    RefreshAllDisplays();
                    return true;

                case "brico_wood_add":
                    _pendingWoodCart.Add(_selectedWoodIndex);
                    _pendingCartTotal += WoodOfferPrices[_selectedWoodIndex];
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, soundPos, 0.65f);
                    RefreshAllDisplays();
                    return true;

                case "brico_checkout":
                    if (_pendingWoodCart.Count == 0)
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, soundPos, 0.5f);
                        return true;
                    }
                    if (!career.TrySpendCash(_pendingCartTotal))
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, soundPos, 0.8f);
                        return true;
                    }
                    SpawnPurchasedWoodOnDock();
                    _pendingWoodCart.Clear();
                    _pendingCartTotal = 0;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, soundPos, 0.9f);
                    RefreshAllDisplays();
                    return true;

                case "brico_tool_cycle":
                    _selectedToolPackIndex = (_selectedToolPackIndex + 1) % ToolPackNames.Length;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, soundPos, 0.6f);
                    RefreshAllDisplays();
                    return true;

                case "brico_tool_buy":
                    return PurchaseToolPack(career, _selectedToolPackIndex, soundPos);

                case "brico_machine_cycle":
                    _selectedMachineIndex = (_selectedMachineIndex + 1) % CareerProgressionManager.MachineNames.Length;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, soundPos, 0.6f);
                    RefreshAllDisplays();
                    return true;

                case "brico_machine_buy":
                {
                    WorkshopMachineId mid = (WorkshopMachineId)_selectedMachineIndex;
                    int price = CareerProgressionManager.MachinePrices[_selectedMachineIndex];
                    if (career.IsMachineUnlocked(mid) || !career.TrySpendCash(price))
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, soundPos, 0.75f);
                        return true;
                    }
                    career.UnlockMachine(mid);
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, soundPos, 0.95f);
                    RefreshAllDisplays();
                    return true;
                }

                case "bank_deposit":
                    PlayResultSound(career.DepositToBank(100), soundPos);
                    return true;

                case "bank_withdraw":
                    PlayResultSound(career.WithdrawFromBank(100), soundPos);
                    return true;

                case "bank_loan":
                    PlayResultSound(career.TakeLoan(500), soundPos);
                    return true;

                case "bank_repay":
                    PlayResultSound(career.RepayLoan(250), soundPos);
                    return true;

                case "mairie_house_cycle":
                    _selectedHouseIndex++;
                    if (_selectedHouseIndex >= CareerProgressionManager.HouseNames.Length)
                        _selectedHouseIndex = 1;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, soundPos, 0.6f);
                    RefreshAllDisplays();
                    return true;

                case "mairie_house_buy":
                    PlayResultSound(career.BuyHouse(_selectedHouseIndex), soundPos);
                    return true;

                case "mairie_van_buy":
                    PlayResultSound(career.BuyVan(600), soundPos);
                    return true;

                case "super_snack":
                    if (career.TrySpendCash(15))
                    {
                        career.RestoreEnergy(40f);
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, soundPos, 0.8f);
                    }
                    else
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, soundPos, 0.7f);
                    }
                    return true;

                case "super_meal":
                    if (career.TrySpendCash(30))
                    {
                        career.RestoreEnergy(100f);
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, soundPos, 0.85f);
                    }
                    else
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, soundPos, 0.7f);
                    }
                    return true;
            }

            return false;
        }

        private bool PurchaseToolPack(CareerProgressionManager career, int packIndex, Vector3 soundPos)
        {
            int price = ToolPackPrices[packIndex];
            if (!career.TrySpendCash(price))
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, soundPos, 0.75f);
                return true;
            }

            switch (packIndex)
            {
                case 0: career.UnlockTool(WorkshopToolType.Visseuse); break;
                case 1: career.UnlockTool(WorkshopToolType.Perceuse); break;
                case 2:
                    career.UnlockTool(WorkshopToolType.Tournevis);
                    career.UnlockTool(WorkshopToolType.Marteau);
                    break;
                case 3:
                    career.UnlockTool(WorkshopToolType.Tracage);
                    career.UnlockTool(WorkshopToolType.Colle);
                    career.UnlockTool(WorkshopToolType.SerreJoint);
                    career.UnlockTool(WorkshopToolType.Pinceau);
                    break;
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, soundPos, 0.9f);
            RefreshAllDisplays();
            return true;
        }

        private void SpawnAdvancedMaterialOnDock(int idx)
        {
            Vector3 dockBase = bricoLoadingDockPoint != null
                ? bricoLoadingDockPoint.position
                : transform.position + new Vector3(-28f, 0.6f, 2f);
            GameObject prefab = idx == 0 ? contreplaquePrefab : (idx == 1 ? verrePrefab : (idx == 2 ? coussinPrefab : boiteCharnieresPrefab));
            if (prefab == null) return;
            int stackIdx = _bricoDockSpawnCounter++;
            Vector3 pos = dockBase + new Vector3(0.85f, 0.30f + (stackIdx % 4) * 0.14f, (stackIdx % 2) * 0.55f);
            GameObject go = Instantiate(prefab, pos, Quaternion.identity);
            go.name = $"{prefab.name}_Achete_{stackIdx + 1}";
        }

        private void SpawnPurchasedWoodOnDock()
        {
            Vector3 dockBase = bricoLoadingDockPoint != null
                ? bricoLoadingDockPoint.position
                : transform.position + new Vector3(-28f, 0.6f, 2f);

            for (int i = 0; i < _pendingWoodCart.Count; i++)
            {
                int offer = _pendingWoodCart[i];
                GameObject prefab = plancheBrutePrefab;
                WoodSpecies sp = WoodSpecies.Pin;
                if (offer == 1) { prefab = poutreBrutePrefab; sp = WoodSpecies.Chene; }
                else if (offer == 2) { prefab = boisMassifPrefab; sp = WoodSpecies.Noyer; }
                else if (offer == 3) { prefab = panneauLargePrefab; sp = WoodSpecies.Erable; }

                if (prefab == null) continue;

                int stackIdx = _bricoDockSpawnCounter++;
                Vector3 pos = dockBase + new Vector3((stackIdx % 3) * 0.45f - 0.45f, 0.35f + (stackIdx / 3) * 0.16f, 0f);
                GameObject go = Instantiate(prefab, pos, Quaternion.identity);
                go.name = $"{prefab.name}_Achete_{stackIdx + 1}";
                WoodData wd = go.GetComponent<WoodData>();
                if (wd != null) wd.SetSpecies(sp);
            }
        }

        private static void PlayResultSound(bool ok, Vector3 pos)
        {
            AudioSource.PlayClipAtPoint(
                ok ? WorkshopAudioSynthesizer.DeliveryChimeClip : WorkshopAudioSynthesizer.WoodCrackWarningClip,
                pos, 0.8f);
        }

        public void RefreshAllDisplays()
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            int cash = c != null ? c.cash : 150;
            int bank = c != null ? c.bankBalance : 0;
            int debt = c != null ? c.loanDebt : 0;

            if (bricoBoardText != null)
            {
                bricoBoardText.text =
                    $"BRICO MATERIAUX\n" +
                    $"CHARIOT : {_pendingWoodCart.Count} ART. ({_pendingCartTotal} EUR)\n" +
                    $"BOIS : {WoodOfferNames[_selectedWoodIndex]} ({WoodOfferPrices[_selectedWoodIndex]} EUR)\n" +
                    $"MACHINE : {CareerProgressionManager.MachineNames[_selectedMachineIndex]}";
            }

            if (bankAtmText != null)
            {
                bankAtmText.text =
                    $"POSTE & BANQUE\n" +
                    $"CASH : {cash} EUR\n" +
                    $"COMPTE : {bank} EUR\n" +
                    $"PRET : {debt} / 1500 EUR";
            }

            if (mairieBoardText != null)
            {
                string currentHouse = c != null && c.ownedHouseIndex < CareerProgressionManager.HouseNames.Length
                    ? CareerProgressionManager.HouseNames[c.ownedHouseIndex] : "Caravane";
                mairieBoardText.text =
                    $"MAIRIE - TITRES PROPRIETE\n" +
                    $"ACTUEL : {currentHouse}\n" +
                    $"OFFRE : {CareerProgressionManager.HouseNames[_selectedHouseIndex]}\n" +
                    $"PRIX : {CareerProgressionManager.HousePrices[_selectedHouseIndex]} EUR";
            }

            if (supermarcheBoardText != null)
            {
                int nrj = c != null ? Mathf.RoundToInt(c.energy) : 100;
                supermarcheBoardText.text =
                    $"SUPERMARCHE VILLAGE\n" +
                    $"ENERGIE : {nrj}%\n" +
                    $"SNACK 15 EUR | REPAS 30 EUR";
            }
        }
    }
}

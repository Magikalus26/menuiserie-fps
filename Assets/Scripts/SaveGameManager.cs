using System;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using UnityEngine;

namespace MenuiserieFPS
{
    [Serializable]
    public class SavedMachineEntry
    {
        public int machineId;
        public Vector3 position;
        public Vector3 eulerAngles;
    }

    [Serializable]
    public class SavedFurnitureEntry
    {
        public string furnitureName;
        public int saleValue;
        public bool isVarnished;
        public Vector3 position;
        public Vector3 eulerAngles;
    }

    [Serializable]
    public class SaveGameData
    {
        public int version = 1;
        public int cash = 150;
        public int bankBalance = 0;
        public int savingsBalance = 0;
        public int loanDebt = 0;
        public int dayNumber = 1;
        public float energy = 100f;
        public int totalFurnitureSold = 0;
        public int ownedHouseIndex = 0;
        public bool ownsVan = false;
        public Vector3 vanPosition;
        public Vector3 vanEuler;
        public int wallPanelCount;

        // Materiaux avances (Contreplaque, Verre, Tissu, Charnieres)
        public int plywoodCount;
        public int glassCount;
        public int fabricCount;
        public int hingesCount;

        // Personnalisation OS Renault Trafic 2026 (8 couleurs x 8 themes + 3 stations radio)
        public int traficAccentColorIndex = 0;
        public int traficThemeIndex = 0;
        public int traficRadioStationIndex = 0;
        public bool traficRadioOn = false;
        public float traficRadioVolume = 0.55f;

        public List<int> unlockedTools = new List<int>();
        public List<SavedMachineEntry> unlockedMachines = new List<SavedMachineEntry>();
        public List<SavedFurnitureEntry> activeFurniture = new List<SavedFurnitureEntry>();

        // Progression reelle du Quest Book & Eau Caravane
        public List<string> completedQuestIds = new List<string>();
        public float caravanWaterPercent = 0f;
        public bool traficEngineStarted = false;
        public int bricoPinePlanksPicked = 0;
        public int bricoCheckoutsPaid = 0;
        public bool paidMaterialsBroughtToWorkshop = false;
        public int planksCutOnSaw = 0;
        public int stoolsAssembled = 0;
        public int boutiqueSalesCompleted = 0;
        public bool bankAtmBalanceChecked = false;
        public bool advancedMachinePurchased = false;
        public bool firstHousePurchased = false;
    }

    /// <summary>
    /// Systeme complet de sauvegarde de carriere (automatique & manuelle via lit ou ordinateur du bureau a l'etage).
    /// Persiste l'argent, proprietes, fourgon, outils/machines/panneaux muraux, materiaux et meubles en cours
    /// via PlayerPrefs + LocalStorage natif WebGL (Safari iOS iPhone 16e).
    /// </summary>
    public class SaveGameManager : MonoBehaviour
    {
        public const string SaveStorageKey = "MenuiserieFPS_CareerSave_V1";

        public static SaveGameManager Instance { get; private set; }

        [Header("Sauvegarde automatique")]
        [SerializeField] private float autoSaveIntervalSeconds = 35f;
        public bool loadOnStart = false;

        public string LastSavedJson { get; private set; }
        public int SaveCount { get; private set; }

        private float _autoSaveTimer;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void WebLocalStorage_SetItem(string key, string value);
        [DllImport("__Internal")]
        private static extern string WebLocalStorage_GetItem(string key);
        [DllImport("__Internal")]
        private static extern void WebLocalStorage_RemoveItem(string key);
#endif

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            _autoSaveTimer = autoSaveIntervalSeconds;
            if (loadOnStart && HasSavedGame())
                LoadGame();
        }

        private void Update()
        {
            FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
            if (fps == null || !fps.GameplayEnabled) return;

            _autoSaveTimer -= Time.deltaTime;
            if (_autoSaveTimer <= 0f)
            {
                _autoSaveTimer = autoSaveIntervalSeconds;
                SaveGame();
            }
        }

        public bool HasSavedGame()
        {
            string raw = ReadRawStorage();
            return !string.IsNullOrEmpty(raw);
        }

        public string SaveGame()
        {
            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (career == null) return string.Empty;

            SaveGameData data = new SaveGameData
            {
                cash = career.cash,
                bankBalance = career.bankBalance,
                savingsBalance = career.savingsBalance,
                loanDebt = career.loanDebt,
                dayNumber = career.dayNumber,
                energy = career.energy,
                totalFurnitureSold = career.totalFurnitureSold,
                ownedHouseIndex = career.ownedHouseIndex,
                ownsVan = career.ownsVan,
                plywoodCount = career.plywoodCount,
                glassCount = career.glassCount,
                fabricCount = career.fabricCount,
                hingesCount = career.hingesCount,
                wallPanelCount = FindObjectsByType<ShadowBoardSlot>(FindObjectsInactive.Include).Length
            };

            TraficVehicleController trafic = FindAnyObjectByType<TraficVehicleController>();
            if (trafic != null)
            {
                data.vanPosition = trafic.transform.position;
                data.vanEuler = trafic.transform.eulerAngles;
                if (trafic.embeddedOS != null)
                {
                    data.traficAccentColorIndex = trafic.embeddedOS.AccentColorIndex;
                    data.traficThemeIndex = trafic.embeddedOS.VisualThemeIndex;
                    data.traficRadioStationIndex = trafic.embeddedOS.SelectedStationIndex;
                    data.traficRadioOn = trafic.embeddedOS.IsRadioPlaying;
                    data.traficRadioVolume = trafic.embeddedOS.RadioVolume;
                }
                else if (trafic.infotainmentOS != null)
                {
                    data.traficAccentColorIndex = trafic.infotainmentOS.AccentColorIndex;
                    data.traficThemeIndex = trafic.infotainmentOS.VisualThemeIndex;
                    data.traficRadioStationIndex = trafic.infotainmentOS.SelectedStationIndex;
                    data.traficRadioOn = trafic.infotainmentOS.IsRadioPlaying;
                    data.traficRadioVolume = trafic.infotainmentOS.RadioVolume;
                }
            }
            else
            {
                VanController van = FindAnyObjectByType<VanController>();
                if (van != null)
                {
                    data.vanPosition = van.transform.position;
                    data.vanEuler = van.transform.eulerAngles;
                }
            }

            foreach (WorkshopToolType t in Enum.GetValues(typeof(WorkshopToolType)))
            {
                if (t != WorkshopToolType.None && career.IsToolUnlocked(t))
                    data.unlockedTools.Add((int)t);
            }

            if (career.machineObjects != null)
            {
                for (int i = 0; i < career.machineObjects.Length; i++)
                {
                    if (!career.IsMachineUnlocked((WorkshopMachineId)i)) continue;
                    GameObject mObj = career.machineObjects[i];
                    data.unlockedMachines.Add(new SavedMachineEntry
                    {
                        machineId = i,
                        position = mObj != null ? mObj.transform.position : Vector3.zero,
                        eulerAngles = mObj != null ? mObj.transform.eulerAngles : Vector3.zero
                    });
                }
            }

            FinishedFurniture[] furnitures = FindObjectsByType<FinishedFurniture>(FindObjectsInactive.Exclude);
            for (int i = 0; i < furnitures.Length; i++)
            {
                FinishedFurniture ff = furnitures[i];
                if (ff == null || ff.isDelivered) continue;
                data.activeFurniture.Add(new SavedFurnitureEntry
                {
                    furnitureName = ff.furnitureName,
                    saleValue = ff.saleValue,
                    isVarnished = ff.isVarnished,
                    position = ff.transform.position,
                    eulerAngles = ff.transform.eulerAngles
                });
            }

            if (DiegeticQuestBook.Instance != null)
                data.completedQuestIds = DiegeticQuestBook.Instance.ExportCompletedQuestIds();

            if (QuestProgressTracker.Instance != null)
            {
                QuestProgressTracker qt = QuestProgressTracker.Instance;
                data.caravanWaterPercent = CaravaneWaterSystem.Instance != null
                    ? Mathf.Max(qt.caravanWaterPercent, CaravaneWaterSystem.Instance.WaterLevelPercent)
                    : qt.caravanWaterPercent;
                data.traficEngineStarted = qt.traficEngineStarted;
                data.bricoPinePlanksPicked = qt.bricoPinePlanksPicked;
                data.bricoCheckoutsPaid = qt.bricoCheckoutsPaid;
                data.paidMaterialsBroughtToWorkshop = qt.paidMaterialsBroughtToWorkshop;
                data.planksCutOnSaw = qt.planksCutOnSaw;
                data.stoolsAssembled = qt.stoolsAssembled;
                data.boutiqueSalesCompleted = qt.boutiqueSalesCompleted;
                data.bankAtmBalanceChecked = qt.bankAtmBalanceChecked;
                data.advancedMachinePurchased = qt.advancedMachinePurchased;
                data.firstHousePurchased = qt.firstHousePurchased;
            }

            string json = JsonUtility.ToJson(data);
            WriteRawStorage(json);
            LastSavedJson = json;
            SaveCount++;
            return json;
        }

        public bool LoadGame()
        {
            string json = ReadRawStorage();
            if (string.IsNullOrEmpty(json)) return false;

            SaveGameData data = JsonUtility.FromJson<SaveGameData>(json);
            if (data == null) return false;

            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (career == null) return false;

            career.ApplyLoadedSaveData(data);

            TraficVehicleController trafic = FindAnyObjectByType<TraficVehicleController>();
            if (trafic != null)
            {
                if (data.vanPosition.sqrMagnitude > 0.01f)
                {
                    trafic.transform.position = data.vanPosition;
                    trafic.transform.eulerAngles = data.vanEuler;
                }
                trafic.embeddedOS?.ApplySavedCustomization(
                    data.traficAccentColorIndex,
                    data.traficThemeIndex,
                    data.traficRadioStationIndex,
                    data.traficRadioOn,
                    data.traficRadioVolume);
                trafic.infotainmentOS?.ApplySavedCustomization(
                    data.traficAccentColorIndex,
                    data.traficThemeIndex,
                    data.traficRadioStationIndex,
                    data.traficRadioOn,
                    data.traficRadioVolume);
                trafic.RefreshVanLabel();
            }
            else
            {
                VanController van = FindAnyObjectByType<VanController>();
                if (van != null && data.vanPosition.sqrMagnitude > 0.01f)
                {
                    van.transform.position = data.vanPosition;
                    van.transform.eulerAngles = data.vanEuler;
                    van.RefreshVanLabel();
                }
            }

            if (QuestProgressTracker.Instance != null)
            {
                QuestProgressTracker qt = QuestProgressTracker.Instance;
                qt.caravanWaterPercent = data.caravanWaterPercent;
                qt.traficEngineStarted = data.traficEngineStarted;
                qt.bricoPinePlanksPicked = data.bricoPinePlanksPicked;
                qt.bricoCheckoutsPaid = data.bricoCheckoutsPaid;
                qt.paidMaterialsBroughtToWorkshop = data.paidMaterialsBroughtToWorkshop;
                qt.planksCutOnSaw = data.planksCutOnSaw;
                qt.stoolsAssembled = data.stoolsAssembled;
                qt.boutiqueSalesCompleted = data.boutiqueSalesCompleted;
                qt.bankAtmBalanceChecked = data.bankAtmBalanceChecked;
                qt.advancedMachinePurchased = data.advancedMachinePurchased;
                qt.firstHousePurchased = data.firstHousePurchased;
            }
            if (CaravaneWaterSystem.Instance != null)
                CaravaneWaterSystem.Instance.SetWaterLevelFromSave(data.caravanWaterPercent);
            if (DiegeticQuestBook.Instance != null)
                DiegeticQuestBook.Instance.ImportCompletedQuestIds(data.completedQuestIds);

            // Restaure les meubles artisanaux places (ex. decoration dans Maison_1_Studio)
            if (data.activeFurniture != null && data.activeFurniture.Count > 0)
            {
                FinishedFurniture[] existing = FindObjectsByType<FinishedFurniture>(FindObjectsInactive.Exclude);
                for (int i = 0; i < data.activeFurniture.Count; i++)
                {
                    SavedFurnitureEntry e = data.activeFurniture[i];
                    bool alreadyExists = false;
                    for (int k = 0; k < existing.Length; k++)
                    {
                        if (existing[k] != null && Vector3.Distance(existing[k].transform.position, e.position) < 0.35f)
                        {
                            alreadyExists = true;
                            break;
                        }
                    }
                    if (!alreadyExists)
                        RestoreSavedFurnitureProxy(e);
                }
            }
            if (PlayerHouseController.Maison1Instance != null)
            {
                PlayerHouseController.Maison1Instance.RefreshOwnershipVisuals();
                PlayerHouseController.Maison1Instance.CountFurnitureInside();
            }

            return true;
        }

        private static void RestoreSavedFurnitureProxy(SavedFurnitureEntry e)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = string.IsNullOrEmpty(e.furnitureName) ? "Meuble_Artisanal" : e.furnitureName;
            go.transform.position = e.position;
            go.transform.eulerAngles = e.eulerAngles;
            go.transform.localScale = new Vector3(0.55f, 0.50f, 0.55f);

            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.mass = 5f;
            rb.linearDamping = 0.6f;

            FinishedFurniture ff = go.AddComponent<FinishedFurniture>();
            ff.furnitureName = e.furnitureName;
            ff.saleValue = e.saleValue;
            ff.isVarnished = e.isVarnished;
            go.AddComponent<DiegeticHighlight>();
        }

        public void ClearSave()
        {
            PlayerPrefs.DeleteKey(SaveStorageKey);
            PlayerPrefs.Save();
#if UNITY_WEBGL && !UNITY_EDITOR
            try { WebLocalStorage_RemoveItem(SaveStorageKey); } catch { }
#endif
            LastSavedJson = string.Empty;
        }

        private static void WriteRawStorage(string json)
        {
            PlayerPrefs.SetString(SaveStorageKey, json);
            PlayerPrefs.Save();
#if UNITY_WEBGL && !UNITY_EDITOR
            try { WebLocalStorage_SetItem(SaveStorageKey, json); } catch { }
#endif
        }

        private static string ReadRawStorage()
        {
#if UNITY_WEBGL && !UNITY_EDITOR
            try
            {
                string webVal = WebLocalStorage_GetItem(SaveStorageKey);
                if (!string.IsNullOrEmpty(webVal)) return webVal;
            }
            catch { }
#endif
            return PlayerPrefs.GetString(SaveStorageKey, string.Empty);
        }
    }
}

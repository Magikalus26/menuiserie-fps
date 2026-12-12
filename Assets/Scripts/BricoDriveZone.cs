using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    /// <summary>
    /// Zone Drive couverte (10 m x 8 m) attenante a Magasin_Brico_Grand pour le Renault Trafic 2026 :
    /// - Barriere levante automatique Drive_Barriere a l'approche du fourgon ou du joueur
    /// - Borne de retrait diegetique Drive_Borne_Retrait (lots de bois en gros, bois massif brut, machines lourdes)
    /// - Livraison immediate sur le quai Drive + chargement direct en soute du Renault Trafic 2026 !
    /// </summary>
    public class BricoDriveZone : MonoBehaviour, IWorkshopMachineInteractable
    {
        public Transform barrierPivot;
        public Transform driveScreenMount;
        public Transform driveLoadingDockPoint;
        public BricoStoreManager storeManager;
        public float barrierDetectRadius = 8.0f;

        private struct DriveBundle
        {
            public string Name;
            public int Price;
            public string Kind; // "pin_pack", "chene_pack", "noyer_pack", "erable_pack", "adv_pack", "machine"
            public int MachineIndex;
        }

        private readonly List<DriveBundle> _bundles = new List<DriveBundle>();
        private readonly List<GameObject> _dockedSpawnedItems = new List<GameObject>();

        private int _selectedIndex;
        private Quaternion _barrierClosedRot;
        private float _barrierAngle;
        private TraficVehicleController _trafic;
        private FPSInteractionController _player;

        private Text _titleTxt;
        private Text _offerTxt;
        private Text _statusTxt;
        private float _feedbackTimer;
        private string _feedbackMsg = "";

        private void Awake()
        {
            _bundles.Add(new DriveBundle { Name = "Lot 4 Planches Pin (Drive)", Price = 85, Kind = "pin_pack" });
            _bundles.Add(new DriveBundle { Name = "Lot 4 Poutres Chene (Drive)", Price = 110, Kind = "chene_pack" });
            _bundles.Add(new DriveBundle { Name = "Lot 3 Bois Massif Noyer", Price = 125, Kind = "noyer_pack" });
            _bundles.Add(new DriveBundle { Name = "Lot 2 Panneaux Erable", Price = 100, Kind = "erable_pack" });
            _bundles.Add(new DriveBundle { Name = "Pack CP + Verre + Charnieres", Price = 95, Kind = "adv_pack" });

            for (int m = 0; m < CareerProgressionManager.MachineNames.Length; m++)
            {
                _bundles.Add(new DriveBundle
                {
                    Name = $"Machine : {CareerProgressionManager.MachineNames[m]}",
                    Price = CareerProgressionManager.MachinePrices[m],
                    Kind = "machine",
                    MachineIndex = m
                });
            }
        }

        private void Start()
        {
            if (barrierPivot != null)
                _barrierClosedRot = barrierPivot.localRotation;

            _trafic = Object.FindAnyObjectByType<TraficVehicleController>();
            _player = Object.FindAnyObjectByType<FPSInteractionController>();
            BuildDriveScreenUI();
            RefreshUI();
        }

        private void Update()
        {
            if (_feedbackTimer > 0f)
            {
                _feedbackTimer -= Time.deltaTime;
                if (_feedbackTimer <= 0f)
                {
                    _feedbackMsg = "";
                    RefreshUI();
                }
            }

            if (barrierPivot == null) return;
            if (_trafic == null) _trafic = Object.FindAnyObjectByType<TraficVehicleController>();
            if (_player == null) _player = Object.FindAnyObjectByType<FPSInteractionController>();

            Vector3 gatePos = barrierPivot.position;
            bool shouldOpen = false;
            if (_trafic != null && Vector3.Distance(_trafic.transform.position, gatePos) <= barrierDetectRadius)
                shouldOpen = true;
            if (_player != null && Vector3.Distance(_player.transform.position, gatePos) <= 4.2f)
                shouldOpen = true;

            float targetAngle = shouldOpen ? 82f : 0f;
            _barrierAngle = Mathf.MoveTowards(_barrierAngle, targetAngle, Time.deltaTime * 110f);
            // Leve la barriere vers le haut autour de l'axe Z local
            barrierPivot.localRotation = _barrierClosedRot * Quaternion.Euler(0f, 0f, _barrierAngle);
        }

        public bool IsTraficInDriveZone()
        {
            if (_trafic == null) _trafic = Object.FindAnyObjectByType<TraficVehicleController>();
            if (_trafic == null || driveLoadingDockPoint == null) return false;
            return Vector3.Distance(_trafic.transform.position, driveLoadingDockPoint.position) <= 8.5f;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            DriveBundle b = _bundles[_selectedIndex];
            if (actionTag == "drive_cycle")
                return $"LOT DRIVE : {b.Name} ({b.Price} EUR) [E]";
            if (actionTag == "drive_load_van")
                return IsTraficInDriveZone()
                    ? $"CHARGER QUAI DANS TRAFIC ({_dockedSpawnedItems.Count}) [E]"
                    : "GARER RENAULT TRAFIC SOUS LE DRIVE";

            if (b.Kind == "machine" && CareerProgressionManager.Instance != null
                && CareerProgressionManager.Instance.IsMachineUnlocked((WorkshopMachineId)b.MachineIndex))
            {
                return $"{b.Name} (DEJA INSTALLEE)";
            }
            return $"COMMANDER & PAYER {b.Name} ({b.Price} EUR) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "drive_cycle")
            {
                _selectedIndex = (_selectedIndex + 1) % _bundles.Count;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.65f);
                RefreshUI();
                return true;
            }

            if (actionTag == "drive_load_van")
            {
                LoadDockedItemsIntoTrafic();
                return true;
            }

            return PurchaseSelectedDriveBundle();
        }

        private bool PurchaseSelectedDriveBundle()
        {
            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (career == null) return false;

            DriveBundle b = _bundles[_selectedIndex];
            if (b.Kind == "machine" && career.IsMachineUnlocked((WorkshopMachineId)b.MachineIndex))
            {
                SetFeedback("MACHINE DEJA INSTALLEE !");
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.6f);
                return true;
            }

            if (!career.TrySpendCardOrCash(b.Price))
            {
                SetFeedback($"FONDS INSUFFISANTS ({b.Price} EUR)");
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.85f);
                return true;
            }

            if (b.Kind == "machine")
            {
                career.UnlockMachine((WorkshopMachineId)b.MachineIndex);
                SetFeedback($"MACHINE LIVREE : {CareerProgressionManager.MachineNames[b.MachineIndex]} !");
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.95f);
                return true;
            }

            SpawnDriveBundleOnDock(b.Kind);
            QuestProgressTracker.Instance?.NotifyBricoPurchasePaid(1);
            if (IsTraficInDriveZone())
            {
                SetFeedback("LOT LIVRE SUR QUAI DRIVE (PRET POUR TRAFIC) !");
            }
            else
            {
                SetFeedback("LOT LIVRE SUR QUAI DRIVE !");
            }
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.92f);
            return true;
        }

        private void SpawnDriveBundleOnDock(string kind)
        {
            if (storeManager == null || driveLoadingDockPoint == null) return;
            Vector3 origin = driveLoadingDockPoint.position;

            if (kind == "adv_pack")
            {
                CareerProgressionManager.Instance?.AddAdvancedMaterial("plywood", 2);
                CareerProgressionManager.Instance?.AddAdvancedMaterial("glass", 1);
                CareerProgressionManager.Instance?.AddAdvancedMaterial("hinges", 2);
                SpawnDockPiece(storeManager.contreplaquePrefab, origin + new Vector3(0f, 0.3f, -0.4f), WoodSpecies.Pin);
                SpawnDockPiece(storeManager.verrePrefab, origin + new Vector3(0f, 0.45f, 0.1f), WoodSpecies.Pin);
                SpawnDockPiece(storeManager.boiteCharnieresPrefab, origin + new Vector3(0f, 0.35f, 0.55f), WoodSpecies.Pin);
                return;
            }

            GameObject prefab = storeManager.plancheBrutePrefab;
            WoodSpecies essence = WoodSpecies.Pin;
            int count = 4;

            if (kind == "chene_pack") { prefab = storeManager.poutreBrutePrefab; essence = WoodSpecies.Chene; count = 4; }
            else if (kind == "noyer_pack") { prefab = storeManager.boisMassifPrefab; essence = WoodSpecies.Noyer; count = 3; }
            else if (kind == "erable_pack") { prefab = storeManager.panneauLargePrefab; essence = WoodSpecies.Erable; count = 2; }

            for (int i = 0; i < count; i++)
            {
                Vector3 pos = origin + new Vector3(0f, 0.25f + i * 0.16f, (i % 2 == 0 ? -0.25f : 0.25f));
                SpawnDockPiece(prefab, pos, essence);
            }
        }

        private void SpawnDockPiece(GameObject prefab, Vector3 pos, WoodSpecies essence)
        {
            if (prefab == null) return;
            GameObject go = Object.Instantiate(prefab, pos, Quaternion.identity);
            go.SetActive(true);
            WoodCraftPiece wc = go.GetComponent<WoodCraftPiece>();
            if (wc != null && wc.Data != null)
            {
                wc.Data.species = essence;
                wc.Data.ApplySpeciesMaterial();
            }
            BricoMerchandiseItem bm = go.GetComponent<BricoMerchandiseItem>() ?? go.AddComponent<BricoMerchandiseItem>();
            bm.isPaid = true;
            bm.category = BricoProductCategory.WoodPlank;
            _dockedSpawnedItems.Add(go);
        }

        private void LoadDockedItemsIntoTrafic()
        {
            CleanupDockList();
            if (!IsTraficInDriveZone() || _trafic == null)
            {
                SetFeedback("GAREZ LE RENAULT TRAFIC SOUS LE DRIVE !");
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.7f);
                return;
            }

            int loaded = 0;
            for (int i = _dockedSpawnedItems.Count - 1; i >= 0; i--)
            {
                GameObject item = _dockedSpawnedItems[i];
                if (item == null) continue;
                Rigidbody rb = item.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.isKinematic = false;
                    rb.linearVelocity = Vector3.zero;
                }
                // Place proprement dans la soute du Renault Trafic (y=0.68..1.25, z local arriere)
                Vector3 localCargo = new Vector3((loaded % 2 == 0 ? -0.32f : 0.32f), 0.65f + (loaded / 2) * 0.16f, -0.65f - (loaded % 3) * 0.45f);
                item.transform.SetParent(_trafic.transform, false);
                item.transform.localPosition = localCargo;
                item.transform.localRotation = Quaternion.identity;
                if (rb != null) rb.isKinematic = true;
                _dockedSpawnedItems.RemoveAt(i);
                loaded++;
            }

            if (loaded > 0)
            {
                SetFeedback($"{loaded} ARTICLES CHARGES DANS LE TRAFIC !");
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.9f);
            }
            else
            {
                SetFeedback("QUAI VIDE — COMMANDEZ D'ABORD UN LOT");
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.6f);
            }
        }

        private void CleanupDockList()
        {
            for (int i = _dockedSpawnedItems.Count - 1; i >= 0; i--)
                if (_dockedSpawnedItems[i] == null) _dockedSpawnedItems.RemoveAt(i);
        }

        private void SetFeedback(string msg)
        {
            _feedbackMsg = msg;
            _feedbackTimer = 3.5f;
            RefreshUI();
        }

        private void RefreshUI()
        {
            if (_offerTxt == null) return;
            DriveBundle b = _bundles[_selectedIndex];
            _offerTxt.text = $"LOT {_selectedIndex + 1}/{_bundles.Count}\n{b.Name}\nPRIX : {b.Price} EUR";
            _statusTxt.text = !string.IsNullOrEmpty(_feedbackMsg)
                ? _feedbackMsg
                : (IsTraficInDriveZone() ? "RENAULT TRAFIC DETECTE — PRET A CHARGER" : "GAREZ VOTRE FOURGON SOUS L'AUVENT DRIVE");
        }

        private void BuildDriveScreenUI()
        {
            Transform host = driveScreenMount != null ? driveScreenMount : transform;
            GameObject canvasGo = new GameObject("DriveKioskUI");
            canvasGo.transform.SetParent(host, false);
            // Oriente vers +X (vers la piste Drive et le Renault Trafic gare)
            canvasGo.transform.localPosition = new Vector3(0.03f, 0f, 0f);
            canvasGo.transform.localRotation = Quaternion.Euler(0f, -90f, 0f);
            canvasGo.transform.localScale = Vector3.one * 0.0014f;

            Canvas canvas = canvasGo.AddComponent<Canvas>();
            canvas.renderMode = RenderMode.WorldSpace;
            RectTransform rt = canvasGo.GetComponent<RectTransform>();
            rt.sizeDelta = new Vector2(360f, 280f);

            Image bg = canvasGo.AddComponent<Image>();
            bg.color = new Color(0.09f, 0.12f, 0.18f, 0.96f);

            Font font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            _titleTxt = CreateTxt(canvasGo.transform, font, "DRIVE BRICO — RETRAIT VEHICULE", 18, FontStyle.Bold,
                new Color(0.98f, 0.78f, 0.10f), new Vector2(0f, 108f), new Vector2(340f, 36f));
            _offerTxt = CreateTxt(canvasGo.transform, font, "", 19, FontStyle.Bold,
                Color.white, new Vector2(0f, 18f), new Vector2(334f, 118f));
            _statusTxt = CreateTxt(canvasGo.transform, font, "", 14, FontStyle.Bold,
                new Color(0.32f, 0.88f, 0.45f), new Vector2(0f, -96f), new Vector2(334f, 52f));
        }

        private static Text CreateTxt(Transform p, Font f, string s, int sz, FontStyle st, Color c, Vector2 pos, Vector2 d)
        {
            GameObject g = new GameObject("Txt");
            g.transform.SetParent(p, false);
            RectTransform rt = g.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = d;
            Text t = g.AddComponent<Text>();
            t.font = f;
            t.text = s;
            t.fontSize = sz;
            t.fontStyle = st;
            t.color = c;
            t.alignment = TextAnchor.MiddleCenter;
            return t;
        }
    }
}

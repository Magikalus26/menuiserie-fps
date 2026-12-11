using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    public enum TraficOSApp
    {
        Home = 0,
        GpsMap = 1,
        Radio = 2,
        Settings = 3
    }

    /// <summary>
    /// Mini-OS embarque OpenR Link 100 % diegetique rendu directement sur Trafic_Ecran_OS :
    /// - Boot logo Renault 2026 a l'insertion de la carte (ACC).
    /// - Barre permanente (horloge, Accueil, GPS, Radio, Parametres).
    /// - App 1 : Map / GPS temps reel du village avec icone Trafic dynamique & trace d'itineraire cliquable (10 lieux).
    /// - App 2 : Radio 3 stations distinctes (Village FM 98.4, Atelier Rock 102.8, Nuit Synth 106.5) + Power + Volume + Equaliseur.
    /// - App 3 : Personnalisation complete 8 Couleurs d'accentuation x 8 Themes visuels + LED d'ambiance habitacle + sauvegarde auto.
    /// - Optimisation iPhone 16e : rafraichissement plafonne a 24 FPS a proximite et desactive a distance.
    /// </summary>
    public class TraficInfotainmentOS : MonoBehaviour
    {
        public TraficVehicleController vehicle;
        public Transform screenTransform; // Trafic_Ecran_OS
        public BoxCollider screenCollider;

        public bool IsPoweredOn { get; private set; }
        public TraficOSApp ActiveApp { get; private set; } = TraficOSApp.Home;
        public int AccentColorIndex { get; private set; } = 0; // 0..7
        public int VisualThemeIndex { get; private set; } = 0; // 0..7
        public int SelectedStationIndex { get; private set; } = 0; // 0..2
        public bool IsRadioPlaying { get; private set; }
        public float RadioVolume { get; private set; } = 0.55f;
        public int SelectedGpsDestinationIndex { get; private set; } = 1; // Brico par defaut

        public Color CurrentAccentColor => AccentColors[Mathf.Clamp(AccentColorIndex, 0, AccentColors.Length - 1)];

        // 8 Couleurs d'accentuation
        public static readonly string[] AccentNames =
        {
            "Bleu Alpine", "Orange Renault", "Vert Emeraude", "Rouge Racing",
            "Violet Neon", "Jaune Solaire", "Cyan Glacier", "Or Champagne"
        };

        public static readonly Color[] AccentColors =
        {
            new Color(0.12f, 0.53f, 0.90f), // 1. Bleu Alpine
            new Color(1.00f, 0.43f, 0.00f), // 2. Orange Renault
            new Color(0.06f, 0.73f, 0.51f), // 3. Vert Emeraude
            new Color(0.90f, 0.22f, 0.21f), // 4. Rouge Racing
            new Color(0.66f, 0.33f, 0.97f), // 5. Violet Neon
            new Color(0.98f, 0.80f, 0.08f), // 6. Jaune Solaire
            new Color(0.02f, 0.71f, 0.83f), // 7. Cyan Glacier
            new Color(0.83f, 0.69f, 0.22f)  // 8. Or Champagne
        };

        // 8 Themes visuels complets (bg, panel, dock, textMain, textSub, decoTint)
        public struct ThemeStyle
        {
            public string Name;
            public Color Bg;
            public Color Panel;
            public Color Dock;
            public Color TextMain;
            public Color TextSub;
            public Color Deco;
        }

        public static readonly ThemeStyle[] Themes =
        {
            new ThemeStyle { Name = "Sombre Carbone",      Bg = new Color(0.08f,0.09f,0.11f), Panel = new Color(0.14f,0.16f,0.20f), Dock = new Color(0.05f,0.06f,0.08f), TextMain = Color.white,                  TextSub = new Color(0.72f,0.76f,0.82f), Deco = new Color(0.22f,0.25f,0.30f,0.5f) },
            new ThemeStyle { Name = "Clair Minimal",       Bg = new Color(0.92f,0.94f,0.96f), Panel = new Color(0.83f,0.86f,0.90f), Dock = new Color(0.78f,0.82f,0.86f), TextMain = new Color(0.10f,0.12f,0.16f), TextSub = new Color(0.32f,0.36f,0.42f), Deco = new Color(0.65f,0.70f,0.76f,0.4f) },
            new ThemeStyle { Name = "Retro Atelier Bois",  Bg = new Color(0.22f,0.14f,0.09f), Panel = new Color(0.32f,0.21f,0.13f), Dock = new Color(0.15f,0.09f,0.05f), TextMain = new Color(0.98f,0.92f,0.80f), TextSub = new Color(0.84f,0.72f,0.56f), Deco = new Color(0.45f,0.30f,0.18f,0.5f) },
            new ThemeStyle { Name = "Cyberpunk Grille",    Bg = new Color(0.07f,0.03f,0.14f), Panel = new Color(0.14f,0.06f,0.24f), Dock = new Color(0.04f,0.01f,0.09f), TextMain = new Color(0.95f,0.88f,1.00f), TextSub = new Color(0.65f,0.92f,1.00f), Deco = new Color(0.70f,0.12f,0.85f,0.4f) },
            new ThemeStyle { Name = "Blueprint Technique", Bg = new Color(0.05f,0.18f,0.36f), Panel = new Color(0.08f,0.26f,0.48f), Dock = new Color(0.03f,0.12f,0.26f), TextMain = new Color(0.92f,0.97f,1.00f), TextSub = new Color(0.68f,0.85f,1.00f), Deco = new Color(0.32f,0.62f,0.95f,0.45f) },
            new ThemeStyle { Name = "Nature Foret",        Bg = new Color(0.07f,0.18f,0.12f), Panel = new Color(0.12f,0.27f,0.18f), Dock = new Color(0.05f,0.12f,0.08f), TextMain = new Color(0.94f,0.98f,0.92f), TextSub = new Color(0.72f,0.88f,0.74f), Deco = new Color(0.24f,0.52f,0.32f,0.45f) },
            new ThemeStyle { Name = "Luxe Cuir & Or",      Bg = new Color(0.16f,0.10f,0.08f), Panel = new Color(0.24f,0.16f,0.12f), Dock = new Color(0.10f,0.06f,0.04f), TextMain = new Color(0.98f,0.90f,0.66f), TextSub = new Color(0.84f,0.74f,0.52f), Deco = new Color(0.78f,0.62f,0.22f,0.45f) },
            new ThemeStyle { Name = "Mode Nuit Rouge",     Bg = new Color(0.07f,0.02f,0.02f), Panel = new Color(0.16f,0.04f,0.04f), Dock = new Color(0.04f,0.01f,0.01f), TextMain = new Color(1.00f,0.45f,0.42f), TextSub = new Color(0.82f,0.28f,0.26f), Deco = new Color(0.65f,0.10f,0.10f,0.45f) }
        };

        // 3 Stations Radio distinctes
        public static readonly string[] RadioStationNames =
        {
            "Village FM 98.4 - Chill/Cosy",
            "Atelier Rock 102.8",
            "Nuit Synth 106.5"
        };

        private struct GpsLandmark
        {
            public string ShortName;
            public string FullName;
            public Vector2 WorldXZ;
        }

        private static readonly GpsLandmark[] Landmarks =
        {
            new GpsLandmark { ShortName = "ATELIER", FullName = "Atelier Principal", WorldXZ = new Vector2(0f, 0.5f) },
            new GpsLandmark { ShortName = "BRICO",   FullName = "Grand Brico & Drive", WorldXZ = new Vector2(-36f, -6f) },
            new GpsLandmark { ShortName = "MAIRIE",  FullName = "Mairie du Village", WorldXZ = new Vector2(0f, -32f) },
            new GpsLandmark { ShortName = "BANQUE",  FullName = "Poste & Banque",    WorldXZ = new Vector2(-14f, -31f) },
            new GpsLandmark { ShortName = "SUPER",   FullName = "Supermarche",       WorldXZ = new Vector2(19.5f, -25f) },
            new GpsLandmark { ShortName = "M1",      FullName = "Maison 1 Studio",   WorldXZ = new Vector2(-24f, -56f) },
            new GpsLandmark { ShortName = "M2",      FullName = "Maison 2 Pavillon", WorldXZ = new Vector2(-8f, -56f) },
            new GpsLandmark { ShortName = "M3",      FullName = "Maison 3 Famille",  WorldXZ = new Vector2(10f, -56f) },
            new GpsLandmark { ShortName = "M4",      FullName = "Maison 4 Bourg.",   WorldXZ = new Vector2(39f, -26f) },
            new GpsLandmark { ShortName = "M5",      FullName = "Maison 5 Villa",    WorldXZ = new Vector2(39f, -4f) }
        };

        // Canvas & UI Elements
        private const float CanvasW = 560f;
        private const float CanvasH = 340f;
        private const float CanvasScale = 0.0005f;

        private Canvas _osCanvas;
        private RectTransform _rootRect;
        private Image _bgImage;
        private Image _decoStripeImage;
        private Image _dockBgImage;
        private Text _clockText;
        private Text _topStatusText;

        // Boot splash
        private GameObject _bootPanel;
        private float _bootTimer;

        // App panels
        private GameObject _homePanel;
        private GameObject _gpsPanel;
        private GameObject _radioPanel;
        private GameObject _settingsPanel;

        // GPS live elements
        private RectTransform _gpsMapArea;
        private RectTransform _gpsVehicleArrow;
        private Image _gpsVehicleArrowImg;
        private RectTransform _gpsRouteLine;
        private Image _gpsRouteLineImg;
        private Text _gpsInfoText;
        private readonly List<Image> _gpsMarkerImgs = new List<Image>();

        // Radio live elements
        private Text _radioStationLabel;
        private Text _radioStatusLabel;
        private Image _radioPowerBtnImg;
        private Image _radioVolFill;
        private readonly Image[] _radioStationBtnImgs = new Image[3];
        private readonly RectTransform[] _eqBars = new RectTransform[8];
        private readonly Image[] _eqBarImgs = new Image[8];
        private AudioSource _radioAudio;

        // Settings live elements
        private Text _settingsSummaryText;
        private readonly Image[] _colorSwatches = new Image[8];
        private readonly Image[] _themeButtons = new Image[8];
        private readonly Image[] _dockTabImgs = new Image[4];

        // Themeable collections
        private readonly List<Image> _themedPanels = new List<Image>();
        private readonly List<Text> _themedMainTexts = new List<Text>();
        private readonly List<Text> _themedSubTexts = new List<Text>();
        private readonly List<Image> _accentHighlights = new List<Image>();

        // Hit-testable virtual OS buttons
        private struct VirtualButton
        {
            public RectTransform Rect;
            public Action OnClick;
        }
        private readonly List<VirtualButton> _buttons = new List<VirtualButton>();

        private float _refreshTimer;
        private float _gameClockMinutes = 10f * 60f + 30f; // 10:30
        private Font _uiFont;

        private void Awake()
        {
            if (vehicle == null) vehicle = GetComponent<TraficVehicleController>();
            if (screenTransform == null) screenTransform = FindDeepChild(transform, "Trafic_Ecran_OS");
            if (screenTransform != null)
            {
                screenCollider = screenTransform.GetComponent<BoxCollider>();
                if (screenCollider == null)
                {
                    screenCollider = screenTransform.gameObject.AddComponent<BoxCollider>();
                    screenCollider.size = new Vector3(0.29f, 0.18f, 0.025f);
                }
            }

            _radioAudio = gameObject.AddComponent<AudioSource>();
            _radioAudio.spatialBlend = 0.75f;
            _radioAudio.loop = true;
            _radioAudio.playOnAwake = false;
            _radioAudio.volume = RadioVolume;

            _uiFont = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            BuildWorldSpaceOS();
            ApplyThemeAndAccent();
            SetAccPower(false);
        }

        public bool IsScreenCollider(Collider col)
        {
            if (col == null || screenTransform == null) return false;
            return col == screenCollider || col.transform == screenTransform || col.transform.IsChildOf(screenTransform);
        }

        public void SetAccPower(bool on)
        {
            IsPoweredOn = on;
            if (_osCanvas == null) return;

            if (on)
            {
                _osCanvas.gameObject.SetActive(true);
                _bootTimer = 1.35f;
                if (_bootPanel != null) _bootPanel.SetActive(true);
                SetAppPanelsVisible(false);
                if (IsRadioPlaying) PlayCurrentRadioStation();
                vehicle?.SetAmbientLedColor(CurrentAccentColor);
            }
            else
            {
                _bootTimer = 0f;
                if (_radioAudio != null && _radioAudio.isPlaying) _radioAudio.Stop();
                _osCanvas.gameObject.SetActive(false);
                vehicle?.SetAmbientLedColor(Color.black);
            }
        }

        public void ApplySavedCustomization(int colorIdx, int themeIdx, int stationIdx, bool radioOn, float radioVol)
        {
            AccentColorIndex = Mathf.Clamp(colorIdx, 0, AccentColors.Length - 1);
            VisualThemeIndex = Mathf.Clamp(themeIdx, 0, Themes.Length - 1);
            SelectedStationIndex = Mathf.Clamp(stationIdx, 0, RadioStationNames.Length - 1);
            IsRadioPlaying = radioOn;
            RadioVolume = Mathf.Clamp01(radioVol > 0.01f ? radioVol : 0.55f);

            ApplyThemeAndAccent();
            RefreshRadioUI();
            if (IsPoweredOn && IsRadioPlaying) PlayCurrentRadioStation();
        }

        public void OpenApp(TraficOSApp app)
        {
            ActiveApp = app;
            if (_bootTimer <= 0f)
                SetAppPanelsVisible(true);
            RefreshDockTabs();
            if (app == TraficOSApp.GpsMap) RefreshGpsMap();
            else if (app == TraficOSApp.Radio) RefreshRadioUI();
            else if (app == TraficOSApp.Settings) RefreshSettingsUI();
        }

        public void SetAccentColor(int index, bool save = true)
        {
            AccentColorIndex = Mathf.Clamp(index, 0, AccentColors.Length - 1);
            ApplyThemeAndAccent();
            RefreshSettingsUI();
            if (save) SaveGameManager.Instance?.SaveGame();
        }

        public void SetVisualTheme(int index, bool save = true)
        {
            VisualThemeIndex = Mathf.Clamp(index, 0, Themes.Length - 1);
            ApplyThemeAndAccent();
            RefreshSettingsUI();
            if (save) SaveGameManager.Instance?.SaveGame();
        }

        public void SelectRadioStation(int index, bool save = true)
        {
            SelectedStationIndex = Mathf.Clamp(index, 0, RadioStationNames.Length - 1);
            IsRadioPlaying = true;
            if (IsPoweredOn) PlayCurrentRadioStation();
            RefreshRadioUI();
            if (save) SaveGameManager.Instance?.SaveGame();
        }

        public void ToggleRadioPower()
        {
            IsRadioPlaying = !IsRadioPlaying;
            if (IsRadioPlaying && IsPoweredOn) PlayCurrentRadioStation();
            else if (_radioAudio != null) _radioAudio.Stop();
            RefreshRadioUI();
            SaveGameManager.Instance?.SaveGame();
        }

        public void AdjustRadioVolume(float delta)
        {
            RadioVolume = Mathf.Clamp(RadioVolume + delta, 0.1f, 1.0f);
            if (_radioAudio != null) _radioAudio.volume = RadioVolume;
            RefreshRadioUI();
            SaveGameManager.Instance?.SaveGame();
        }

        public void SelectGpsDestination(int landmarkIndex)
        {
            SelectedGpsDestinationIndex = Mathf.Clamp(landmarkIndex, 0, Landmarks.Length - 1);
            RefreshGpsMap();
        }

        /// <summary>
        /// Interception 3D Raycast directe sur le maillage Trafic_Ecran_OS -> clic sur le bouton virtuel OS vise !
        /// Fonctionne a l'identique sur PC (viseur E / clic souris) et iPhone 16e (tap tactile direct sur l'ecran).
        /// </summary>
        public bool TryClickScreenRay(Ray ray)
        {
            if (!IsPoweredOn || _osCanvas == null || !_osCanvas.gameObject.activeInHierarchy || screenCollider == null)
                return false;

            if (!screenCollider.Raycast(ray, out RaycastHit hit, 2.4f))
                return false;

            if (_bootTimer > 0f)
            {
                _bootTimer = 0f;
                if (_bootPanel != null) _bootPanel.SetActive(false);
                SetAppPanelsVisible(true);
                return true;
            }

            // Convertit le point 3D d'impact dans le repere local du Canvas (pixels virtuels)
            Vector3 localCanvasPt = _rootRect.InverseTransformPoint(hit.point);
            Vector2 p = new Vector2(localCanvasPt.x, localCanvasPt.y);

            for (int i = _buttons.Count - 1; i >= 0; i--)
            {
                RectTransform rt = _buttons[i].Rect;
                if (rt == null || !rt.gameObject.activeInHierarchy) continue;

                Vector3 ptInBtn = rt.InverseTransformPoint(hit.point);
                if (rt.rect.Contains(new Vector2(ptInBtn.x, ptInBtn.y)))
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, hit.point, 0.5f);
                    _buttons[i].OnClick?.Invoke();
                    return true;
                }
            }
            return true; // L'ecran a bien absorbe le clic
        }

        private void Update()
        {
            _gameClockMinutes = (_gameClockMinutes + Time.deltaTime * 1.5f) % (24f * 60f);

            if (!IsPoweredOn || _osCanvas == null) return;

            // Optimisation iPhone 16e : desactive le rendu de l'ecran OS si le joueur est loin a pied (> 10.5m)
            bool nearPlayer = vehicle != null && vehicle.IsPlayerSeated;
            if (!nearPlayer && Camera.main != null)
            {
                float sqrDist = (Camera.main.transform.position - transform.position).sqrMagnitude;
                nearPlayer = sqrDist <= 10.5f * 10.5f;
            }

            if (_osCanvas.gameObject.activeSelf != nearPlayer)
                _osCanvas.gameObject.SetActive(nearPlayer);
            if (!nearPlayer) return;

            // Animation boot Renault 2026
            if (_bootTimer > 0f)
            {
                _bootTimer -= Time.deltaTime;
                if (_bootTimer <= 0f)
                {
                    if (_bootPanel != null) _bootPanel.SetActive(false);
                    SetAppPanelsVisible(true);
                    RefreshDockTabs();
                    RefreshGpsMap();
                    RefreshRadioUI();
                    RefreshSettingsUI();
                }
                return;
            }

            // Plafonne le rafraichissement dynamique a 24 FPS sur Safari iOS iPhone 16e
            _refreshTimer -= Time.deltaTime;
            if (_refreshTimer > 0f) return;
            _refreshTimer = 1f / 24f;

            int h = Mathf.FloorToInt(_gameClockMinutes / 60f) % 24;
            int m = Mathf.FloorToInt(_gameClockMinutes) % 60;
            if (_clockText != null) _clockText.text = $"{h:00}:{m:00}";
            if (_topStatusText != null)
            {
                string st = vehicle != null && vehicle.IsEngineRunning ? "MOTEUR ON" : "ACC";
                string rad = IsRadioPlaying ? $"FM {SelectedStationIndex + 1}" : "RADIO OFF";
                _topStatusText.text = $"OpenR Link  •  {st}  •  {rad}";
            }

            if (ActiveApp == TraficOSApp.GpsMap)
                RefreshGpsMap();
            else if (ActiveApp == TraficOSApp.Radio)
                AnimateRadioEqualizer();
        }

        private void PlayCurrentRadioStation()
        {
            if (_radioAudio == null) return;
            AudioClip clip = SelectedStationIndex == 0
                ? WorkshopAudioSynthesizer.RadioStation1ChillClip
                : (SelectedStationIndex == 1
                    ? WorkshopAudioSynthesizer.RadioStation2RockClip
                    : WorkshopAudioSynthesizer.RadioStation3SynthClip);
            if (_radioAudio.clip != clip)
                _radioAudio.clip = clip;
            _radioAudio.volume = RadioVolume;
            if (!_radioAudio.isPlaying)
                _radioAudio.Play();
        }

        private void BuildWorldSpaceOS()
        {
            if (screenTransform == null) return;

            GameObject canvasGo = new GameObject("Trafic_OpenR_OS_Canvas");
            canvasGo.transform.SetParent(screenTransform, false);
            // Face conducteur (-Z en Unity sur Trafic_Ecran_OS)
            canvasGo.transform.localPosition = new Vector3(0f, 0f, -0.0045f);
            canvasGo.transform.localRotation = Quaternion.identity;
            canvasGo.transform.localScale = Vector3.one * CanvasScale;

            _osCanvas = canvasGo.AddComponent<Canvas>();
            _osCanvas.renderMode = RenderMode.WorldSpace;
            _rootRect = canvasGo.GetComponent<RectTransform>();
            _rootRect.sizeDelta = new Vector2(CanvasW, CanvasH);

            _bgImage = canvasGo.AddComponent<Image>();

            // Bande decorative subtile en haut
            GameObject decoGo = CreateRect(canvasGo.transform, "DecoStripe", new Vector2(0f, 152f), new Vector2(CanvasW, 36f));
            _decoStripeImage = decoGo.AddComponent<Image>();

            _topStatusText = CreateText(decoGo.transform, "TopStatus", "OpenR Link • ACC", new Vector2(-75f, 0f), new Vector2(380f, 30f), 15, FontStyle.Bold, TextAnchor.MiddleLeft, isMain: true);
            _clockText = CreateText(decoGo.transform, "Clock", "10:30", new Vector2(225f, 0f), new Vector2(90f, 30f), 17, FontStyle.Bold, TextAnchor.MiddleRight, isMain: true);

            // Conteneur principal des apps (entre top bar et dock inferieur)
            BuildHomePanel(canvasGo.transform);
            BuildGpsPanel(canvasGo.transform);
            BuildRadioPanel(canvasGo.transform);
            BuildSettingsPanel(canvasGo.transform);
            BuildDockBar(canvasGo.transform);
            BuildBootSplash(canvasGo.transform);
        }

        private void BuildBootSplash(Transform parent)
        {
            _bootPanel = CreateRect(parent, "BootSplash", Vector2.zero, new Vector2(CanvasW, CanvasH));
            Image bg = _bootPanel.AddComponent<Image>();
            bg.color = new Color(0.04f, 0.05f, 0.08f, 1f);

            // Losange Renault stylise
            GameObject diamond = CreateRect(_bootPanel.transform, "RenaultDiamond", new Vector2(0f, 34f), new Vector2(74f, 74f));
            diamond.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            Image dImg = diamond.AddComponent<Image>();
            dImg.color = Color.white;
            _accentHighlights.Add(dImg);

            CreateRawText(_bootPanel.transform, "BootTitle", "RENAULT TRAFIC 2026", new Vector2(0f, -44f), new Vector2(460f, 42f), 26, FontStyle.Bold, Color.white);
            CreateRawText(_bootPanel.transform, "BootSub", "OpenR Link OS  •  Demarrage...", new Vector2(0f, -80f), new Vector2(420f, 30f), 16, FontStyle.Normal, new Color(0.75f, 0.82f, 0.90f));
        }

        private void BuildDockBar(Transform parent)
        {
            GameObject dock = CreateRect(parent, "DockBar", new Vector2(0f, -142f), new Vector2(CanvasW, 56f));
            _dockBgImage = dock.AddComponent<Image>();

            string[] labels = { "ACCUEIL", "MAP / GPS", "RADIO FM", "THEMES 8x8" };
            TraficOSApp[] apps = { TraficOSApp.Home, TraficOSApp.GpsMap, TraficOSApp.Radio, TraficOSApp.Settings };

            for (int i = 0; i < 4; i++)
            {
                int idx = i;
                TraficOSApp target = apps[i];
                float x = -205f + i * 136.5f;
                Image img = CreateButton(dock.transform, $"Dock_{i}", labels[i], new Vector2(x, 0f), new Vector2(126f, 42f), 14, () => OpenApp(target));
                _dockTabImgs[i] = img;
            }
        }

        private void BuildHomePanel(Transform parent)
        {
            _homePanel = CreateRect(parent, "HomePanel", new Vector2(0f, 10f), new Vector2(536f, 232f));
            CreateText(_homePanel.transform, "HomeWelcome", "TABLEAU DE BORD TRAFIC 2026", new Vector2(0f, 92f), new Vector2(500f, 34f), 19, FontStyle.Bold, TextAnchor.MiddleCenter, isMain: true);

            // 3 Grandes tuiles d'applications
            CreateTileCard(_homePanel.transform, "TileGPS", "MAP / GPS", "Carte live & itineraire village", new Vector2(-172f, -14f), () => OpenApp(TraficOSApp.GpsMap));
            CreateTileCard(_homePanel.transform, "TileRadio", "RADIO FM", "3 stations & equaliseur", new Vector2(0f, -14f), () => OpenApp(TraficOSApp.Radio));
            CreateTileCard(_homePanel.transform, "TileSettings", "THEMES 8x8", "8 couleurs x 8 themes OS", new Vector2(172f, -14f), () => OpenApp(TraficOSApp.Settings));
        }

        private void CreateTileCard(Transform parent, string name, string title, string sub, Vector2 pos, Action onClick)
        {
            GameObject card = CreateRect(parent, name, pos, new Vector2(160f, 148f));
            Image bg = card.AddComponent<Image>();
            _themedPanels.Add(bg);

            GameObject bar = CreateRect(card.transform, "TopAccent", new Vector2(0f, 66f), new Vector2(150f, 8f));
            Image barImg = bar.AddComponent<Image>();
            _accentHighlights.Add(barImg);

            CreateText(card.transform, "T", title, new Vector2(0f, 18f), new Vector2(148f, 36f), 17, FontStyle.Bold, TextAnchor.MiddleCenter, isMain: true);
            CreateText(card.transform, "S", sub, new Vector2(0f, -26f), new Vector2(146f, 54f), 12, FontStyle.Normal, TextAnchor.MiddleCenter, isMain: false);

            _buttons.Add(new VirtualButton { Rect = card.GetComponent<RectTransform>(), OnClick = onClick });
        }

        private void BuildGpsPanel(Transform parent)
        {
            _gpsPanel = CreateRect(parent, "GpsPanel", new Vector2(0f, 10f), new Vector2(536f, 232f));

            // Zone carte vue du dessus (gauche)
            GameObject mapGo = CreateRect(_gpsPanel.transform, "MapViewport", new Vector2(-92f, 4f), new Vector2(340f, 214f));
            _gpsMapArea = mapGo.GetComponent<RectTransform>();
            Image mapBg = mapGo.AddComponent<Image>();
            mapBg.color = new Color(0.14f, 0.24f, 0.16f, 1f);

            // Reseau routier schematique sur la carte
            CreateMapRoad(mapGo.transform, new Vector2(0f, -26f), new Vector2(320f, 12f));  // Avenue principale Est-Ouest
            CreateMapRoad(mapGo.transform, new Vector2(0f, -10f), new Vector2(12f, 190f));  // Axe Nord-Sud Atelier -> Mairie
            CreateMapRoad(mapGo.transform, new Vector2(-60f, -26f), new Vector2(10f, 120f)); // Vers Brico
            CreateMapRoad(mapGo.transform, new Vector2(90f, -20f), new Vector2(10f, 130f));  // Vers Villas

            // Ligne d'itineraire GPS dynamique
            GameObject routeGo = CreateRect(mapGo.transform, "GpsRouteLine", Vector2.zero, new Vector2(10f, 5f));
            _gpsRouteLine = routeGo.GetComponent<RectTransform>();
            _gpsRouteLineImg = routeGo.AddComponent<Image>();
            _accentHighlights.Add(_gpsRouteLineImg);

            // Marqueurs cliquables des 10 lieux du village
            _gpsMarkerImgs.Clear();
            for (int i = 0; i < Landmarks.Length; i++)
            {
                int idx = i;
                Vector2 mapPos = WorldToMapPos(Landmarks[i].WorldXZ);
                GameObject mGo = CreateRect(mapGo.transform, $"LM_{i}", mapPos, new Vector2(44f, 20f));
                Image mImg = mGo.AddComponent<Image>();
                mImg.color = new Color(0.18f, 0.22f, 0.28f, 0.92f);
                _gpsMarkerImgs.Add(mImg);
                CreateRawText(mGo.transform, "Lbl", Landmarks[i].ShortName, Vector2.zero, new Vector2(42f, 18f), 9, FontStyle.Bold, Color.white);
                _buttons.Add(new VirtualButton { Rect = mGo.GetComponent<RectTransform>(), OnClick = () => SelectGpsDestination(idx) });
            }

            // Icone dynamique du Renault Trafic (bouge & tourne en temps reel)
            GameObject arrowGo = CreateRect(mapGo.transform, "TraficArrow", Vector2.zero, new Vector2(16f, 24f));
            _gpsVehicleArrow = arrowGo.GetComponent<RectTransform>();
            _gpsVehicleArrowImg = arrowGo.AddComponent<Image>();
            _gpsVehicleArrowImg.color = Color.white;
            CreateRawText(arrowGo.transform, "A", "▲", Vector2.zero, new Vector2(16f, 24f), 16, FontStyle.Bold, Color.black);

            // Panneau lateral droit : infos itineraire + raccourcis destinations
            GameObject side = CreateRect(_gpsPanel.transform, "GpsSide", new Vector2(174f, 4f), new Vector2(176f, 214f));
            Image sideBg = side.AddComponent<Image>();
            _themedPanels.Add(sideBg);

            _gpsInfoText = CreateText(side.transform, "GpsInfo", "GPS ACTIF\nDestination", new Vector2(0f, 66f), new Vector2(164f, 68f), 12, FontStyle.Bold, TextAnchor.MiddleCenter, isMain: true);

            // 5 boutons rapides vers les lieux clefs
            int[] quickIdx = { 0, 1, 2, 3, 4 };
            for (int q = 0; q < quickIdx.Length; q++)
            {
                int target = quickIdx[q];
                CreateButton(side.transform, $"GpsQuick_{q}", Landmarks[target].FullName, new Vector2(0f, 16f - q * 28f), new Vector2(160f, 24f), 11, () => SelectGpsDestination(target));
            }
        }

        private void BuildRadioPanel(Transform parent)
        {
            _radioPanel = CreateRect(parent, "RadioPanel", new Vector2(0f, 10f), new Vector2(536f, 232f));

            // Bandeau station en cours + Power + Volume
            GameObject topCard = CreateRect(_radioPanel.transform, "RadioNow", new Vector2(0f, 70f), new Vector2(520f, 74f));
            _themedPanels.Add(topCard.AddComponent<Image>());

            _radioStationLabel = CreateText(topCard.transform, "StName", RadioStationNames[0], new Vector2(-55f, 14f), new Vector2(380f, 32f), 17, FontStyle.Bold, TextAnchor.MiddleLeft, isMain: true);
            _radioStatusLabel = CreateText(topCard.transform, "StStatus", "RADIO ETEINTE", new Vector2(-55f, -16f), new Vector2(380f, 24f), 13, FontStyle.Normal, TextAnchor.MiddleLeft, isMain: false);
            _radioPowerBtnImg = CreateButton(topCard.transform, "BtnPower", "POWER", new Vector2(198f, 0f), new Vector2(104f, 46f), 15, ToggleRadioPower);

            // Equaliseur anime (8 barres) + Volume
            GameObject midCard = CreateRect(_radioPanel.transform, "RadioEq", new Vector2(0f, -4f), new Vector2(520f, 56f));
            _themedPanels.Add(midCard.AddComponent<Image>());

            for (int b = 0; b < 8; b++)
            {
                GameObject barGo = CreateRect(midCard.transform, $"Eq_{b}", new Vector2(-218f + b * 24f, -18f), new Vector2(16f, 12f));
                RectTransform rt = barGo.GetComponent<RectTransform>();
                rt.pivot = new Vector2(0.5f, 0f);
                Image img = barGo.AddComponent<Image>();
                _eqBars[b] = rt;
                _eqBarImgs[b] = img;
                _accentHighlights.Add(img);
            }

            CreateButton(midCard.transform, "VolMinus", "VOL -", new Vector2(60f, 0f), new Vector2(64f, 36f), 13, () => AdjustRadioVolume(-0.15f));
            GameObject volBg = CreateRect(midCard.transform, "VolBg", new Vector2(142f, 0f), new Vector2(88f, 16f));
            volBg.AddComponent<Image>().color = new Color(0.15f, 0.17f, 0.20f, 1f);
            GameObject volFill = CreateRect(volBg.transform, "VolFill", Vector2.zero, Vector2.zero);
            RectTransform vfRt = volFill.GetComponent<RectTransform>();
            vfRt.anchorMin = Vector2.zero;
            vfRt.anchorMax = new Vector2(RadioVolume, 1f);
            vfRt.offsetMin = Vector2.zero;
            vfRt.offsetMax = Vector2.zero;
            _radioVolFill = volFill.AddComponent<Image>();
            _accentHighlights.Add(_radioVolFill);
            CreateButton(midCard.transform, "VolPlus", "VOL +", new Vector2(222f, 0f), new Vector2(64f, 36f), 13, () => AdjustRadioVolume(0.15f));

            // Exactement 3 stations FM cliquables
            for (int s = 0; s < 3; s++)
            {
                int idx = s;
                float x = -174f + s * 174f;
                _radioStationBtnImgs[s] = CreateButton(_radioPanel.transform, $"Station_{s}", RadioStationNames[s], new Vector2(x, -76f), new Vector2(166f, 66f), 12, () => SelectRadioStation(idx));
            }
        }

        private void BuildSettingsPanel(Transform parent)
        {
            _settingsPanel = CreateRect(parent, "SettingsPanel", new Vector2(0f, 10f), new Vector2(536f, 232f));

            _settingsSummaryText = CreateText(_settingsPanel.transform, "Sum", "Couleur : Bleu Alpine  |  Theme : Sombre Carbone", new Vector2(0f, 96f), new Vector2(520f, 26f), 13, FontStyle.Bold, TextAnchor.MiddleCenter, isMain: true);

            // Rangee des 8 Couleurs d'accentuation
            CreateText(_settingsPanel.transform, "ColTitle", "8 COULEURS D'ACCENTUATION (+ LED HABITACLE) :", new Vector2(0f, 68f), new Vector2(520f, 20f), 11, FontStyle.Bold, TextAnchor.MiddleLeft, isMain: false);
            for (int c = 0; c < 8; c++)
            {
                int idx = c;
                float x = -227.5f + c * 65f;
                GameObject sw = CreateRect(_settingsPanel.transform, $"Color_{c}", new Vector2(x, 36f), new Vector2(58f, 34f));
                Image img = sw.AddComponent<Image>();
                img.color = AccentColors[c];
                _colorSwatches[c] = img;
                CreateRawText(sw.transform, "N", (c + 1).ToString(), Vector2.zero, new Vector2(50f, 28f), 14, FontStyle.Bold, Color.white);
                _buttons.Add(new VirtualButton { Rect = sw.GetComponent<RectTransform>(), OnClick = () => SetAccentColor(idx) });
            }

            // Grille 2x4 des 8 Themes visuels complets
            CreateText(_settingsPanel.transform, "ThmTitle", "8 THEMES VISUELS COMPLETS :", new Vector2(0f, -2f), new Vector2(520f, 20f), 11, FontStyle.Bold, TextAnchor.MiddleLeft, isMain: false);
            for (int t = 0; t < 8; t++)
            {
                int idx = t;
                int row = t / 4;
                int col = t % 4;
                float x = -196f + col * 131f;
                float y = -36f - row * 46f;
                _themeButtons[t] = CreateButton(_settingsPanel.transform, $"Theme_{t}", $"{t + 1}. {Themes[t].Name}", new Vector2(x, y), new Vector2(124f, 38f), 11, () => SetVisualTheme(idx));
            }
        }

        private void SetAppPanelsVisible(bool visible)
        {
            if (_homePanel != null) _homePanel.SetActive(visible && ActiveApp == TraficOSApp.Home);
            if (_gpsPanel != null) _gpsPanel.SetActive(visible && ActiveApp == TraficOSApp.GpsMap);
            if (_radioPanel != null) _radioPanel.SetActive(visible && ActiveApp == TraficOSApp.Radio);
            if (_settingsPanel != null) _settingsPanel.SetActive(visible && ActiveApp == TraficOSApp.Settings);
        }

        private void ApplyThemeAndAccent()
        {
            ThemeStyle th = Themes[Mathf.Clamp(VisualThemeIndex, 0, Themes.Length - 1)];
            Color acc = CurrentAccentColor;

            if (_bgImage != null) _bgImage.color = th.Bg;
            if (_decoStripeImage != null) _decoStripeImage.color = th.Deco;
            if (_dockBgImage != null) _dockBgImage.color = th.Dock;

            for (int i = 0; i < _themedPanels.Count; i++)
                if (_themedPanels[i] != null) _themedPanels[i].color = th.Panel;

            for (int i = 0; i < _themedMainTexts.Count; i++)
                if (_themedMainTexts[i] != null) _themedMainTexts[i].color = th.TextMain;

            for (int i = 0; i < _themedSubTexts.Count; i++)
                if (_themedSubTexts[i] != null) _themedSubTexts[i].color = th.TextSub;

            for (int i = 0; i < _accentHighlights.Count; i++)
                if (_accentHighlights[i] != null) _accentHighlights[i].color = acc;

            RefreshDockTabs();
            if (IsPoweredOn)
                vehicle?.SetAmbientLedColor(acc);
        }

        private void RefreshDockTabs()
        {
            ThemeStyle th = Themes[VisualThemeIndex];
            Color acc = CurrentAccentColor;
            for (int i = 0; i < _dockTabImgs.Length; i++)
            {
                if (_dockTabImgs[i] == null) continue;
                bool active = (int)ActiveApp == i;
                _dockTabImgs[i].color = active ? acc : th.Panel;
            }
        }

        private void RefreshGpsMap()
        {
            if (vehicle == null || _gpsVehicleArrow == null) return;

            Vector2 vanXZ = new Vector2(vehicle.transform.position.x, vehicle.transform.position.z);
            Vector2 vanMap = WorldToMapPos(vanXZ);
            _gpsVehicleArrow.anchoredPosition = vanMap;
            _gpsVehicleArrow.localRotation = Quaternion.Euler(0f, 0f, -vehicle.transform.eulerAngles.y);
            if (_gpsVehicleArrowImg != null) _gpsVehicleArrowImg.color = CurrentAccentColor;

            GpsLandmark dest = Landmarks[SelectedGpsDestinationIndex];
            Vector2 destMap = WorldToMapPos(dest.WorldXZ);

            // Trace la ligne GPS du Trafic vers la destination choisie
            if (_gpsRouteLine != null)
            {
                Vector2 diff = destMap - vanMap;
                float distPx = diff.magnitude;
                _gpsRouteLine.anchoredPosition = (vanMap + destMap) * 0.5f;
                _gpsRouteLine.sizeDelta = new Vector2(distPx, 4.5f);
                _gpsRouteLine.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(diff.y, diff.x) * Mathf.Rad2Deg);
                if (_gpsRouteLineImg != null) _gpsRouteLineImg.color = CurrentAccentColor;
            }

            for (int i = 0; i < _gpsMarkerImgs.Count; i++)
            {
                _gpsMarkerImgs[i].color = (i == SelectedGpsDestinationIndex)
                    ? CurrentAccentColor
                    : new Color(0.16f, 0.20f, 0.26f, 0.90f);
            }

            float distM = Vector2.Distance(vanXZ, dest.WorldXZ);
            if (_gpsInfoText != null)
                _gpsInfoText.text = $"VERS : {dest.FullName.ToUpper()}\nDistance : {Mathf.RoundToInt(distM)} m\nVitesse : {Mathf.RoundToInt(vehicle.CurrentSpeedKmh)} km/h";
        }

        private void RefreshRadioUI()
        {
            if (_radioStationLabel != null)
                _radioStationLabel.text = RadioStationNames[SelectedStationIndex];
            if (_radioStatusLabel != null)
                _radioStatusLabel.text = IsRadioPlaying ? $"EN LECTURE  •  VOL {Mathf.RoundToInt(RadioVolume * 100f)}%" : "RADIO EN VEILLE (APPUYER POWER)";
            if (_radioPowerBtnImg != null)
                _radioPowerBtnImg.color = IsRadioPlaying ? CurrentAccentColor : new Color(0.45f, 0.16f, 0.16f);
            if (_radioVolFill != null)
                _radioVolFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(RadioVolume), 1f);

            ThemeStyle th = Themes[VisualThemeIndex];
            for (int i = 0; i < 3; i++)
            {
                if (_radioStationBtnImgs[i] != null)
                    _radioStationBtnImgs[i].color = (i == SelectedStationIndex) ? CurrentAccentColor : th.Panel;
            }
        }

        private void AnimateRadioEqualizer()
        {
            for (int i = 0; i < _eqBars.Length; i++)
            {
                if (_eqBars[i] == null) continue;
                float h = IsRadioPlaying
                    ? 8f + (0.5f + 0.5f * Mathf.Sin(Time.time * (6.5f + i * 1.4f + SelectedStationIndex * 2.1f) + i)) * 32f * RadioVolume
                    : 4f;
                _eqBars[i].sizeDelta = new Vector2(16f, h);
            }
        }

        private void RefreshSettingsUI()
        {
            if (_settingsSummaryText != null)
                _settingsSummaryText.text = $"Couleur : {AccentNames[AccentColorIndex]}  |  Theme : {Themes[VisualThemeIndex].Name}";

            ThemeStyle th = Themes[VisualThemeIndex];
            for (int t = 0; t < _themeButtons.Length; t++)
            {
                if (_themeButtons[t] != null)
                    _themeButtons[t].color = (t == VisualThemeIndex) ? CurrentAccentColor : th.Panel;
            }
        }

        private static Vector2 WorldToMapPos(Vector2 worldXZ)
        {
            // Mappe X in [-52..+52], Z in [-64..+18] dans le rectangle 340x214
            float nx = Mathf.Clamp((worldXZ.x + 52f) / 104f, 0.06f, 0.94f);
            float nz = Mathf.Clamp((worldXZ.y + 64f) / 82f, 0.08f, 0.92f);
            return new Vector2((nx - 0.5f) * 316f, (nz - 0.5f) * 194f);
        }

        private static void CreateMapRoad(Transform parent, Vector2 pos, Vector2 size)
        {
            GameObject r = CreateRect(parent, "Road", pos, size);
            r.AddComponent<Image>().color = new Color(0.28f, 0.30f, 0.34f, 1f);
        }

        private Image CreateButton(Transform parent, string name, string label, Vector2 pos, Vector2 size, int fontSize, Action onClick)
        {
            GameObject go = CreateRect(parent, name, pos, size);
            Image img = go.AddComponent<Image>();
            _themedPanels.Add(img);
            CreateText(go.transform, "Lbl", label, Vector2.zero, size - new Vector2(8f, 4f), fontSize, FontStyle.Bold, TextAnchor.MiddleCenter, isMain: true);
            _buttons.Add(new VirtualButton { Rect = go.GetComponent<RectTransform>(), OnClick = onClick });
            return img;
        }

        private Text CreateText(Transform parent, string name, string content, Vector2 pos, Vector2 size, int fontSize, FontStyle style, TextAnchor align, bool isMain)
        {
            GameObject go = CreateRect(parent, name, pos, size);
            Text t = go.AddComponent<Text>();
            t.font = _uiFont;
            t.text = content;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.alignment = align;
            t.raycastTarget = false;
            if (isMain) _themedMainTexts.Add(t);
            else _themedSubTexts.Add(t);
            return t;
        }

        private void CreateRawText(Transform parent, string name, string content, Vector2 pos, Vector2 size, int fontSize, FontStyle style, Color col)
        {
            GameObject go = CreateRect(parent, name, pos, size);
            Text t = go.AddComponent<Text>();
            t.font = _uiFont;
            t.text = content;
            t.fontSize = fontSize;
            t.fontStyle = style;
            t.alignment = TextAnchor.MiddleCenter;
            t.color = col;
            t.raycastTarget = false;
        }

        private static GameObject CreateRect(Transform parent, string name, Vector2 pos, Vector2 size)
        {
            GameObject go = new GameObject(name);
            go.transform.SetParent(parent, false);
            RectTransform rt = go.AddComponent<RectTransform>();
            rt.anchoredPosition = pos;
            rt.sizeDelta = size;
            return go;
        }

        private static Transform FindDeepChild(Transform parent, string name)
        {
            foreach (Transform c in parent)
            {
                if (c.name == name) return c;
                Transform f = FindDeepChild(c, name);
                if (f != null) return f;
            }
            return null;
        }
    }
}

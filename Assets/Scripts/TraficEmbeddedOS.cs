using System;
using System.Collections.Generic;
using UnityEngine;
using UnityEngine.UI;

namespace MenuiserieFPS
{
    public enum TraficEmbeddedApp
    {
        Home = 0,
        Map = 1,
        Radio = 2,
        System = 3
    }

    public enum TraficSystemTab
    {
        Personalize = 0,
        VehicleInfo = 1
    }

    /// <summary>
    /// Petit OS embarque 100 % diegetique sur la dalle 3D Trafic_Ecran_OS du Renault Trafic 2026 :
    /// - Ecran noir tant que Carte_Demarrage_Trafic n'est pas inseree ; boot logo Renault des ACC / Moteur.
    /// - Barre permanente (horloge, batterie/carburant, Accueil, MAP, Radio, Systeme).
    /// - App MAP : vraie carte vue du dessus du village rendue par une camera orthographique dediee (12-15 FPS au volant,
    ///   desactivee a distance), fleche Renault Trafic 2026 en direct + 7 destinations cliquables + itineraire.
    /// - App SYSTEME -> PERSONNALISER (8 couleurs d'accentuation pastilles rondes + LED habitacle + 8 themes visuels complets)
    ///   & VEHICULE (kilometrage, batterie/carburant, soute, portes).
    /// - Sauvegarde automatique dans SaveGameManager (PlayerPrefs + LocalStorage WebGL).
    /// - Optimisation 60 FPS iPhone 16e : Canvas & Camera Map desactives a pied loin du camion.
    /// </summary>
    public class TraficEmbeddedOS : MonoBehaviour
    {
        public TraficVehicleController vehicle;
        public Transform screenMount;
        public TraficScreenRaycastInput screenInput;

        public bool IsPoweredOn { get; private set; }
        public TraficEmbeddedApp ActiveApp { get; private set; } = TraficEmbeddedApp.Home;
        public TraficSystemTab ActiveSystemTab { get; private set; } = TraficSystemTab.Personalize;
        public int AccentColorIndex { get; private set; } = 0; // 0..7
        public int VisualThemeIndex { get; private set; } = 0; // 0..7
        public int SelectedStationIndex { get; private set; } = 0; // 0..2
        public bool IsRadioPlaying { get; private set; }
        public float RadioVolume { get; private set; } = 0.55f;
        public int SelectedDestinationIndex { get; private set; } = 2; // Magasin Brico par defaut

        public Color CurrentAccentColor => AccentColors[Mathf.Clamp(AccentColorIndex, 0, AccentColors.Length - 1)];
        public bool IsScreenCanvasActive => _osCanvas != null && _osCanvas.gameObject.activeInHierarchy;
        public bool IsMapCameraEnabled => _mapCamera != null && _mapCamera.enabled;

        // 8 Couleurs d'accentuation (pastilles rondes + LED d'ambiance tableau de bord)
        public static readonly string[] AccentNames =
        {
            "Bleu Alpine", "Orange Renault", "Vert Emeraude", "Rouge Racing",
            "Violet Neon", "Jaune Solaire", "Cyan Glacier", "Or Champagne"
        };

        public static readonly Color[] AccentColors =
        {
            new Color(0.12f, 0.53f, 0.92f), // 1. Bleu Alpine
            new Color(1.00f, 0.44f, 0.04f), // 2. Orange Renault
            new Color(0.06f, 0.74f, 0.48f), // 3. Vert Emeraude
            new Color(0.92f, 0.20f, 0.20f), // 4. Rouge Racing
            new Color(0.66f, 0.32f, 0.98f), // 5. Violet Neon
            new Color(0.98f, 0.80f, 0.08f), // 6. Jaune Solaire
            new Color(0.04f, 0.74f, 0.88f), // 7. Cyan Glacier
            new Color(0.84f, 0.69f, 0.22f)  // 8. Or Champagne
        };

        public struct ThemeStyle
        {
            public string Name;
            public Color Bg;
            public Color Panel;
            public Color Border;
            public Color Dock;
            public Color TextMain;
            public Color TextSub;
            public Color Deco;
        }

        // 8 Themes visuels complets
        public static readonly ThemeStyle[] Themes =
        {
            new ThemeStyle { Name = "Sombre Carbone",      Bg = new Color(0.07f,0.08f,0.11f), Panel = new Color(0.14f,0.16f,0.21f), Border = new Color(0.28f,0.32f,0.38f), Dock = new Color(0.04f,0.05f,0.08f), TextMain = Color.white,                  TextSub = new Color(0.72f,0.78f,0.86f), Deco = new Color(0.20f,0.24f,0.30f,0.9f) },
            new ThemeStyle { Name = "Clair Minimal",       Bg = new Color(0.93f,0.94f,0.96f), Panel = new Color(0.82f,0.85f,0.90f), Border = new Color(0.62f,0.68f,0.75f), Dock = new Color(0.76f,0.80f,0.86f), TextMain = new Color(0.09f,0.11f,0.15f), TextSub = new Color(0.28f,0.33f,0.40f), Deco = new Color(0.70f,0.74f,0.80f,0.9f) },
            new ThemeStyle { Name = "Retro Atelier Bois",  Bg = new Color(0.22f,0.13f,0.07f), Panel = new Color(0.34f,0.21f,0.12f), Border = new Color(0.76f,0.58f,0.24f), Dock = new Color(0.15f,0.09f,0.05f), TextMain = new Color(0.99f,0.93f,0.80f), TextSub = new Color(0.86f,0.74f,0.56f), Deco = new Color(0.46f,0.30f,0.16f,0.9f) },
            new ThemeStyle { Name = "Cyberpunk Grille",    Bg = new Color(0.05f,0.02f,0.12f), Panel = new Color(0.12f,0.05f,0.24f), Border = new Color(0.85f,0.18f,0.95f), Dock = new Color(0.03f,0.01f,0.08f), TextMain = new Color(0.96f,0.90f,1.00f), TextSub = new Color(0.50f,0.95f,1.00f), Deco = new Color(0.55f,0.10f,0.75f,0.9f) },
            new ThemeStyle { Name = "Blueprint Technique", Bg = new Color(0.05f,0.18f,0.38f), Panel = new Color(0.08f,0.27f,0.52f), Border = new Color(0.75f,0.90f,1.00f), Dock = new Color(0.03f,0.12f,0.26f), TextMain = new Color(0.94f,0.98f,1.00f), TextSub = new Color(0.72f,0.88f,1.00f), Deco = new Color(0.22f,0.52f,0.88f,0.9f) },
            new ThemeStyle { Name = "Foret & Nature",      Bg = new Color(0.06f,0.18f,0.11f), Panel = new Color(0.11f,0.28f,0.18f), Border = new Color(0.36f,0.68f,0.44f), Dock = new Color(0.04f,0.11f,0.07f), TextMain = new Color(0.94f,0.98f,0.92f), TextSub = new Color(0.74f,0.90f,0.76f), Deco = new Color(0.20f,0.46f,0.28f,0.9f) },
            new ThemeStyle { Name = "Luxe Cuir & Or",      Bg = new Color(0.16f,0.09f,0.06f), Panel = new Color(0.25f,0.15f,0.10f), Border = new Color(0.86f,0.68f,0.24f), Dock = new Color(0.10f,0.05f,0.03f), TextMain = new Color(0.99f,0.91f,0.68f), TextSub = new Color(0.84f,0.72f,0.48f), Deco = new Color(0.68f,0.52f,0.18f,0.9f) },
            new ThemeStyle { Name = "Mode Nuit Rouge",     Bg = new Color(0.06f,0.01f,0.01f), Panel = new Color(0.16f,0.03f,0.03f), Border = new Color(0.78f,0.14f,0.12f), Dock = new Color(0.03f,0.01f,0.01f), TextMain = new Color(1.00f,0.44f,0.40f), TextSub = new Color(0.82f,0.28f,0.26f), Deco = new Color(0.55f,0.08f,0.08f,0.9f) }
        };

        public static readonly string[] RadioStationNames =
        {
            "Village FM 98.4",
            "Atelier Rock 102.8",
            "Nuit Synth 106.5"
        };

        private struct MapDestination
        {
            public string ShortLabel;
            public string FullName;
            public Vector3 WorldPos;
        }

        // 7 destinations cliquables exactes sur les vraies coordonnees monde du village
        private static readonly MapDestination[] Destinations =
        {
            new MapDestination { ShortLabel = "ATELIER",  FullName = "Mon Atelier",             WorldPos = new Vector3(  0.0f, 0f,   0.5f) },
            new MapDestination { ShortLabel = "BOUTIQUE", FullName = "Boutique Meubles",        WorldPos = new Vector3( 11.5f, 0f,   0.5f) },
            new MapDestination { ShortLabel = "BRICO",    FullName = "Brico-Materiaux (Drive)", WorldPos = new Vector3(-36.0f, 0f,   4.5f) },
            new MapDestination { ShortLabel = "MAIRIE",   FullName = "Mairie",                  WorldPos = new Vector3(  0.0f, 0f, -32.0f) },
            new MapDestination { ShortLabel = "BANQUE",   FullName = "Poste / Banque",          WorldPos = new Vector3(-14.0f, 0f, -31.0f) },
            new MapDestination { ShortLabel = "SUPER",    FullName = "Supermarche",             WorldPos = new Vector3( 19.5f, 0f, -25.0f) },
            new MapDestination { ShortLabel = "MAISONS",  FullName = "Mes Maisons",             WorldPos = new Vector3( -8.0f, 0f, -54.0f) }
        };

        // Dimensions exactes dans la dalle Trafic_Ecran_Boitier (0.305m x 0.202m) -> 0.288m x 0.186m!
        private const float CanvasW = 576f;
        private const float CanvasH = 372f;
        private const float CanvasScale = 0.00050f;
        private const float MapViewportW = 364f;
        private const float MapViewportH = 248f;

        private Canvas _osCanvas;
        private RectTransform _rootRect;
        private Image _bgImage;
        private Image _topBarImage;
        private Image _dockBgImage;
        private Image _screenOffOverlay;
        private Text _topStatusText;
        private Text _topFuelText;
        private Text _clockText;

        // Boot splash
        private GameObject _bootPanel;
        private float _bootTimer;

        // App panels
        private GameObject _homePanel;
        private GameObject _mapPanel;
        private GameObject _radioPanel;
        private GameObject _systemPanel;
        private GameObject _sysPersonalizeTab;
        private GameObject _sysVehicleTab;

        // Live Orthographic Village Map Camera + RenderTexture (12-15 FPS uniquement au volant dans MAP!)
        private Camera _mapCamera;
        private RenderTexture _mapRenderTexture;
        private RawImage _mapRawImage;
        private RectTransform _mapVehicleArrow;
        private Image _mapVehicleArrowImg;
        private RectTransform _mapRouteLine;
        private Image _mapRouteLineImg;
        private Text _mapInfoText;
        private readonly Image[] _mapPinImgs = new Image[Destinations.Length];
        private readonly Image[] _mapQuickBtnImgs = new Image[Destinations.Length];
        private float _mapCamRefreshTimer;

        // Radio UI
        private Text _radioStationLabel;
        private Text _radioStatusLabel;
        private Image _radioPowerBtnImg;
        private Image _radioVolFill;
        private readonly Image[] _radioStationBtnImgs = new Image[3];
        private readonly RectTransform[] _eqBars = new RectTransform[8];
        private AudioSource _radioAudio;

        // System -> Personalize & Vehicle UI
        private Image _tabPersonalizeImg;
        private Image _tabVehicleImg;
        private Text _persSummaryText;
        private readonly Image[] _colorRingImgs = new Image[8];
        private readonly Image[] _themeCardImgs = new Image[8];
        private readonly Image[] _themeBorderImgs = new Image[8];
        private Text _vehTelemetryText;
        private RectTransform _vehFuelBarFill;
        private Image _vehFuelBarImg;
        private readonly Image[] _dockTabImgs = new Image[4];

        // Themeable UI collections
        private readonly List<Image> _themedPanels = new List<Image>();
        private readonly List<Image> _themedBorders = new List<Image>();
        private readonly List<Text> _themedMainTexts = new List<Text>();
        private readonly List<Text> _themedSubTexts = new List<Text>();
        private readonly List<Image> _accentHighlights = new List<Image>();

        // Boutons virtuels cliquables par Raycast 3D (PC & iPhone 16e!)
        private struct VirtualButton
        {
            public RectTransform Rect;
            public string Label;
            public Action OnClick;
        }
        private readonly List<VirtualButton> _buttons = new List<VirtualButton>();

        private float _uiRefreshTimer;
        private float _gameClockMinutes = 10f * 60f + 15f;
        private Font _font;
        private static Sprite _circleSprite;

        private void Awake()
        {
            if (vehicle == null) vehicle = GetComponent<TraficVehicleController>();
            if (screenInput == null) screenInput = GetComponentInChildren<TraficScreenRaycastInput>(true);
            if (screenMount == null && screenInput != null) screenMount = screenInput.transform;
            if (screenInput != null) screenInput.embeddedOS = this;

            _radioAudio = gameObject.AddComponent<AudioSource>();
            _radioAudio.spatialBlend = 0.75f;
            _radioAudio.loop = true;
            _radioAudio.playOnAwake = false;
            _radioAudio.volume = RadioVolume;

            _font = Resources.GetBuiltinResource<Font>("LegacyRuntime.ttf");
            SetupOrthographicVillageMapCamera();
            BuildWorldSpaceOS();
            ApplyThemeAndAccent();
            SetAccPower(false);
        }

        private void OnDestroy()
        {
            if (_mapCamera != null)
            {
                _mapCamera.targetTexture = null;
                Destroy(_mapCamera.gameObject);
            }
            if (_mapRenderTexture != null)
            {
                _mapRenderTexture.Release();
                Destroy(_mapRenderTexture);
            }
        }

        private void SetupOrthographicVillageMapCamera()
        {
            // RenderTexture legere (256x192, sans MSAA) pour un rendu live de la vraie map a 60 FPS iPhone 16e
            _mapRenderTexture = new RenderTexture(256, 192, 16, RenderTextureFormat.Default);
            _mapRenderTexture.antiAliasing = 1;
            _mapRenderTexture.filterMode = FilterMode.Bilinear;
            _mapRenderTexture.Create();

            GameObject camGo = new GameObject("Trafic_Map_OrthoCam");
            // Monde fixe au-dessus du centre du village (ne pivote pas avec le camion, vue nord en haut!)
            camGo.transform.position = new Vector3(-12f, 110f, -20f);
            camGo.transform.rotation = Quaternion.Euler(90f, 0f, 0f);

            _mapCamera = camGo.AddComponent<Camera>();
            _mapCamera.orthographic = true;
            _mapCamera.orthographicSize = 62f;
            _mapCamera.aspect = MapViewportW / MapViewportH;
            _mapCamera.nearClipPlane = 5f;
            _mapCamera.farClipPlane = 140f;
            _mapCamera.clearFlags = CameraClearFlags.SolidColor;
            _mapCamera.backgroundColor = new Color(0.24f, 0.36f, 0.22f, 1f);
            _mapCamera.targetTexture = _mapRenderTexture;
            _mapCamera.allowHDR = false;
            _mapCamera.allowMSAA = false;
            // Desactivee en permanence : rendue manuellement a 12-15 FPS uniquement quand le joueur regarde MAP !
            _mapCamera.enabled = false;
        }

        public void SetAccPower(bool on)
        {
            IsPoweredOn = on;
            if (_osCanvas == null) return;

            if (on)
            {
                _osCanvas.gameObject.SetActive(true);
                if (_screenOffOverlay != null) _screenOffOverlay.gameObject.SetActive(false);
                _bootTimer = 1.15f;
                if (_bootPanel != null) _bootPanel.SetActive(true);
                SetAppPanelsVisible(false);
                if (IsRadioPlaying) PlayCurrentRadioStation();
                vehicle?.SetAmbientLedColor(CurrentAccentColor);
            }
            else
            {
                _bootTimer = 0f;
                if (_radioAudio != null && _radioAudio.isPlaying) _radioAudio.Stop();
                if (_bootPanel != null) _bootPanel.SetActive(false);
                SetAppPanelsVisible(false);
                if (_screenOffOverlay != null) _screenOffOverlay.gameObject.SetActive(true);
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
            RefreshPersonalizeUI();
            if (IsPoweredOn && IsRadioPlaying) PlayCurrentRadioStation();
        }

        public void OpenApp(TraficEmbeddedApp app)
        {
            ActiveApp = app;
            if (_bootTimer <= 0f && IsPoweredOn)
                SetAppPanelsVisible(true);

            RefreshDockTabs();
            if (app == TraficEmbeddedApp.Map)
            {
                RenderLiveMapNow();
                RefreshMapOverlays();
            }
            else if (app == TraficEmbeddedApp.Radio)
            {
                RefreshRadioUI();
            }
            else if (app == TraficEmbeddedApp.System)
            {
                OpenSystemTab(ActiveSystemTab);
            }
        }

        public void OpenSystemTab(TraficSystemTab tab)
        {
            ActiveSystemTab = tab;
            if (_sysPersonalizeTab != null) _sysPersonalizeTab.SetActive(tab == TraficSystemTab.Personalize);
            if (_sysVehicleTab != null) _sysVehicleTab.SetActive(tab == TraficSystemTab.VehicleInfo);
            RefreshPersonalizeUI();
            RefreshVehicleInfoUI();
        }

        public void SetAccentColor(int index, bool save = true)
        {
            AccentColorIndex = Mathf.Clamp(index, 0, AccentColors.Length - 1);
            ApplyThemeAndAccent();
            RefreshPersonalizeUI();
            if (ActiveApp == TraficEmbeddedApp.Map) RefreshMapOverlays();
            if (save) SaveGameManager.Instance?.SaveGame();
        }

        public void SetVisualTheme(int index, bool save = true)
        {
            VisualThemeIndex = Mathf.Clamp(index, 0, Themes.Length - 1);
            ApplyThemeAndAccent();
            RefreshPersonalizeUI();
            if (save) SaveGameManager.Instance?.SaveGame();
        }

        public void SelectDestination(int index)
        {
            SelectedDestinationIndex = Mathf.Clamp(index, 0, Destinations.Length - 1);
            RefreshMapOverlays();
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

        public bool HandleScreenHitClick(Vector3 worldHitPoint)
        {
            if (!IsPoweredOn || _osCanvas == null || !_osCanvas.gameObject.activeInHierarchy)
                return false;

            if (_bootTimer > 0f)
            {
                _bootTimer = 0f;
                if (_bootPanel != null) _bootPanel.SetActive(false);
                SetAppPanelsVisible(true);
                RefreshDockTabs();
                return true;
            }

            for (int i = _buttons.Count - 1; i >= 0; i--)
            {
                RectTransform rt = _buttons[i].Rect;
                if (rt == null || !rt.gameObject.activeInHierarchy) continue;

                Vector3 pt = rt.InverseTransformPoint(worldHitPoint);
                if (rt.rect.Contains(new Vector2(pt.x, pt.y)))
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, worldHitPoint, 0.55f);
                    _buttons[i].OnClick?.Invoke();
                    return true;
                }
            }
            return true;
        }

        public string GetHoveredButtonLabelAtWorldPoint(Vector3 worldHitPoint)
        {
            if (!IsPoweredOn || _osCanvas == null || !_osCanvas.gameObject.activeInHierarchy)
                return null;
            if (_bootTimer > 0f) return "DEMARRAGE OS...";

            for (int i = _buttons.Count - 1; i >= 0; i--)
            {
                RectTransform rt = _buttons[i].Rect;
                if (rt == null || !rt.gameObject.activeInHierarchy) continue;

                Vector3 pt = rt.InverseTransformPoint(worldHitPoint);
                if (rt.rect.Contains(new Vector2(pt.x, pt.y)))
                    return _buttons[i].Label;
            }
            return null;
        }

        private void Update()
        {
            float dt = Time.deltaTime;
            _gameClockMinutes = (_gameClockMinutes + dt * 1.5f) % (24f * 60f);

            if (_osCanvas == null) return;

            // Optimisation 60 FPS iPhone 16e : desactive le Canvas & la camera Map si le joueur est a pied loin du camion (> 7 m)
            bool seated = vehicle != null && vehicle.IsPlayerSeated && !vehicle.IsThirdPersonView;
            bool nearPlayer = seated;
            if (!nearPlayer && Camera.main != null)
            {
                float sqrDist = (Camera.main.transform.position - transform.position).sqrMagnitude;
                nearPlayer = sqrDist <= 7.0f * 7.0f;
            }

            if (_osCanvas.gameObject.activeSelf != nearPlayer)
                _osCanvas.gameObject.SetActive(nearPlayer);

            if (!nearPlayer || !IsPoweredOn) return;

            // Boot logo Renault (1.15 s)
            if (_bootTimer > 0f)
            {
                _bootTimer -= dt;
                if (_bootTimer <= 0f)
                {
                    if (_bootPanel != null) _bootPanel.SetActive(false);
                    SetAppPanelsVisible(true);
                    RefreshDockTabs();
                    if (ActiveApp == TraficEmbeddedApp.Map) RenderLiveMapNow();
                    RefreshMapOverlays();
                    RefreshRadioUI();
                    RefreshPersonalizeUI();
                    RefreshVehicleInfoUI();
                }
                return;
            }

            // Rafraichissement de la vraie camera orthographique MAP plafonne a 12-15 FPS uniquement quand MAP est ouverte!
            if (ActiveApp == TraficEmbeddedApp.Map)
            {
                _mapCamRefreshTimer -= dt;
                if (_mapCamRefreshTimer <= 0f)
                {
                    _mapCamRefreshTimer = seated ? (1f / 14f) : (1f / 8f);
                    RenderLiveMapNow();
                    RefreshMapOverlays();
                }
            }

            // Rafraichissement horloge / jauge / equaliseur plafonne a 15 FPS
            _uiRefreshTimer -= dt;
            if (_uiRefreshTimer > 0f) return;
            _uiRefreshTimer = 1f / 15f;

            int h = Mathf.FloorToInt(_gameClockMinutes / 60f) % 24;
            int m = Mathf.FloorToInt(_gameClockMinutes) % 60;
            if (_clockText != null) _clockText.text = $"{h:00}:{m:00}";

            int fuelPct = vehicle != null ? Mathf.RoundToInt(vehicle.FuelBatteryLevel * 100f) : 88;
            if (_topFuelText != null) _topFuelText.text = $"BAT/CARB {fuelPct}%";

            if (_topStatusText != null)
            {
                string st = vehicle != null && vehicle.IsEngineRunning
                    ? $"MOTEUR • {Mathf.RoundToInt(vehicle.CurrentSpeedKmh)} km/h"
                    : "ACC • RENAULT TRAFIC 2026";
                _topStatusText.text = st;
            }

            if (ActiveApp == TraficEmbeddedApp.Radio)
                AnimateRadioEqualizer();
            else if (ActiveApp == TraficEmbeddedApp.System && ActiveSystemTab == TraficSystemTab.VehicleInfo)
                RefreshVehicleInfoUI();
        }

        private void RenderLiveMapNow()
        {
            if (_mapCamera == null || _mapRenderTexture == null) return;
            if (vehicle != null)
            {
                // Centre doucement autour du village tout en suivant le fourgon s'il va aux extremites
                Vector3 vp = vehicle.transform.position;
                float cx = Mathf.Clamp(vp.x * 0.35f - 10f, -30f, 12f);
                float cz = Mathf.Clamp(vp.z * 0.35f - 16f, -34f, 6f);
                _mapCamera.transform.position = new Vector3(cx, 110f, cz);
            }
            _mapCamera.Render();
        }

        private void RefreshMapOverlays()
        {
            if (vehicle == null || _mapCamera == null || _mapVehicleArrow == null) return;

            // Synchronise les reperes et la fleche directement sur la projection reelle de la camera orthographique!
            Vector2 vanUi = WorldToMapViewportLocal(vehicle.transform.position);
            _mapVehicleArrow.anchoredPosition = vanUi;
            _mapVehicleArrow.localRotation = Quaternion.Euler(0f, 0f, -vehicle.transform.eulerAngles.y);
            if (_mapVehicleArrowImg != null) _mapVehicleArrowImg.color = CurrentAccentColor;

            for (int i = 0; i < Destinations.Length; i++)
            {
                if (_mapPinImgs[i] == null) continue;
                Vector2 p = WorldToMapViewportLocal(Destinations[i].WorldPos);
                _mapPinImgs[i].rectTransform.anchoredPosition = p;
                _mapPinImgs[i].color = (i == SelectedDestinationIndex)
                    ? CurrentAccentColor
                    : new Color(0.10f, 0.14f, 0.20f, 0.92f);
            }

            MapDestination dest = Destinations[SelectedDestinationIndex];
            Vector2 destUi = WorldToMapViewportLocal(dest.WorldPos);
            if (_mapRouteLine != null)
            {
                Vector2 diff = destUi - vanUi;
                _mapRouteLine.anchoredPosition = (vanUi + destUi) * 0.5f;
                _mapRouteLine.sizeDelta = new Vector2(diff.magnitude, 4.5f);
                _mapRouteLine.localRotation = Quaternion.Euler(0f, 0f, Mathf.Atan2(diff.y, diff.x) * Mathf.Rad2Deg);
                if (_mapRouteLineImg != null) _mapRouteLineImg.color = CurrentAccentColor;
            }

            ThemeStyle th = Themes[VisualThemeIndex];
            for (int i = 0; i < _mapQuickBtnImgs.Length; i++)
            {
                if (_mapQuickBtnImgs[i] != null)
                    _mapQuickBtnImgs[i].color = (i == SelectedDestinationIndex) ? CurrentAccentColor : th.Panel;
            }

            float distM = Vector3.Distance(
                new Vector3(vehicle.transform.position.x, 0f, vehicle.transform.position.z),
                new Vector3(dest.WorldPos.x, 0f, dest.WorldPos.z));
            if (_mapInfoText != null)
                _mapInfoText.text = $"VERS : {dest.FullName.ToUpper()}\n{Mathf.RoundToInt(distM)} m  •  {Mathf.RoundToInt(vehicle.CurrentSpeedKmh)} km/h";
        }

        private Vector2 WorldToMapViewportLocal(Vector3 worldPos)
        {
            Vector3 vp = _mapCamera.WorldToViewportPoint(worldPos);
            float x = (Mathf.Clamp(vp.x, 0.04f, 0.96f) - 0.5f) * MapViewportW;
            float y = (Mathf.Clamp(vp.y, 0.05f, 0.95f) - 0.5f) * MapViewportH;
            return new Vector2(x, y);
        }

        private void PlayCurrentRadioStation()
        {
            if (_radioAudio == null) return;
            AudioClip clip = SelectedStationIndex == 0
                ? WorkshopAudioSynthesizer.RadioStation1ChillClip
                : (SelectedStationIndex == 1
                    ? WorkshopAudioSynthesizer.RadioStation2RockClip
                    : WorkshopAudioSynthesizer.RadioStation3SynthClip);
            if (_radioAudio.clip != clip) _radioAudio.clip = clip;
            _radioAudio.volume = RadioVolume;
            if (!_radioAudio.isPlaying) _radioAudio.Play();
        }

        // =========================================================================
        // CONSTRUCTION DU WORLD SPACE CANVAS SUR TRAFIC_ECRAN_OS
        // =========================================================================

        private void BuildWorldSpaceOS()
        {
            Transform host = screenMount != null ? screenMount : transform;

            GameObject canvasGo = new GameObject("Trafic_EmbeddedOS_Canvas");
            canvasGo.transform.SetParent(host, false);
            canvasGo.transform.localPosition = new Vector3(0f, 0f, -0.002f);
            canvasGo.transform.localRotation = Quaternion.identity;
            canvasGo.transform.localScale = Vector3.one * CanvasScale;

            _osCanvas = canvasGo.AddComponent<Canvas>();
            _osCanvas.renderMode = RenderMode.WorldSpace;
            _osCanvas.worldCamera = Camera.main;
            canvasGo.AddComponent<GraphicRaycaster>();

            _rootRect = canvasGo.GetComponent<RectTransform>();
            _rootRect.sizeDelta = new Vector2(CanvasW, CanvasH);
            _bgImage = canvasGo.AddComponent<Image>();

            // Barre superieure permanente (horloge, etat vehicule, carburant/batterie)
            GameObject topBar = CreateRect(canvasGo.transform, "TopBar", new Vector2(0f, 168f), new Vector2(CanvasW, 36f));
            _topBarImage = topBar.AddComponent<Image>();
            _topStatusText = CreateText(topBar.transform, "TopStatus", "ACC • RENAULT TRAFIC 2026", new Vector2(-120f, 0f), new Vector2(310f, 28f), 14, FontStyle.Bold, TextAnchor.MiddleLeft, isMain: true);
            _topFuelText   = CreateText(topBar.transform, "TopFuel",   "BAT/CARB 88%",              new Vector2(118f, 0f),  new Vector2(142f, 28f), 13, FontStyle.Bold, TextAnchor.MiddleRight, isMain: false);
            _clockText     = CreateText(topBar.transform, "Clock",     "10:15",                     new Vector2(236f, 0f),  new Vector2(76f, 28f),  16, FontStyle.Bold, TextAnchor.MiddleRight, isMain: true);

            BuildHomePanel(canvasGo.transform);
            BuildMapPanel(canvasGo.transform);
            BuildRadioPanel(canvasGo.transform);
            BuildSystemPanel(canvasGo.transform);
            BuildDockBar(canvasGo.transform);
            BuildBootSplash(canvasGo.transform);

            // Voile noir ecran eteint tant que la carte n'est pas inseree
            GameObject offGo = CreateRect(canvasGo.transform, "ScreenOffOverlay", Vector2.zero, new Vector2(CanvasW, CanvasH));
            _screenOffOverlay = offGo.AddComponent<Image>();
            _screenOffOverlay.color = new Color(0.02f, 0.025f, 0.035f, 1f);
        }

        private void BuildBootSplash(Transform parent)
        {
            _bootPanel = CreateRect(parent, "BootSplash", Vector2.zero, new Vector2(CanvasW, CanvasH));
            _bootPanel.AddComponent<Image>().color = new Color(0.03f, 0.04f, 0.07f, 1f);

            GameObject diamond = CreateRect(_bootPanel.transform, "RenaultLogo", new Vector2(0f, 38f), new Vector2(76f, 76f));
            diamond.transform.localRotation = Quaternion.Euler(0f, 0f, 45f);
            Image dImg = diamond.AddComponent<Image>();
            _accentHighlights.Add(dImg);

            GameObject inner = CreateRect(diamond.transform, "Inner", Vector2.zero, new Vector2(46f, 46f));
            inner.AddComponent<Image>().color = new Color(0.03f, 0.04f, 0.07f, 1f);

            CreateRawText(_bootPanel.transform, "BootTitle", "RENAULT TRAFIC 2026", new Vector2(0f, -46f), new Vector2(480f, 42f), 26, FontStyle.Bold, Color.white);
            CreateRawText(_bootPanel.transform, "BootSub", "OpenR Link OS  •  Initialisation...", new Vector2(0f, -84f), new Vector2(420f, 28f), 15, FontStyle.Normal, new Color(0.74f, 0.82f, 0.90f));
        }

        private void BuildDockBar(Transform parent)
        {
            GameObject dock = CreateRect(parent, "DockBar", new Vector2(0f, -158f), new Vector2(CanvasW, 56f));
            _dockBgImage = dock.AddComponent<Image>();

            string[] labels = { "ACCUEIL", "MAP", "RADIO", "SYSTEME" };
            TraficEmbeddedApp[] apps = { TraficEmbeddedApp.Home, TraficEmbeddedApp.Map, TraficEmbeddedApp.Radio, TraficEmbeddedApp.System };

            for (int i = 0; i < 4; i++)
            {
                TraficEmbeddedApp target = apps[i];
                float x = -210f + i * 140f;
                _dockTabImgs[i] = CreateButton(dock.transform, $"Dock_{labels[i]}", labels[i], new Vector2(x, 0f), new Vector2(128f, 42f), 15, labels[i], () => OpenApp(target));
            }
        }

        private void BuildHomePanel(Transform parent)
        {
            _homePanel = CreateRect(parent, "HomePanel", new Vector2(0f, 10f), new Vector2(552f, 268f));
            CreateText(_homePanel.transform, "Title", "RENAULT TRAFIC 2026 — ACCUEIL", new Vector2(0f, 104f), new Vector2(520f, 34f), 19, FontStyle.Bold, TextAnchor.MiddleCenter, isMain: true);

            CreateHomeTile(_homePanel.transform, "Tile_Map", "MAP", "Carte live du village\n& GPS temps reel", new Vector2(-178f, -12f), () => OpenApp(TraficEmbeddedApp.Map));
            CreateHomeTile(_homePanel.transform, "Tile_Sys", "SYSTEME", "Personnaliser 8x8\n& infos vehicule", new Vector2(0f, -12f), () => { ActiveSystemTab = TraficSystemTab.Personalize; OpenApp(TraficEmbeddedApp.System); });
            CreateHomeTile(_homePanel.transform, "Tile_Rad", "RADIO FM", "3 stations FM\n& equaliseur", new Vector2(178f, -12f), () => OpenApp(TraficEmbeddedApp.Radio));
        }

        private void CreateHomeTile(Transform parent, string name, string title, string sub, Vector2 pos, Action onClick)
        {
            GameObject border = CreateRect(parent, name + "_Border", pos, new Vector2(168f, 168f));
            _themedBorders.Add(border.AddComponent<Image>());

            GameObject card = CreateRect(border.transform, name, Vector2.zero, new Vector2(160f, 160f));
            _themedPanels.Add(card.AddComponent<Image>());

            GameObject bar = CreateRect(card.transform, "Accent", new Vector2(0f, 70f), new Vector2(148f, 10f));
            _accentHighlights.Add(bar.AddComponent<Image>());

            CreateText(card.transform, "T", title, new Vector2(0f, 20f), new Vector2(148f, 38f), 20, FontStyle.Bold, TextAnchor.MiddleCenter, isMain: true);
            CreateText(card.transform, "S", sub, new Vector2(0f, -30f), new Vector2(148f, 58f), 13, FontStyle.Normal, TextAnchor.MiddleCenter, isMain: false);

            RegisterVirtualButton(card.GetComponent<RectTransform>(), title, onClick);
        }

        private void BuildMapPanel(Transform parent)
        {
            _mapPanel = CreateRect(parent, "MapPanel", new Vector2(0f, 10f), new Vector2(556f, 268f));

            // Viewport gauche : vraie carte vue du dessus rendue par Trafic_Map_OrthoCam (RawImage)
            GameObject mapFrame = CreateRect(_mapPanel.transform, "MapFrame", new Vector2(-92f, 2f), new Vector2(MapViewportW + 6f, MapViewportH + 6f));
            _themedBorders.Add(mapFrame.AddComponent<Image>());

            GameObject mapView = CreateRect(mapFrame.transform, "MapViewport", Vector2.zero, new Vector2(MapViewportW, MapViewportH));
            _mapRawImage = mapView.AddComponent<RawImage>();
            _mapRawImage.texture = _mapRenderTexture;
            _mapRawImage.raycastTarget = false;

            // Trait d'itineraire dynamique
            GameObject routeGo = CreateRect(mapView.transform, "RouteLine", Vector2.zero, new Vector2(10f, 4.5f));
            _mapRouteLine = routeGo.GetComponent<RectTransform>();
            _mapRouteLineImg = routeGo.AddComponent<Image>();
            _accentHighlights.Add(_mapRouteLineImg);

            // Reperes cliquables sur la carte live
            for (int i = 0; i < Destinations.Length; i++)
            {
                int idx = i;
                GameObject pinGo = CreateRect(mapView.transform, $"Pin_{i}", Vector2.zero, new Vector2(52f, 18f));
                Image pinImg = pinGo.AddComponent<Image>();
                pinImg.color = new Color(0.10f, 0.14f, 0.20f, 0.90f);
                _mapPinImgs[i] = pinImg;
                CreateRawText(pinGo.transform, "L", Destinations[i].ShortLabel, Vector2.zero, new Vector2(50f, 16f), 9, FontStyle.Bold, Color.white);
                RegisterVirtualButton(pinGo.GetComponent<RectTransform>(), $"GPS : {Destinations[i].FullName}", () => SelectDestination(idx));
            }

            // Fleche en direct du Renault Trafic 2026
            GameObject arrowGo = CreateRect(mapView.transform, "TraficArrow", Vector2.zero, new Vector2(20f, 26f));
            _mapVehicleArrow = arrowGo.GetComponent<RectTransform>();
            _mapVehicleArrowImg = arrowGo.AddComponent<Image>();
            _mapVehicleArrowImg.sprite = GetCircleSprite();
            CreateRawText(arrowGo.transform, "Tri", "▲", Vector2.zero, new Vector2(18f, 22f), 15, FontStyle.Bold, Color.white);

            // Panneau droit : infos itineraire + 7 destinations cliquables
            GameObject side = CreateRect(_mapPanel.transform, "MapSide", new Vector2(186f, 2f), new Vector2(178f, 254f));
            _themedPanels.Add(side.AddComponent<Image>());

            _mapInfoText = CreateText(side.transform, "GpsInfo", "GPS ACTIF", new Vector2(0f, 102f), new Vector2(168f, 40f), 11, FontStyle.Bold, TextAnchor.MiddleCenter, isMain: true);

            for (int i = 0; i < Destinations.Length; i++)
            {
                int idx = i;
                float y = 66f - i * 28f;
                _mapQuickBtnImgs[i] = CreateButton(side.transform, $"Dest_{i}", Destinations[i].FullName, new Vector2(0f, y), new Vector2(166f, 24f), 11, $"GPS : {Destinations[i].FullName}", () => SelectDestination(idx));
            }
        }

        private void BuildRadioPanel(Transform parent)
        {
            _radioPanel = CreateRect(parent, "RadioPanel", new Vector2(0f, 10f), new Vector2(552f, 268f));

            GameObject topCard = CreateRect(_radioPanel.transform, "RadioNow", new Vector2(0f, 78f), new Vector2(536f, 78f));
            _themedPanels.Add(topCard.AddComponent<Image>());
            _radioStationLabel = CreateText(topCard.transform, "StName", RadioStationNames[0], new Vector2(-58f, 15f), new Vector2(390f, 34f), 18, FontStyle.Bold, TextAnchor.MiddleLeft, isMain: true);
            _radioStatusLabel  = CreateText(topCard.transform, "StStat", "RADIO EN VEILLE",   new Vector2(-58f, -17f), new Vector2(390f, 24f), 13, FontStyle.Normal, TextAnchor.MiddleLeft, isMain: false);
            _radioPowerBtnImg  = CreateButton(topCard.transform, "BtnPower", "POWER", new Vector2(204f, 0f), new Vector2(106f, 48f), 15, "RADIO POWER", ToggleRadioPower);

            GameObject midCard = CreateRect(_radioPanel.transform, "RadioEq", new Vector2(0f, -2f), new Vector2(536f, 60f));
            _themedPanels.Add(midCard.AddComponent<Image>());
            for (int b = 0; b < 8; b++)
            {
                GameObject barGo = CreateRect(midCard.transform, $"Eq_{b}", new Vector2(-224f + b * 24f, -20f), new Vector2(16f, 12f));
                RectTransform rt = barGo.GetComponent<RectTransform>();
                rt.pivot = new Vector2(0.5f, 0f);
                _eqBars[b] = rt;
                _accentHighlights.Add(barGo.AddComponent<Image>());
            }

            CreateButton(midCard.transform, "VolMinus", "VOL -", new Vector2(60f, 0f), new Vector2(66f, 38f), 13, "VOLUME -", () => AdjustRadioVolume(-0.15f));
            GameObject volBg = CreateRect(midCard.transform, "VolBg", new Vector2(146f, 0f), new Vector2(92f, 16f));
            volBg.AddComponent<Image>().color = new Color(0.14f, 0.16f, 0.20f, 1f);
            GameObject volFill = CreateRect(volBg.transform, "VolFill", Vector2.zero, Vector2.zero);
            RectTransform vfRt = volFill.GetComponent<RectTransform>();
            vfRt.anchorMin = Vector2.zero; vfRt.anchorMax = new Vector2(RadioVolume, 1f);
            vfRt.offsetMin = Vector2.zero; vfRt.offsetMax = Vector2.zero;
            _radioVolFill = volFill.AddComponent<Image>();
            _accentHighlights.Add(_radioVolFill);
            CreateButton(midCard.transform, "VolPlus", "VOL +", new Vector2(228f, 0f), new Vector2(66f, 38f), 13, "VOLUME +", () => AdjustRadioVolume(0.15f));

            for (int s = 0; s < 3; s++)
            {
                int idx = s;
                float x = -180f + s * 180f;
                _radioStationBtnImgs[s] = CreateButton(_radioPanel.transform, $"St_{s}", RadioStationNames[s], new Vector2(x, -82f), new Vector2(170f, 68f), 13, $"STATION {RadioStationNames[s]}", () => SelectRadioStation(idx));
            }
        }

        private void BuildSystemPanel(Transform parent)
        {
            _systemPanel = CreateRect(parent, "SystemPanel", new Vector2(0f, 10f), new Vector2(552f, 268f));

            // Sous-onglets SYSTEME : PERSONNALISER | VEHICULE
            _tabPersonalizeImg = CreateButton(_systemPanel.transform, "Tab_Pers", "PERSONNALISER (8x8)", new Vector2(-134f, 114f), new Vector2(262f, 32f), 14, "ONGLET PERSONNALISER", () => OpenSystemTab(TraficSystemTab.Personalize));
            _tabVehicleImg     = CreateButton(_systemPanel.transform, "Tab_Veh",  "INFOS VEHICULE",      new Vector2( 134f, 114f), new Vector2(262f, 32f), 14, "ONGLET INFOS VEHICULE", () => OpenSystemTab(TraficSystemTab.VehicleInfo));

            // --- ONGLET 1 : PERSONNALISER (8 Couleurs pastilles rondes + 8 Themes cartes apercu) ---
            _sysPersonalizeTab = CreateRect(_systemPanel.transform, "Sys_Personalize", new Vector2(0f, -14f), new Vector2(548f, 224f));

            _persSummaryText = CreateText(_sysPersonalizeTab.transform, "Sum", "Couleur : Bleu Alpine  |  Theme : Sombre Carbone", new Vector2(0f, 96f), new Vector2(536f, 24f), 13, FontStyle.Bold, TextAnchor.MiddleCenter, isMain: true);

            CreateText(_sysPersonalizeTab.transform, "ColLbl", "8 COULEURS D'ACCENTUATION (+ LED TABLEAU DE BORD) :", new Vector2(0f, 72f), new Vector2(536f, 18f), 11, FontStyle.Bold, TextAnchor.MiddleLeft, isMain: false);
            Sprite circle = GetCircleSprite();
            for (int c = 0; c < 8; c++)
            {
                int idx = c;
                float x = -236f + c * 67.4f;
                GameObject ringGo = CreateRect(_sysPersonalizeTab.transform, $"ColorRing_{c}", new Vector2(x, 38f), new Vector2(46f, 46f));
                Image ringImg = ringGo.AddComponent<Image>();
                ringImg.sprite = circle;
                ringImg.color = Color.clear;
                _colorRingImgs[c] = ringImg;

                GameObject dotGo = CreateRect(ringGo.transform, $"ColorDot_{c}", Vector2.zero, new Vector2(36f, 36f));
                Image dotImg = dotGo.AddComponent<Image>();
                dotImg.sprite = circle;
                dotImg.color = AccentColors[c];
                CreateRawText(dotGo.transform, "N", (c + 1).ToString(), Vector2.zero, new Vector2(32f, 32f), 13, FontStyle.Bold, Color.white);

                RegisterVirtualButton(ringGo.GetComponent<RectTransform>(), $"COULEUR : {AccentNames[c]}", () => SetAccentColor(idx));
            }

            CreateText(_sysPersonalizeTab.transform, "ThmLbl", "8 THEMES VISUELS COMPLETS :", new Vector2(0f, -2f), new Vector2(536f, 18f), 11, FontStyle.Bold, TextAnchor.MiddleLeft, isMain: false);
            for (int t = 0; t < 8; t++)
            {
                int idx = t;
                int row = t / 4;
                int col = t % 4;
                float x = -201f + col * 134f;
                float y = -36f - row * 50f;

                GameObject bGo = CreateRect(_sysPersonalizeTab.transform, $"ThemeBorder_{t}", new Vector2(x, y), new Vector2(128f, 44f));
                Image bImg = bGo.AddComponent<Image>();
                bImg.color = Themes[t].Border;
                _themeBorderImgs[t] = bImg;

                GameObject cGo = CreateRect(bGo.transform, $"ThemeCard_{t}", Vector2.zero, new Vector2(122f, 38f));
                Image cImg = cGo.AddComponent<Image>();
                cImg.color = Themes[t].Bg;
                _themeCardImgs[t] = cImg;

                // Mini barre d'apercu du panneau du theme
                GameObject prev = CreateRect(cGo.transform, "Prev", new Vector2(-46f, 0f), new Vector2(14f, 28f));
                prev.AddComponent<Image>().color = Themes[t].Panel;

                CreateRawText(cGo.transform, "Lbl", $"{t + 1}. {Themes[t].Name}", new Vector2(10f, 0f), new Vector2(98f, 34f), 10, FontStyle.Bold, Themes[t].TextMain);
                RegisterVirtualButton(bGo.GetComponent<RectTransform>(), $"THEME {t + 1} : {Themes[t].Name}", () => SetVisualTheme(idx));
            }

            // --- ONGLET 2 : INFOS VEHICULE (kilometrage, batterie/carburant, soute) ---
            _sysVehicleTab = CreateRect(_systemPanel.transform, "Sys_Vehicle", new Vector2(0f, -14f), new Vector2(548f, 224f));
            GameObject infoCard = CreateRect(_sysVehicleTab.transform, "VehCard", new Vector2(0f, 24f), new Vector2(520f, 146f));
            _themedPanels.Add(infoCard.AddComponent<Image>());
            _vehTelemetryText = CreateText(infoCard.transform, "Telemetry", "RENAULT TRAFIC 2026", Vector2.zero, new Vector2(490f, 132f), 15, FontStyle.Bold, TextAnchor.MiddleLeft, isMain: true);

            GameObject fuelBg = CreateRect(_sysVehicleTab.transform, "FuelBg", new Vector2(0f, -74f), new Vector2(520f, 28f));
            fuelBg.AddComponent<Image>().color = new Color(0.12f, 0.14f, 0.18f, 1f);
            GameObject fuelFill = CreateRect(fuelBg.transform, "FuelFill", Vector2.zero, Vector2.zero);
            _vehFuelBarFill = fuelFill.GetComponent<RectTransform>();
            _vehFuelBarFill.anchorMin = Vector2.zero;
            _vehFuelBarFill.anchorMax = new Vector2(0.88f, 1f);
            _vehFuelBarFill.offsetMin = Vector2.zero;
            _vehFuelBarFill.offsetMax = Vector2.zero;
            _vehFuelBarImg = fuelFill.AddComponent<Image>();
            _accentHighlights.Add(_vehFuelBarImg);
        }

        private void SetAppPanelsVisible(bool visible)
        {
            if (_homePanel != null)   _homePanel.SetActive(visible && ActiveApp == TraficEmbeddedApp.Home);
            if (_mapPanel != null)    _mapPanel.SetActive(visible && ActiveApp == TraficEmbeddedApp.Map);
            if (_radioPanel != null)  _radioPanel.SetActive(visible && ActiveApp == TraficEmbeddedApp.Radio);
            if (_systemPanel != null) _systemPanel.SetActive(visible && ActiveApp == TraficEmbeddedApp.System);
        }

        private void ApplyThemeAndAccent()
        {
            ThemeStyle th = Themes[Mathf.Clamp(VisualThemeIndex, 0, Themes.Length - 1)];
            Color acc = CurrentAccentColor;

            if (_bgImage != null) _bgImage.color = th.Bg;
            if (_topBarImage != null) _topBarImage.color = th.Deco;
            if (_dockBgImage != null) _dockBgImage.color = th.Dock;

            for (int i = 0; i < _themedPanels.Count; i++)
                if (_themedPanels[i] != null) _themedPanels[i].color = th.Panel;
            for (int i = 0; i < _themedBorders.Count; i++)
                if (_themedBorders[i] != null) _themedBorders[i].color = th.Border;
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
                if (_dockTabImgs[i] != null)
                    _dockTabImgs[i].color = ((int)ActiveApp == i) ? acc : th.Panel;
        }

        private void RefreshPersonalizeUI()
        {
            ThemeStyle th = Themes[VisualThemeIndex];
            Color acc = CurrentAccentColor;

            if (_tabPersonalizeImg != null) _tabPersonalizeImg.color = (ActiveSystemTab == TraficSystemTab.Personalize) ? acc : th.Panel;
            if (_tabVehicleImg != null)     _tabVehicleImg.color     = (ActiveSystemTab == TraficSystemTab.VehicleInfo) ? acc : th.Panel;

            if (_persSummaryText != null)
                _persSummaryText.text = $"Couleur : {AccentNames[AccentColorIndex]}   |   Theme : {VisualThemeIndex + 1}. {Themes[VisualThemeIndex].Name}";

            for (int c = 0; c < _colorRingImgs.Length; c++)
                if (_colorRingImgs[c] != null)
                    _colorRingImgs[c].color = (c == AccentColorIndex) ? Color.white : new Color(1f, 1f, 1f, 0.14f);

            for (int t = 0; t < _themeBorderImgs.Length; t++)
                if (_themeBorderImgs[t] != null)
                    _themeBorderImgs[t].color = (t == VisualThemeIndex) ? acc : Themes[t].Border;
        }

        private void RefreshVehicleInfoUI()
        {
            if (vehicle == null) return;
            float fuel = Mathf.Clamp01(vehicle.FuelBatteryLevel);
            if (_vehFuelBarFill != null) _vehFuelBarFill.anchorMax = new Vector2(fuel, 1f);
            if (_vehTelemetryText != null)
            {
                string eng = vehicle.IsEngineRunning ? "EN MARCHE" : (vehicle.IsCardInserted ? "CONTACT (ACC)" : "ETEINT");
                _vehTelemetryText.text =
                    $"RENAULT TRAFIC 2026 — ETAT VEHICULE\n\n" +
                    $"• Kilometrage : {vehicle.OdometerKm:F1} km\n" +
                    $"• Batterie / Carburant : {Mathf.RoundToInt(fuel * 100f)} %\n" +
                    $"• Moteur : {eng}   |   Vitesse : {Mathf.RoundToInt(vehicle.CurrentSpeedKmh)} km/h\n" +
                    $"• Chargement Soute : {vehicle.SecuredCargoCount} / 8 articles";
            }
        }

        private void RefreshRadioUI()
        {
            if (_radioStationLabel != null) _radioStationLabel.text = RadioStationNames[SelectedStationIndex];
            if (_radioStatusLabel != null)
                _radioStatusLabel.text = IsRadioPlaying ? $"EN LECTURE  •  VOLUME {Mathf.RoundToInt(RadioVolume * 100f)}%" : "RADIO EN VEILLE (APPUYER POWER)";
            if (_radioPowerBtnImg != null)
                _radioPowerBtnImg.color = IsRadioPlaying ? CurrentAccentColor : new Color(0.45f, 0.16f, 0.16f);
            if (_radioVolFill != null)
                _radioVolFill.rectTransform.anchorMax = new Vector2(Mathf.Clamp01(RadioVolume), 1f);

            ThemeStyle th = Themes[VisualThemeIndex];
            for (int i = 0; i < 3; i++)
                if (_radioStationBtnImgs[i] != null)
                    _radioStationBtnImgs[i].color = (i == SelectedStationIndex) ? CurrentAccentColor : th.Panel;
        }

        private void AnimateRadioEqualizer()
        {
            for (int i = 0; i < _eqBars.Length; i++)
            {
                if (_eqBars[i] == null) continue;
                float h = IsRadioPlaying
                    ? 8f + (0.5f + 0.5f * Mathf.Sin(Time.time * (6.5f + i * 1.4f + SelectedStationIndex * 2.1f) + i)) * 34f * RadioVolume
                    : 4f;
                _eqBars[i].sizeDelta = new Vector2(16f, h);
            }
        }

        private void RegisterVirtualButton(RectTransform rt, string label, Action onClick)
        {
            _buttons.Add(new VirtualButton { Rect = rt, Label = label, OnClick = onClick });
        }

        private Image CreateButton(Transform parent, string name, string text, Vector2 pos, Vector2 size, int fontSize, string hoverLabel, Action onClick)
        {
            GameObject go = CreateRect(parent, name, pos, size);
            Image img = go.AddComponent<Image>();
            _themedPanels.Add(img);
            Text t = CreateText(go.transform, "Lbl", text, Vector2.zero, size - new Vector2(8f, 4f), fontSize, FontStyle.Bold, TextAnchor.MiddleCenter, isMain: true);
            t.resizeTextForBestFit = true;
            t.resizeTextMinSize = 9;
            t.resizeTextMaxSize = fontSize;
            RegisterVirtualButton(go.GetComponent<RectTransform>(), hoverLabel, onClick);
            return img;
        }

        private Text CreateText(Transform parent, string name, string content, Vector2 pos, Vector2 size, int fontSize, FontStyle style, TextAnchor align, bool isMain)
        {
            GameObject go = CreateRect(parent, name, pos, size);
            Text t = go.AddComponent<Text>();
            t.font = _font;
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
            t.font = _font;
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

        private static Sprite GetCircleSprite()
        {
            if (_circleSprite != null) return _circleSprite;
            const int sz = 48;
            Texture2D tex = new Texture2D(sz, sz, TextureFormat.RGBA32, false);
            float c = (sz - 1) * 0.5f;
            float r = sz * 0.46f;
            for (int y = 0; y < sz; y++)
            {
                for (int x = 0; x < sz; x++)
                {
                    float d = Vector2.Distance(new Vector2(x, y), new Vector2(c, c));
                    float a = Mathf.Clamp01((r - d) * 1.1f);
                    tex.SetPixel(x, y, new Color(1f, 1f, 1f, a));
                }
            }
            tex.Apply();
            _circleSprite = Sprite.Create(tex, new Rect(0, 0, sz, sz), new Vector2(0.5f, 0.5f));
            return _circleSprite;
        }
    }
}

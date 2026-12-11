using System;
using System.Runtime.InteropServices;
using UnityEngine;

namespace MenuiserieFPS
{
    public enum ScreenOrientationMode
    {
        Horizontal = 0, // Paysage (~65 deg FOV)
        Vertical = 1,   // Portrait (~82 deg FOV)
        Auto = 2        // Rotation dynamique selon l'inclinaison du telephone
    }

    /// <summary>
    /// Gere l'orientation d'ecran sur iPhone 16e (WebGL Safari iOS & mobile) :
    /// - 3 modes : Horizontal (Paysage), Vertical (Portrait) et Auto.
    /// - Adapte dynamiquement le champ de vision (FOV : ~65 deg en horizontal, ~82 deg en vertical)
    ///   pour conserver une excellente visibilite laterale dans l'atelier.
    /// - Notifie MobileTouchControls des changements d'orientation / Safe Area.
    /// </summary>
    public class OrientationManager : MonoBehaviour
    {
        private const string PrefKey = "MenuiserieFPS_OrientationMode";

        public static OrientationManager Instance { get; private set; }

        [Header("References")]
        public Camera targetCamera;

        [Header("Champ de vision dynamique (FOV)")]
        [SerializeField] private float horizontalFov = 65f;
        [SerializeField] private float verticalFov = 82f;
        [SerializeField] private float fovLerpSpeed = 12f;

        public ScreenOrientationMode CurrentMode { get; private set; } = ScreenOrientationMode.Auto;
        public bool IsPortrait { get; private set; }
        public float TargetFov { get; private set; } = 65f;

        public event Action<bool> OnOrientationChanged;
        public event Action<ScreenOrientationMode> OnModeChanged;

        private int _lastScreenWidth;
        private int _lastScreenHeight;

#if UNITY_WEBGL && !UNITY_EDITOR
        [DllImport("__Internal")]
        private static extern void SafariOrientation_SetMode(int mode);
#endif

        private void Awake()
        {
            Instance = this;
            if (targetCamera == null)
                targetCamera = Camera.main;

            int saved = PlayerPrefs.GetInt(PrefKey, (int)ScreenOrientationMode.Auto);
            CurrentMode = (ScreenOrientationMode)Mathf.Clamp(saved, 0, 2);

            ApplyOrientationMode(CurrentMode, immediateFov: true);
        }

        private void Update()
        {
            if (targetCamera == null)
                targetCamera = Camera.main;

            bool screenChanged = Screen.width != _lastScreenWidth || Screen.height != _lastScreenHeight;
            if (screenChanged)
            {
                _lastScreenWidth = Screen.width;
                _lastScreenHeight = Screen.height;
                RefreshLayoutAndTargetFov(notifyListeners: true);
            }

            if (targetCamera != null && Mathf.Abs(targetCamera.fieldOfView - TargetFov) > 0.05f)
            {
                targetCamera.fieldOfView = Mathf.Lerp(
                    targetCamera.fieldOfView,
                    TargetFov,
                    Mathf.Clamp01(Time.unscaledDeltaTime * fovLerpSpeed));
            }
        }

        public void CycleMode()
        {
            ScreenOrientationMode next = (ScreenOrientationMode)(((int)CurrentMode + 1) % 3);
            SetMode(next);
        }

        public void SetMode(ScreenOrientationMode mode, bool immediateFov = false)
        {
            CurrentMode = mode;
            PlayerPrefs.SetInt(PrefKey, (int)mode);
            PlayerPrefs.Save();
            ApplyOrientationMode(mode, immediateFov);
            OnModeChanged?.Invoke(CurrentMode);
        }

        public string GetCurrentModeLabel()
        {
            switch (CurrentMode)
            {
                case ScreenOrientationMode.Horizontal: return "HORIZONTAL";
                case ScreenOrientationMode.Vertical: return "VERTICAL";
                default: return "AUTO";
            }
        }

        private void ApplyOrientationMode(ScreenOrientationMode mode, bool immediateFov)
        {
            // Configuration native mobile (iOS / Android)
            switch (mode)
            {
                case ScreenOrientationMode.Horizontal:
                    Screen.autorotateToPortrait = false;
                    Screen.autorotateToPortraitUpsideDown = false;
                    Screen.autorotateToLandscapeLeft = true;
                    Screen.autorotateToLandscapeRight = true;
                    Screen.orientation = ScreenOrientation.LandscapeLeft;
                    break;
                case ScreenOrientationMode.Vertical:
                    Screen.autorotateToPortrait = true;
                    Screen.autorotateToPortraitUpsideDown = false;
                    Screen.autorotateToLandscapeLeft = false;
                    Screen.autorotateToLandscapeRight = false;
                    Screen.orientation = ScreenOrientation.Portrait;
                    break;
                case ScreenOrientationMode.Auto:
                    Screen.autorotateToPortrait = true;
                    Screen.autorotateToPortraitUpsideDown = false;
                    Screen.autorotateToLandscapeLeft = true;
                    Screen.autorotateToLandscapeRight = true;
                    Screen.orientation = ScreenOrientation.AutoRotation;
                    break;
            }

#if UNITY_WEBGL && !UNITY_EDITOR
            try
            {
                SafariOrientation_SetMode((int)mode);
            }
            catch { }
#endif

            _lastScreenWidth = Screen.width;
            _lastScreenHeight = Screen.height;
            RefreshLayoutAndTargetFov(notifyListeners: true);

            if (immediateFov && targetCamera != null)
                targetCamera.fieldOfView = TargetFov;
        }

        private void RefreshLayoutAndTargetFov(bool notifyListeners)
        {
            bool effectivePortrait;
            if (CurrentMode == ScreenOrientationMode.Vertical)
                effectivePortrait = true;
            else if (CurrentMode == ScreenOrientationMode.Horizontal)
                effectivePortrait = false;
            else
                effectivePortrait = Screen.height > Screen.width;

            IsPortrait = effectivePortrait;
            TargetFov = IsPortrait ? verticalFov : horizontalFov;

            if (notifyListeners)
                OnOrientationChanged?.Invoke(IsPortrait);
        }
    }
}

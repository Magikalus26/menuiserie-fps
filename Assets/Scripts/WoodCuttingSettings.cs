using System;
using UnityEngine;

namespace MenuiserieFPS
{
    public enum WoodCuttingMode
    {
        PresetGuide = 0, // Cotes automatiques exactes des meubles du catalogue
        TailleLibre = 1  // Reglages libres sur-mesure sur les volants/curseurs physiques des machines
    }

    /// <summary>
    /// Gere le mode de travail du bois (Preset Guide vs Taille Libre Sur-Mesure)
    /// ainsi que les cotes personnalisees reglees sur les volants/curseurs physiques des machines :
    /// - Epaisseur de rabotage : 1 cm a 10 cm
    /// - Longueur de coupe : 0,25 m a 1,10 m
    /// - Angle de coupe : 0 deg a 45 deg
    /// </summary>
    public class WoodCuttingSettings : MonoBehaviour
    {
        private const string ModePrefKey = "MenuiserieFPS_WoodCuttingMode";

        public static WoodCuttingSettings Instance { get; private set; }

        [Header("Mode actif")]
        public WoodCuttingMode currentMode = WoodCuttingMode.PresetGuide;

        [Header("Reglages Taille Libre Sur-Mesure")]
        [Range(1f, 10f)] public float freePlanerThicknessCm = 3f;
        [Range(0.25f, 1.10f)] public float freeCutLengthMeters = 0.60f;
        [Range(0f, 45f)] public float freeCutAngleDegrees = 0f;

        public static bool IsFreeMode => Instance != null && Instance.currentMode == WoodCuttingMode.TailleLibre;

        public event Action OnSettingsChanged;

        private void Awake()
        {
            Instance = this;
            int saved = PlayerPrefs.GetInt(ModePrefKey, (int)WoodCuttingMode.PresetGuide);
            currentMode = (WoodCuttingMode)Mathf.Clamp(saved, 0, 1);
        }

        public void SetMode(WoodCuttingMode mode)
        {
            currentMode = mode;
            PlayerPrefs.SetInt(ModePrefKey, (int)mode);
            PlayerPrefs.Save();
            OnSettingsChanged?.Invoke();
        }

        public void CycleMode()
        {
            SetMode(currentMode == WoodCuttingMode.PresetGuide
                ? WoodCuttingMode.TailleLibre
                : WoodCuttingMode.PresetGuide);
        }

        public string GetModeDisplayLabel()
        {
            return currentMode == WoodCuttingMode.PresetGuide ? "PRESET GUIDE" : "TAILLE LIBRE";
        }

        public void CyclePlanerThickness()
        {
            float next = Mathf.Round(freePlanerThicknessCm) + 1f;
            if (next > 10f) next = 1f;
            SetPlanerThicknessCm(next);
        }

        public void SetPlanerThicknessCm(float cm)
        {
            freePlanerThicknessCm = Mathf.Clamp(Mathf.Round(cm), 1f, 10f);
            OnSettingsChanged?.Invoke();
        }

        public void CycleCutLength()
        {
            float next = freeCutLengthMeters + 0.10f;
            if (next > 1.05f) next = 0.30f;
            SetCutLengthMeters(next);
        }

        public void SetCutLengthMeters(float meters)
        {
            freeCutLengthMeters = Mathf.Clamp(Mathf.Round(meters * 20f) / 20f, 0.25f, 1.10f);
            OnSettingsChanged?.Invoke();
        }

        public void CycleCutAngle()
        {
            float next = freeCutAngleDegrees + 15f;
            if (next > 45f) next = 0f;
            SetCutAngleDegrees(next);
        }

        public void SetCutAngleDegrees(float degrees)
        {
            freeCutAngleDegrees = Mathf.Clamp(Mathf.Round(degrees / 5f) * 5f, 0f, 45f);
            OnSettingsChanged?.Invoke();
        }
    }
}

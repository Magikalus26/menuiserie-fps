using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Force une cadence cible stable a 60 FPS et desactive la mise en veille
    /// pour eviter le throttling et la surchauffe sur iPhone 16e (Safari iOS WebGL).
    /// </summary>
    public class MobilePerformanceBootstrap : MonoBehaviour
    {
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.BeforeSceneLoad)]
        private static void ApplyRuntimePerformanceTargets()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
            Screen.sleepTimeout = SleepTimeout.NeverSleep;
        }

        private void Awake()
        {
            QualitySettings.vSyncCount = 0;
            Application.targetFrameRate = 60;
        }
    }
}

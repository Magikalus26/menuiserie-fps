using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Corrige et calibre la visibilite de TOUS les outils et objets tenus en main FPS :
    /// - Positionne ToolHoldPoint et HandHoldPoint pour qu'aucun outil ne soit coupe ni hors-champ,
    ///   aussi bien en mode Horizontal (Paysage 65 deg) qu'en mode Vertical (Portrait 82 deg) sur iPhone 16e.
    /// - Applique un balancement naturel (sway + walk bobbing) et une animation franche d'utilisation
    ///   (mouvement de scie, poussee de rabot, coup de marteau, vibration visseuse/perceuse).
    /// </summary>
    public class FPSHandViewModel : MonoBehaviour
    {
        [Header("References")]
        public FPSInteractionController fpsController;
        public OrientationManager orientationManager;
        public Transform toolHoldPoint;
        public Transform handHoldPoint;

        [Header("Parametres Bobbing & Sway")]
        [SerializeField] private float bobFrequency = 8.5f;
        [SerializeField] private float bobAmplitudeX = 0.011f;
        [SerializeField] private float bobAmplitudeY = 0.013f;
        [SerializeField] private float swayAmount = 0.014f;
        [SerializeField] private float swaySmooth = 10f;

        private CharacterController _cc;
        private float _bobPhase;
        private Vector3 _lastEuler;
        private Vector2 _currentSway;
        private float _actionAnimTimer;
        private float _actionAnimDuration = 0.28f;
        private WorkshopToolType _lastToolType = WorkshopToolType.None;
        private Vector3 _savedToolWorldScale = Vector3.one;
        private PowerDrillTool _scaledTool;

        public Vector3 CurrentToolAnchorLocalPos { get; private set; }

        private void Awake()
        {
            if (fpsController == null) fpsController = GetComponent<FPSInteractionController>();
            if (orientationManager == null) orientationManager = FindAnyObjectByType<OrientationManager>();
            _cc = GetComponent<CharacterController>();
        }

        public void TriggerActionPulse(WorkshopToolType type)
        {
            _actionAnimDuration = type == WorkshopToolType.ScieAMain ? 0.34f
                                : (type == WorkshopToolType.RabotBois ? 0.30f : 0.24f);
            _actionAnimTimer = _actionAnimDuration;
        }

        private void LateUpdate()
        {
            if (fpsController == null || toolHoldPoint == null) return;

            // Si FPSHandGripController + mains 3D sont actifs, les objets et outils sont directement enfants de Main_Droite_Socket!
            if (FPSHandGripController.Instance != null && FPSHandsAttachment.Instance != null && FPSHandsAttachment.Instance.IsRigReady)
                return;

            bool isPortrait = orientationManager != null
                ? orientationManager.IsPortrait
                : Screen.height > Screen.width;

            // 1. Calibre HandHoldPoint (objets/bois tenus) : si FPSHandsAttachment est actif, les vraies mains 3D pilotent HandHoldPoint!
            bool has3DHands = FPSHandsAttachment.Instance != null && FPSHandsAttachment.Instance.IsRigReady;
            if (handHoldPoint != null && !has3DHands)
            {
                handHoldPoint.localPosition = isPortrait
                    ? new Vector3(0f, -0.11f, 0.98f)
                    : new Vector3(0f, -0.08f, 1.08f);
            }

            // 2. Calibre la pose de l'outil equipe en bas a droite bien visible
            PowerDrillTool eq = fpsController.EquippedTool;
            if (eq != _scaledTool)
            {
                RestorePreviousToolScale();
                _scaledTool = eq;
                if (_scaledTool != null)
                {
                    _savedToolWorldScale = _scaledTool.transform.localScale;
                    _lastToolType = _scaledTool.toolType;
                }
                else
                {
                    _lastToolType = WorkshopToolType.None;
                }
            }

            if (eq == null || !fpsController.GameplayEnabled) return;

            GetCalibratedToolPose(eq.toolType, isPortrait, out Vector3 basePos, out Vector3 baseEuler, out float scaleMult);

            // 3. Walk Bobbing naturel base sur la vitesse de deplacement
            float horizSpeed = 0f;
            if (_cc != null)
            {
                Vector3 v = _cc.velocity;
                v.y = 0f;
                horizSpeed = Mathf.Clamp01(v.magnitude / 3.6f);
            }
            if (horizSpeed > 0.05f)
                _bobPhase += Time.deltaTime * bobFrequency * (0.65f + 0.5f * horizSpeed);
            else
                _bobPhase += Time.deltaTime * 1.4f; // legere respiration au repos

            float bobAmp = horizSpeed > 0.05f ? 1.0f : 0.14f;
            Vector3 bobOffset = new Vector3(
                Mathf.Cos(_bobPhase) * bobAmplitudeX * bobAmp,
                Mathf.Sin(_bobPhase * 2f) * bobAmplitudeY * bobAmp,
                0f);

            // 4. Camera Look Sway inertiel
            Vector3 curEuler = fpsController.cameraPivot != null
                ? new Vector3(fpsController.cameraPivot.localEulerAngles.x, fpsController.transform.eulerAngles.y, 0f)
                : Vector3.zero;
            float dyaw = Mathf.DeltaAngle(_lastEuler.y, curEuler.y);
            float dpitch = Mathf.DeltaAngle(_lastEuler.x, curEuler.x);
            _lastEuler = curEuler;

            Vector2 targetSway = new Vector2(
                Mathf.Clamp(-dyaw * 0.0022f, -swayAmount, swayAmount),
                Mathf.Clamp(dpitch * 0.0022f, -swayAmount, swayAmount));
            _currentSway = Vector2.Lerp(_currentSway, targetSway, Mathf.Clamp01(Time.deltaTime * swaySmooth));

            // 5. Animation franche d'utilisation (scie avant-arriere, rabot, ciseau, marteau, visseuse)
            Vector3 actionPosOffset = Vector3.zero;
            Vector3 actionRotOffset = Vector3.zero;
            if (_actionAnimTimer > 0f)
            {
                _actionAnimTimer = Mathf.Max(0f, _actionAnimTimer - Time.deltaTime);
                float p = 1f - (_actionAnimTimer / Mathf.Max(0.01f, _actionAnimDuration));
                float wave = Mathf.Sin(p * Mathf.PI);

                switch (eq.toolType)
                {
                    case WorkshopToolType.ScieAMain:
                        float sawStroke = Mathf.Sin(p * Mathf.PI * 2f);
                        actionPosOffset = new Vector3(0f, -0.02f * wave, 0.11f * sawStroke);
                        actionRotOffset = new Vector3(12f * sawStroke, 0f, 0f);
                        break;
                    case WorkshopToolType.RabotBois:
                        actionPosOffset = new Vector3(0f, -0.025f * wave, 0.12f * wave);
                        actionRotOffset = new Vector3(10f * wave, 0f, 0f);
                        break;
                    case WorkshopToolType.CiseauBois:
                        actionPosOffset = new Vector3(0f, -0.015f * wave, 0.085f * wave);
                        actionRotOffset = new Vector3(8f * wave, 0f, 0f);
                        break;
                    case WorkshopToolType.Marteau:
                        actionPosOffset = new Vector3(0f, -0.04f * wave, 0.06f * wave);
                        actionRotOffset = new Vector3(42f * wave, 0f, -8f * wave);
                        break;
                    default:
                        actionPosOffset = new Vector3(0f, 0f, 0.04f * wave);
                        break;
                }
            }
            else if (eq.IsOperating)
            {
                actionPosOffset = new Vector3(
                    Mathf.Sin(Time.time * 55f) * 0.003f,
                    Mathf.Cos(Time.time * 62f) * 0.003f,
                    -0.012f);
            }

            Vector3 finalPos = basePos + bobOffset + new Vector3(_currentSway.x, _currentSway.y, 0f) + actionPosOffset;
            toolHoldPoint.localPosition = finalPos;
            toolHoldPoint.localRotation = Quaternion.Euler(baseEuler + actionRotOffset);
            CurrentToolAnchorLocalPos = finalPos;

            eq.transform.localScale = Vector3.one * scaleMult;
        }

        private void RestorePreviousToolScale()
        {
            if (_scaledTool != null)
            {
                _scaledTool.transform.localScale = Vector3.one;
                _scaledTool = null;
            }
        }

        /// <summary>
        /// Pose calibree pour chaque outil afin qu'il soit nettement visible en bas a droite
        /// en mode Horizontal (Paysage) comme Vertical (Portrait) sur iPhone 16e.
        /// </summary>
        public static void GetCalibratedToolPose(
            WorkshopToolType type, bool isPortrait,
            out Vector3 localPos, out Vector3 localEuler, out float scale)
        {
            // En portrait (ecran plus etroit horizontalement), on rapproche legerement vers le centre X
            float xPort = isPortrait ? 0.145f : 0.225f;
            float yPort = isPortrait ? -0.185f : -0.165f;
            float zPort = isPortrait ? 0.44f : 0.42f;

            switch (type)
            {
                case WorkshopToolType.ScieAMain:
                    localPos = new Vector3(xPort + 0.01f, yPort - 0.01f, zPort + 0.06f);
                    localEuler = new Vector3(-12f, 172f, 6f);
                    scale = 1.05f;
                    break;
                case WorkshopToolType.RabotBois:
                    localPos = new Vector3(xPort, yPort - 0.01f, zPort + 0.02f);
                    localEuler = new Vector3(12f, 165f, -10f);
                    scale = 1.25f;
                    break;
                case WorkshopToolType.CiseauBois:
                    localPos = new Vector3(xPort, yPort, zPort - 0.01f);
                    localEuler = new Vector3(14f, 168f, -12f);
                    scale = 1.35f;
                    break;
                case WorkshopToolType.Visseuse:
                    localPos = new Vector3(xPort + 0.01f, yPort - 0.02f, zPort + 0.01f);
                    localEuler = new Vector3(-4f, 174f, 4f);
                    scale = 1.15f;
                    break;
                case WorkshopToolType.Perceuse:
                    localPos = new Vector3(xPort + 0.01f, yPort - 0.02f, zPort + 0.03f);
                    localEuler = new Vector3(-4f, 174f, 4f);
                    scale = 1.12f;
                    break;
                case WorkshopToolType.Tournevis:
                    localPos = new Vector3(xPort, yPort, zPort - 0.02f);
                    localEuler = new Vector3(16f, 168f, -10f);
                    scale = 1.35f;
                    break;
                case WorkshopToolType.Marteau:
                    localPos = new Vector3(xPort + 0.02f, yPort - 0.05f, zPort + 0.02f);
                    localEuler = new Vector3(18f, 168f, -8f);
                    scale = 1.05f;
                    break;
                case WorkshopToolType.Tracage:
                    localPos = new Vector3(xPort, yPort, zPort + 0.02f);
                    localEuler = new Vector3(24f, 162f, -14f);
                    scale = 1.10f;
                    break;
                case WorkshopToolType.Colle:
                    localPos = new Vector3(xPort, yPort - 0.02f, zPort);
                    localEuler = new Vector3(10f, 170f, 14f);
                    scale = 1.20f;
                    break;
                case WorkshopToolType.SerreJoint:
                    localPos = new Vector3(xPort + 0.02f, yPort, zPort + 0.08f);
                    localEuler = new Vector3(16f, 152f, 22f);
                    scale = 0.85f;
                    break;
                case WorkshopToolType.Pinceau:
                    localPos = new Vector3(xPort, yPort, zPort);
                    localEuler = new Vector3(22f, 168f, -12f);
                    scale = 1.25f;
                    break;
                default:
                    localPos = new Vector3(xPort, yPort, zPort);
                    localEuler = new Vector3(0f, 174f, 0f);
                    scale = 1.0f;
                    break;
            }
        }
    }
}

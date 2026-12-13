using UnityEngine;

namespace MenuiserieFPS
{
    public enum HandGripPosture
    {
        Idle = 0,
        OneHandTool = 1,
        OneHandBlueprint = 2,
        OneHandCard = 3,
        TwoHandWood = 4,
        TwoHandFurniture = 5
    }

    /// <summary>
    /// Pilote le vrai personnage FPS articule (Personnage_Artisan_FPS) :
    /// - Corps + tablier cuir + jambes animees visibles quand on baisse la camera vers le sol.
    /// - Bras, avant-bras, mains et doigts articules avec Main_Droite_Socket & Main_Gauche_Socket :
    ///   plus AUCUN outil, planche, plan imprime, carte ou meuble ne flotte dans les airs !
    /// - Optimisation iPhone 16e 60 FPS : 100 % procedural sur les Transforms (zero Animator, zero allocation GC).
    /// </summary>
    [DefaultExecutionOrder(50)]
    public class FPSHandsAttachment : MonoBehaviour
    {
        public static FPSHandsAttachment Instance { get; private set; }

        [Header("References Controleur")]
        public FPSInteractionController fpsController;
        public OrientationManager orientationManager;
        public GameObject characterModelRoot;

        [Header("Bones Corps (visibles vers le bas)")]
        public Transform corpsRoot;
        public Transform torsoTransform;
        public Transform leftLegTransform;
        public Transform rightLegTransform;

        [Header("Bones Bras & Mains 3D (suivent la camera FPS)")]
        public Transform leftArmRoot;      // Bras_G
        public Transform leftForearm;      // AvantBras_G
        public Transform leftHand;         // Main_G
        public Transform leftThumb;        // Pouce_G
        public Transform leftFingers;      // Doigts_G
        public Transform leftSocket;       // Main_Gauche_Socket

        public Transform rightArmRoot;     // Bras_D
        public Transform rightForearm;     // AvantBras_D
        public Transform rightHand;        // Main_D
        public Transform rightThumb;       // Pouce_D
        public Transform rightFingers;     // Doigts_D
        public Transform rightSocket;      // Main_Droite_Socket

        public HandGripPosture CurrentPosture { get; private set; } = HandGripPosture.Idle;
        public bool IsRigReady => leftArmRoot != null && rightArmRoot != null && rightSocket != null && leftSocket != null;

        private CharacterController _cc;
        private float _walkPhase;
        private float _actionTimer;
        private float _actionDuration = 0.28f;
        private WorkshopToolType _activeActionTool = WorkshopToolType.None;
        private bool _armsMountedOnCamera;
        private Transform _corpsPivot;
        private Transform _leftArmPivot;
        private Transform _rightArmPivot;
        private Quaternion _leftLegBaseRot, _rightLegBaseRot;
        private Quaternion _leftFingersBaseRot, _rightFingersBaseRot;
        private Quaternion _leftThumbBaseRot, _rightThumbBaseRot;
        private Vector3 _leftShoulderCamPos  = new Vector3(-0.23f, -0.20f, -0.02f);
        private Vector3 _rightShoulderCamPos = new Vector3( 0.23f, -0.20f, -0.02f);

        private void Awake()
        {
            Instance = this;
            if (fpsController == null) fpsController = GetComponent<FPSInteractionController>();
            if (orientationManager == null) orientationManager = FindAnyObjectByType<OrientationManager>();
            _cc = GetComponent<CharacterController>();
            AutoDiscoverRig();
        }

        private void Start()
        {
            AutoDiscoverRig();
            MountArmsOnCamera();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void AutoDiscoverRig()
        {
            Transform searchRoot = characterModelRoot != null ? characterModelRoot.transform : transform;
            if (corpsRoot == null)        corpsRoot        = FindDeep(searchRoot, "Artisan_Corps_Root");
            if (torsoTransform == null)   torsoTransform   = FindDeep(searchRoot, "Artisan_Torse");
            if (leftLegTransform == null) leftLegTransform = FindDeep(searchRoot, "Artisan_Jambe_G");
            if (rightLegTransform == null)rightLegTransform= FindDeep(searchRoot, "Artisan_Jambe_D");

            if (leftArmRoot == null)  leftArmRoot  = FindDeep(searchRoot, "Bras_G");
            if (leftForearm == null)  leftForearm  = FindDeep(searchRoot, "AvantBras_G");
            if (leftHand == null)     leftHand     = FindDeep(searchRoot, "Main_G");
            if (leftThumb == null)    leftThumb    = FindDeep(searchRoot, "Pouce_G");
            if (leftFingers == null)  leftFingers  = FindDeep(searchRoot, "Doigts_G");
            if (leftSocket == null)   leftSocket   = FindDeep(searchRoot, "Main_Gauche_Socket");

            if (rightArmRoot == null) rightArmRoot = FindDeep(searchRoot, "Bras_D");
            if (rightForearm == null) rightForearm = FindDeep(searchRoot, "AvantBras_D");
            if (rightHand == null)    rightHand    = FindDeep(searchRoot, "Main_D");
            if (rightThumb == null)   rightThumb   = FindDeep(searchRoot, "Pouce_D");
            if (rightFingers == null) rightFingers = FindDeep(searchRoot, "Doigts_D");
            if (rightSocket == null)  rightSocket  = FindDeep(searchRoot, "Main_Droite_Socket");

            // Desactive tous les colliders eventuels sur le rig visuel pour ne jamais bloquer le CharacterController ou le Raycast!
            if (characterModelRoot != null)
            {
                Collider[] cols = characterModelRoot.GetComponentsInChildren<Collider>(true);
                for (int i = 0; i < cols.Length; i++)
                    if (cols[i] != null) cols[i].enabled = false;
            }
        }

        public void EnsureMountedNow()
        {
            if (!_armsMountedOnCamera) MountArmsOnCamera();
        }

        private void MountArmsOnCamera()
        {
            if (_armsMountedOnCamera || fpsController == null || fpsController.playerCamera == null) return;
            Transform camT = fpsController.playerCamera.transform;

            // Capture les rotations de repos FBX des sous-articulations (jambes, doigts, pouces)
            if (leftLegTransform != null)  _leftLegBaseRot     = leftLegTransform.localRotation;
            if (rightLegTransform != null) _rightLegBaseRot    = rightLegTransform.localRotation;
            if (leftFingers != null)       _leftFingersBaseRot = leftFingers.localRotation;
            if (rightFingers != null)      _rightFingersBaseRot= rightFingers.localRotation;
            if (leftThumb != null)         _leftThumbBaseRot   = leftThumb.localRotation;
            if (rightThumb != null)        _rightThumbBaseRot  = rightThumb.localRotation;

            // Encapsule chaque racine FBX dans un Pivot Unity propre afin de preserver la conversion Z-Up -> Y-Up (-90 deg X)!
            if (corpsRoot != null)
            {
                GameObject cp = new GameObject("Artisan_Corps_Pivot");
                cp.transform.SetParent(fpsController.transform, false);
                cp.transform.localPosition = new Vector3(0f, -0.90f, -0.07f);
                cp.transform.localRotation = Quaternion.identity;
                _corpsPivot = cp.transform;

                Quaternion origRot = corpsRoot.localRotation;
                corpsRoot.SetParent(_corpsPivot, false);
                corpsRoot.localPosition = Vector3.zero;
                corpsRoot.localRotation = origRot;
            }

            if (leftArmRoot != null)
            {
                GameObject lp = new GameObject("Artisan_Bras_G_Pivot");
                lp.transform.SetParent(camT, false);
                lp.transform.localPosition = _leftShoulderCamPos;
                lp.transform.localRotation = Quaternion.identity;
                _leftArmPivot = lp.transform;

                Quaternion origRot = leftArmRoot.localRotation;
                leftArmRoot.SetParent(_leftArmPivot, false);
                leftArmRoot.localPosition = Vector3.zero;
                leftArmRoot.localRotation = origRot;
            }

            if (rightArmRoot != null)
            {
                GameObject rp = new GameObject("Artisan_Bras_D_Pivot");
                rp.transform.SetParent(camT, false);
                rp.transform.localPosition = _rightShoulderCamPos;
                rp.transform.localRotation = Quaternion.identity;
                _rightArmPivot = rp.transform;

                Quaternion origRot = rightArmRoot.localRotation;
                rightArmRoot.SetParent(_rightArmPivot, false);
                rightArmRoot.localPosition = Vector3.zero;
                rightArmRoot.localRotation = origRot;
            }

            _armsMountedOnCamera = true;
        }

        public void TriggerToolAction(WorkshopToolType type)
        {
            _activeActionTool = type;
            _actionDuration = type == WorkshopToolType.ScieAMain ? 0.36f
                            : (type == WorkshopToolType.RabotBois ? 0.32f
                            : (type == WorkshopToolType.Marteau ? 0.28f : 0.24f));
            _actionTimer = _actionDuration;
        }

        /// <summary>
        /// Calcule la position monde exacte du point de prise physique entre les deux mains
        /// ou dans Main_Droite_Socket selon l'objet tenu.
        /// </summary>
        public bool TryGetPhysicalHoldPose(out Vector3 worldPos, out Quaternion worldRot)
        {
            worldPos = Vector3.zero;
            worldRot = Quaternion.identity;
            if (!IsRigReady || fpsController == null || fpsController.playerCamera == null) return false;

            if (CurrentPosture == HandGripPosture.OneHandBlueprint || CurrentPosture == HandGripPosture.OneHandCard)
            {
                worldPos = rightSocket.position;
                worldRot = fpsController.playerCamera.transform.rotation * Quaternion.Euler(22f, 0f, 0f);
                return true;
            }

            if (CurrentPosture == HandGripPosture.TwoHandWood || CurrentPosture == HandGripPosture.TwoHandFurniture)
            {
                worldPos = (leftSocket.position + rightSocket.position) * 0.5f;
                worldRot = Quaternion.Euler(0f, fpsController.transform.eulerAngles.y, 0f);
                return true;
            }

            return false;
        }

        public void SnapPoseNow()
        {
            if (!_armsMountedOnCamera) MountArmsOnCamera();
            if (!IsRigReady || fpsController == null) return;
            bool driving = TraficVehicleController.ActiveVehicle != null && TraficVehicleController.ActiveVehicle.IsDriving;
            bool bookOpen = DiegeticQuestBook.Instance != null && DiegeticQuestBook.Instance.IsOpen;
            bool showArms = fpsController.GameplayEnabled && !driving && !bookOpen;
            if (_leftArmPivot != null) _leftArmPivot.gameObject.SetActive(showArms);
            if (_rightArmPivot != null) _rightArmPivot.gameObject.SetActive(showArms);
            UpdateArmsPose(1.0f, Vector3.zero, Vector3.zero, Vector3.zero);
        }

        private void LateUpdate()
        {
            if (!_armsMountedOnCamera) MountArmsOnCamera();
            if (!IsRigReady || fpsController == null) return;

            bool driving = TraficVehicleController.ActiveVehicle != null && TraficVehicleController.ActiveVehicle.IsDriving;
            bool bookOpen = DiegeticQuestBook.Instance != null && DiegeticQuestBook.Instance.IsOpen;
            bool showArms = fpsController.GameplayEnabled && !driving && !bookOpen;
            bool showBody = !driving;

            if (_corpsPivot != null && _corpsPivot.gameObject.activeSelf != showBody)
                _corpsPivot.gameObject.SetActive(showBody);
            if (_leftArmPivot != null && _leftArmPivot.gameObject.activeSelf != showArms)
                _leftArmPivot.gameObject.SetActive(showArms);
            if (_rightArmPivot != null && _rightArmPivot.gameObject.activeSelf != showArms)
                _rightArmPivot.gameObject.SetActive(showArms);

            // 1. Animation de marche sur les jambes & bobbing naturel
            float dt = Time.deltaTime;
            float speedNorm = 0f;
            if (_cc != null)
            {
                Vector3 v = _cc.velocity;
                v.y = 0f;
                speedNorm = Mathf.Clamp01(v.magnitude / 3.6f);
            }
            _walkPhase += dt * (speedNorm > 0.05f ? (7.8f + speedNorm * 2.5f) : 1.5f);

            if (showBody && leftLegTransform != null && rightLegTransform != null)
            {
                float legSwing = speedNorm > 0.05f ? Mathf.Sin(_walkPhase) * 28f * speedNorm : 0f;
                leftLegTransform.localRotation  = _leftLegBaseRot  * Quaternion.Euler( legSwing, 0f, 0f);
                rightLegTransform.localRotation = _rightLegBaseRot * Quaternion.Euler(-legSwing, 0f, 0f);
            }

            if (!showArms) return;

            // 2. Determine la posture physique reelle selon l'objet / outil tenu (regle 1 objet en main)
            CurrentPosture = ResolvePosture();
            bool isPortrait = orientationManager != null ? orientationManager.IsPortrait : Screen.height > Screen.width;

            // 3. Calcule l'impulsion d'animation d'action d'outil (sciage, rabotage, ciseau, marteau, vissage)
            Vector3 actionPos = Vector3.zero;
            Vector3 actionRot = Vector3.zero;
            if (_actionTimer > 0f)
            {
                _actionTimer = Mathf.Max(0f, _actionTimer - dt);
                float p = 1f - (_actionTimer / Mathf.Max(0.01f, _actionDuration));
                float wave = Mathf.Sin(p * Mathf.PI);

                switch (_activeActionTool)
                {
                    case WorkshopToolType.ScieAMain:
                        float saw = Mathf.Sin(p * Mathf.PI * 2f);
                        actionPos = new Vector3(0f, -0.02f * wave, 0.11f * saw);
                        actionRot = new Vector3(14f * saw, 0f, 0f);
                        break;
                    case WorkshopToolType.RabotBois:
                        actionPos = new Vector3(0f, -0.025f * wave, 0.12f * wave);
                        actionRot = new Vector3(12f * wave, 0f, 0f);
                        break;
                    case WorkshopToolType.CiseauBois:
                        actionPos = new Vector3(0f, -0.015f * wave, 0.09f * wave);
                        actionRot = new Vector3(10f * wave, 0f, 0f);
                        break;
                    case WorkshopToolType.Marteau:
                        actionPos = new Vector3(0f, -0.04f * wave, 0.06f * wave);
                        actionRot = new Vector3(44f * wave, 0f, -10f * wave);
                        break;
                    default:
                        actionPos = new Vector3(0f, 0f, 0.05f * wave);
                        break;
                }
            }
            else if (fpsController.EquippedTool != null && fpsController.EquippedTool.IsOperating)
            {
                actionPos = new Vector3(Mathf.Sin(Time.time * 54f) * 0.003f, Mathf.Cos(Time.time * 60f) * 0.003f, -0.01f);
            }

            float bobAmp = speedNorm > 0.05f ? 0.011f * speedNorm : 0.0025f;
            Vector3 bob = new Vector3(Mathf.Cos(_walkPhase) * bobAmp, Mathf.Sin(_walkPhase * 2f) * bobAmp, 0f);

            float smooth = Mathf.Clamp01(dt * 14f);
            UpdateArmsPose(smooth, bob, actionPos, actionRot);

            // 5. Les objets & outils sont maintenant directement enfants de Main_Droite_Socket (FPSHandGripController) :
            //    synchronise simplement handHoldPoint pour d'eventuels scripts auxiliaires sans jamais faire flotter l'objet!
            if (fpsController.handHoldPoint != null && rightSocket != null && leftSocket != null)
            {
                fpsController.handHoldPoint.position = (leftSocket.position + rightSocket.position) * 0.5f;
            }
        }

        private void UpdateArmsPose(float smooth, Vector3 bob, Vector3 actionPos, Vector3 actionRot)
        {
            CurrentPosture = ResolvePosture();
            bool isPortrait = orientationManager != null ? orientationManager.IsPortrait : Screen.height > Screen.width;
            float portX = isPortrait ? 0.78f : 1.0f;
            Vector3 lPos, rPos, lEuler, rEuler;
            float lFingerCurl, rFingerCurl, lThumbCurl, rThumbCurl;

            switch (CurrentPosture)
            {
                case HandGripPosture.OneHandTool:
                    // Main droite ferme les doigts autour de la poignee de l'outil (enfant direct de Main_Droite_Socket), bien visible en bas a droite!
                    lPos = new Vector3(-0.26f * portX, -0.34f, -0.10f);
                    lEuler = new Vector3(24f, 14f, -10f);
                    lFingerCurl = 22f;
                    lThumbCurl = 10f;

                    rPos = new Vector3(0.24f * portX, -0.06f, -0.08f) + actionPos;
                    rEuler = new Vector3(4f, -8f, -6f) + actionRot;
                    rFingerCurl = 68f;
                    rThumbCurl = 36f;
                    break;

                case HandGripPosture.OneHandBlueprint:
                    lPos = new Vector3(-0.18f * portX, -0.10f, 0.04f);
                    lEuler = new Vector3(-14f, 22f, 14f);
                    lFingerCurl = 42f;
                    lThumbCurl = 24f;

                    rPos = new Vector3(0.18f * portX, -0.10f, 0.04f);
                    rEuler = new Vector3(-14f, -22f, -14f);
                    rFingerCurl = 44f;
                    rThumbCurl = 24f;
                    break;

                case HandGripPosture.OneHandCard:
                    lPos = new Vector3(-0.26f * portX, -0.34f, -0.10f);
                    lEuler = new Vector3(22f, 12f, -8f);
                    lFingerCurl = 20f;
                    lThumbCurl = 10f;

                    rPos = new Vector3(0.18f * portX, -0.10f, -0.02f);
                    rEuler = new Vector3(-10f, -14f, -10f);
                    rFingerCurl = 52f;
                    rThumbCurl = 30f;
                    break;

                case HandGripPosture.TwoHandWood:
                case HandGripPosture.TwoHandFurniture:
                    float spread = CurrentPosture == HandGripPosture.TwoHandFurniture ? 0.28f : 0.21f;
                    float zReach = CurrentPosture == HandGripPosture.TwoHandFurniture ? 0.14f : 0.06f;
                    lPos = new Vector3(-spread * portX, -0.09f, zReach);
                    lEuler = new Vector3(-8f, 16f, 18f);
                    lFingerCurl = 54f;
                    lThumbCurl = 28f;

                    rPos = new Vector3( spread * portX, -0.09f, zReach);
                    rEuler = new Vector3(-8f, -16f, -18f);
                    rFingerCurl = 54f;
                    rThumbCurl = 28f;
                    break;

                default: // Idle
                    lPos = new Vector3(-0.24f * portX, -0.26f, -0.08f);
                    lEuler = new Vector3(16f, 12f, -6f);
                    lFingerCurl = 18f;
                    lThumbCurl = 10f;

                    rPos = new Vector3( 0.24f * portX, -0.26f, -0.08f);
                    rEuler = new Vector3(16f, -12f, 6f);
                    rFingerCurl = 18f;
                    rThumbCurl = 10f;
                    break;
            }

            if (_leftArmPivot != null)
            {
                _leftArmPivot.localPosition = smooth >= 0.99f ? lPos + bob : Vector3.Lerp(_leftArmPivot.localPosition, lPos + bob, smooth);
                _leftArmPivot.localRotation = smooth >= 0.99f ? Quaternion.Euler(lEuler) : Quaternion.Slerp(_leftArmPivot.localRotation, Quaternion.Euler(lEuler), smooth);
            }
            if (_rightArmPivot != null)
            {
                _rightArmPivot.localPosition = smooth >= 0.99f ? rPos + bob : Vector3.Lerp(_rightArmPivot.localPosition, rPos + bob, smooth);
                _rightArmPivot.localRotation = smooth >= 0.99f ? Quaternion.Euler(rEuler) : Quaternion.Slerp(_rightArmPivot.localRotation, Quaternion.Euler(rEuler), smooth);
            }

            if (leftFingers != null)  leftFingers.localRotation  = smooth >= 0.99f ? _leftFingersBaseRot  * Quaternion.Euler(lFingerCurl, 0f, 0f) : Quaternion.Slerp(leftFingers.localRotation,  _leftFingersBaseRot  * Quaternion.Euler(lFingerCurl, 0f, 0f), smooth);
            if (rightFingers != null) rightFingers.localRotation = smooth >= 0.99f ? _rightFingersBaseRot * Quaternion.Euler(rFingerCurl, 0f, 0f) : Quaternion.Slerp(rightFingers.localRotation, _rightFingersBaseRot * Quaternion.Euler(rFingerCurl, 0f, 0f), smooth);
            if (leftThumb != null)    leftThumb.localRotation    = smooth >= 0.99f ? _leftThumbBaseRot    * Quaternion.Euler(0f, 0f, -lThumbCurl) : Quaternion.Slerp(leftThumb.localRotation,    _leftThumbBaseRot    * Quaternion.Euler(0f, 0f, -lThumbCurl), smooth);
            if (rightThumb != null)   rightThumb.localRotation   = smooth >= 0.99f ? _rightThumbBaseRot   * Quaternion.Euler(0f, 0f,  rThumbCurl) : Quaternion.Slerp(rightThumb.localRotation,   _rightThumbBaseRot   * Quaternion.Euler(0f, 0f,  rThumbCurl), smooth);
        }

        private HandGripPosture ResolvePosture()
        {
            if (fpsController.EquippedTool != null)
                return HandGripPosture.OneHandTool;

            if (fpsController.HeldKeyCard != null)
                return HandGripPosture.OneHandCard;

            GameObject held = fpsController.HeldObject;
            if (held != null)
            {
                if (held.GetComponent<BlueprintSheetItem>() != null)
                    return HandGripPosture.OneHandBlueprint;
                if (held.GetComponent<FinishedFurniture>() != null)
                    return HandGripPosture.TwoHandFurniture;
                return HandGripPosture.TwoHandWood;
            }

            return HandGripPosture.Idle;
        }

        private static Transform FindDeep(Transform parent, string name)
        {
            if (parent == null) return null;
            foreach (Transform c in parent)
            {
                if (c.name == name) return c;
                Transform f = FindDeep(c, name);
                if (f != null) return f;
            }
            return null;
        }
    }
}

using UnityEngine;

namespace MenuiserieFPS
{
    public enum WorkshopToolType
    {
        None = 0,
        Visseuse = 1,
        Perceuse = 2,
        Tournevis = 3,
        Marteau = 4,
        Tracage = 5,
        Colle = 6,
        SerreJoint = 7,
        Pinceau = 8,
        ScieAMain = 9,
        RabotBois = 10,
        CiseauBois = 11
    }

    /// <summary>
    /// Gere l'animation, la physique et l'utilisation des outils FPS (Visseuse, Perceuse, Tournevis, Marteau).
    /// Pilote la rotation du mandrin (Visseuse_Mandrin), du foret (Perceuse_Foret), la gachette (Visseuse_Gachette)
    /// et le vissage progressif des Vis_Bois jusqu'a localPosition.y = 0.
    /// </summary>
    public class PowerDrillTool : MonoBehaviour
    {
        [Header("Identification de l'outil")]
        public WorkshopToolType toolType = WorkshopToolType.Visseuse;
        public bool isUnlocked = true;

        [Header("Sous-pieces animees")]
        public Transform rotatingPart; // Visseuse_Mandrin ou Perceuse_Foret
        public Transform triggerPart;  // Visseuse_Gachette

        [Header("Parametres d'utilisation")]
        [SerializeField] private float chuckSpinSpeed = 1440f;     // deg/s
        [SerializeField] private float screwDriveSpeed = 0.036f;   // m/s (vis de 3.6 cm en ~1s)
        [SerializeField] private float manualDriveSpeed = 0.020f;  // m/s pour le tournevis manuel
        [SerializeField] private float hammerSwingDuration = 0.24f;

        [Header("Position de repos / Shadow Board")]
        public Vector3 benchRestPosition;
        public Quaternion benchRestRotation;
        public ShadowBoardSlot homeShadowSlot;

        public bool IsEquipped { get; private set; }
        public bool IsOperating { get; private set; }

        private AudioSource _audioSource;
        private Vector3 _triggerRestLocalPos;
        private Vector3 _equippedLocalPos;
        private Quaternion _equippedLocalRot;
        private float _hammerTimer;
        private Collider[] _colliders;

        private void Awake()
        {
            benchRestPosition = transform.position;
            benchRestRotation = transform.rotation;
            _colliders = GetComponentsInChildren<Collider>(true);

            // Auto-decouverte des sous-pieces nommees depuis Blender
            if (rotatingPart == null)
            {
                rotatingPart = FindDeepChild(transform, "Visseuse_Mandrin")
                            ?? FindDeepChild(transform, "Perceuse_Foret");
            }
            if (triggerPart == null)
            {
                triggerPart = FindDeepChild(transform, "Visseuse_Gachette");
            }
            if (triggerPart != null)
            {
                _triggerRestLocalPos = triggerPart.localPosition;
            }

            _audioSource = GetComponent<AudioSource>();
            if (_audioSource == null)
            {
                _audioSource = gameObject.AddComponent<AudioSource>();
                _audioSource.spatialBlend = 0.8f;
                _audioSource.loop = true;
                _audioSource.playOnAwake = false;
                _audioSource.volume = 0.45f;
            }

            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
        }

        public void EquipTo(Transform toolHoldPoint)
        {
            IsEquipped = true;
            SetCollidersEnabled(false);

            if (homeShadowSlot != null)
                homeShadowSlot.SetOccupied(false);

            transform.SetParent(toolHoldPoint, false);
            transform.localPosition = Vector3.zero;
            transform.localRotation = Quaternion.identity;

            _equippedLocalPos = transform.localPosition;
            _equippedLocalRot = transform.localRotation;

            VarnishingTool vt = GetComponent<VarnishingTool>();
            if (vt != null) vt.CaptureEquippedRestPose();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.5f);
        }

        public void ReturnToBench()
        {
            StopOperating();
            IsEquipped = false;
            transform.SetParent(null, true);
            if (homeShadowSlot != null && homeShadowSlot.mountPoint != null)
            {
                transform.SetPositionAndRotation(homeShadowSlot.mountPoint.position, homeShadowSlot.mountPoint.rotation);
                homeShadowSlot.SetOccupied(true, gameObject);
            }
            else
            {
                transform.SetPositionAndRotation(benchRestPosition, benchRestRotation);
            }
            SetCollidersEnabled(true);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, transform.position, 0.4f);
        }

        /// <summary>
        /// Appele a chaque frame pendant que le joueur maintient le clic gauche avec l'outil equipe.
        /// </summary>
        public void UseToolContinuous(ScrewSocket targetedSocket, float dt)
        {
            if (!IsEquipped) return;

            IsOperating = true;

            switch (toolType)
            {
                case WorkshopToolType.Visseuse:
                    SpinMotorizedTool(dt, 1.0f);
                    if (targetedSocket != null && targetedSocket.NeedsPreDrill)
                    {
                        targetedSocket.TriggerSplitWarning();
                    }
                    else if (targetedSocket != null && targetedSocket.HasScrew && !targetedSocket.IsDriven)
                    {
                        targetedSocket.DriveScrew(screwDriveSpeed * dt, 720f * dt);
                        transform.localPosition = _equippedLocalPos + Random.insideUnitSphere * 0.0025f;
                    }
                    else
                    {
                        transform.localPosition = Vector3.Lerp(transform.localPosition, _equippedLocalPos, dt * 18f);
                    }
                    break;

                case WorkshopToolType.Perceuse:
                    SpinMotorizedTool(dt, 1.25f);
                    if (targetedSocket != null && targetedSocket.NeedsPreDrill)
                    {
                        targetedSocket.PreDrill(dt * 1.8f);
                    }
                    transform.localPosition = _equippedLocalPos + Random.insideUnitSphere * 0.002f;
                    break;

                case WorkshopToolType.Tournevis:
                    float twist = Mathf.Sin(Time.time * 16f) * 35f;
                    transform.localRotation = _equippedLocalRot * Quaternion.Euler(0f, 0f, twist);
                    if (targetedSocket != null && targetedSocket.NeedsPreDrill)
                    {
                        targetedSocket.TriggerSplitWarning();
                    }
                    else if (targetedSocket != null && targetedSocket.HasScrew && !targetedSocket.IsDriven)
                    {
                        targetedSocket.DriveScrew(manualDriveSpeed * dt, 360f * dt);
                    }
                    break;

                case WorkshopToolType.Marteau:
                    // Le coup de marteau est gere en impulsion via TriggerHammerSwing()
                    break;
            }
        }

        /// <summary>
        /// Declenche un coup de marteau diegetique au clic gauche.
        /// </summary>
        public void TriggerHammerSwing()
        {
            if (!IsEquipped || (toolType != WorkshopToolType.Marteau
                && toolType != WorkshopToolType.ScieAMain
                && toolType != WorkshopToolType.RabotBois
                && toolType != WorkshopToolType.CiseauBois)) return;
            if (_hammerTimer > 0f) return;

            _hammerTimer = hammerSwingDuration;
            AudioClip clip = toolType == WorkshopToolType.ScieAMain
                ? WorkshopAudioSynthesizer.WoodCutClip
                : WorkshopAudioSynthesizer.HammerHitClip;
            AudioSource.PlayClipAtPoint(clip, transform.position, 0.7f);
        }

        /// <summary>
        /// Action des 3 outils manuels de depart sur une piece de bois :
        /// - ScieAMain : coupe une Planche_Brute / Poutre_Brute en 2 moities sur place.
        /// - RabotBois : degrossit et passe le bois a l'etat Rabote.
        /// - CiseauBois : taille/sculpte les assemblages (passe a l'etat Usine).
        /// </summary>
        public bool TriggerManualWoodworkAction(WoodCraftPiece wood, GameObject demiPlanchePrefab, GameObject demiPoutrePrefab)
        {
            if (!IsEquipped || wood == null || wood.IsSnapped) return false;

            TriggerHammerSwing();
            CareerProgressionManager.Instance?.ConsumeWorkEnergy(2.5f);

            if (toolType == WorkshopToolType.ScieAMain)
            {
                if (wood.pieceType != WoodPieceType.PlancheBrute && wood.pieceType != WoodPieceType.PoutreBrute)
                    return false;
                GameObject halfPrefab = wood.pieceType == WoodPieceType.PlancheBrute ? demiPlanchePrefab : demiPoutrePrefab;
                if (halfPrefab == null) return false;

                Vector3 pos = wood.transform.position;
                Quaternion rot = wood.transform.rotation;
                Vector3 right = wood.transform.right;
                WoodData src = wood.GetComponent<WoodData>();

                for (int side = -1; side <= 1; side += 2)
                {
                    GameObject half = Instantiate(halfPrefab, pos + right * (side * 0.22f) + Vector3.up * 0.03f, rot);
                    half.name = halfPrefab.name;
                    if (src != null)
                    {
                        WoodData dst = half.GetComponent<WoodData>() ?? half.AddComponent<WoodData>();
                        dst.CopyMetadataFrom(src);
                    }
                }
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCutClip, pos, 0.85f);
                Destroy(wood.gameObject);
                return true;
            }

            if (toolType == WorkshopToolType.RabotBois)
            {
                WoodData wd = wood.GetComponent<WoodData>() ?? wood.gameObject.AddComponent<WoodData>();
                wd.AdvanceState(WoodState.Rabote);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, wood.transform.position, 0.7f);
                return true;
            }

            if (toolType == WorkshopToolType.CiseauBois)
            {
                WoodData wd = wood.GetComponent<WoodData>() ?? wood.gameObject.AddComponent<WoodData>();
                wd.AdvanceState(WoodState.Usine);
                wd.isDrilled = true;
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, wood.transform.position, 0.7f);
                return true;
            }

            return false;
        }

        public void StopOperating()
        {
            IsOperating = false;
            if (_audioSource != null && _audioSource.isPlaying)
                _audioSource.Stop();

            if (triggerPart != null)
                triggerPart.localPosition = _triggerRestLocalPos;

            if (IsEquipped)
            {
                transform.localPosition = _equippedLocalPos;
                transform.localRotation = _equippedLocalRot;
                VarnishingTool vt = GetComponent<VarnishingTool>();
                if (vt != null) vt.ResetBrushPose();
            }
        }

        private void Update()
        {
            if (!IsEquipped) return;

            if ((toolType == WorkshopToolType.Marteau
                || toolType == WorkshopToolType.ScieAMain
                || toolType == WorkshopToolType.RabotBois
                || toolType == WorkshopToolType.CiseauBois) && _hammerTimer > 0f)
            {
                _hammerTimer -= Time.deltaTime;
                float t = 1f - Mathf.Clamp01(_hammerTimer / hammerSwingDuration);
                float angle = Mathf.Sin(t * Mathf.PI) * -55f;
                transform.localRotation = _equippedLocalRot * Quaternion.Euler(angle, 0f, 0f);
                if (_hammerTimer <= 0f)
                {
                    transform.localRotation = _equippedLocalRot;
                }
            }
        }

        private void SpinMotorizedTool(float dt, float pitch)
        {
            if (rotatingPart != null)
            {
                // En Unity (apres export FBX -Z Forward / Y Up), l'axe du mandrin/foret est l'axe Z local
                rotatingPart.Rotate(Vector3.forward, chuckSpinSpeed * dt, Space.Self);
            }

            if (triggerPart != null)
            {
                triggerPart.localPosition = Vector3.Lerp(
                    triggerPart.localPosition,
                    _triggerRestLocalPos + new Vector3(0f, 0f, 0.008f),
                    dt * 24f);
            }

            if (_audioSource != null && !_audioSource.isPlaying)
            {
                _audioSource.clip = WorkshopAudioSynthesizer.DrillLoopClip;
                _audioSource.pitch = pitch;
                _audioSource.Play();
            }
        }

        private void SetCollidersEnabled(bool enabled)
        {
            if (_colliders == null) return;
            for (int i = 0; i < _colliders.Length; i++)
            {
                if (_colliders[i] != null)
                    _colliders[i].enabled = enabled;
            }
        }

        private static Transform FindDeepChild(Transform parent, string targetName)
        {
            foreach (Transform child in parent)
            {
                if (child.name == targetName) return child;
                Transform found = FindDeepChild(child, targetName);
                if (found != null) return found;
            }
            return null;
        }
    }
}

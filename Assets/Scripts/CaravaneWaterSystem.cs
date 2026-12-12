using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Systeme d'eau diegetique de la Caravane_Joueur_Depart (Quete 1.1) :
    /// - Seau physique saisissable avec E (Caravane_Seau_Eau).
    /// - Robinet exterieur (Caravane_Robinet_Eau) pour remplir le seau avec E.
    /// - Reservoir d'eau interieur (Caravane_Reservoir_Eau) avec jauge 3D lisible :
    ///   verser le seau plein augmente le niveau de +50 % et notifie QuestProgressTracker (>= 50 %).
    /// </summary>
    public class CaravaneWaterSystem : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static CaravaneWaterSystem Instance { get; private set; }

        [Header("Elements physiques de la caravane")]
        public Transform bucketTransform;
        public GameObject bucketWaterVisual;
        public Transform faucetTransform;
        public Transform tankTransform;
        public TextMesh tankGaugeText;

        [Range(0f, 100f)]
        public float waterLevelPercent = 0f;
        public bool isBucketFilled = false;

        public float WaterLevelPercent => waterLevelPercent;

        private Rigidbody _bucketRb;

        private void Awake()
        {
            Instance = this;
        }

        private void Start()
        {
            if (bucketTransform != null)
            {
                _bucketRb = bucketTransform.GetComponent<Rigidbody>();
                BindProxy(bucketTransform, "water_bucket");
            }
            if (faucetTransform != null) BindProxy(faucetTransform, "water_faucet");
            if (tankTransform != null) BindProxy(tankTransform, "water_tank");

            UpdateVisuals();
        }

        private void BindProxy(Transform target, string tag)
        {
            if (target == null) return;
            if (target.GetComponent<Collider>() == null)
            {
                BoxCollider bc = target.gameObject.AddComponent<BoxCollider>();
                bc.size = new Vector3(0.42f, 0.48f, 0.42f);
            }
            MachineButtonProxy proxy = target.GetComponent<MachineButtonProxy>();
            if (proxy == null) proxy = target.gameObject.AddComponent<MachineButtonProxy>();
            proxy.targetMachine = this;
            proxy.actionTag = tag;
        }

        public bool IsPlayerHoldingBucket(FPSInteractionController player)
        {
            return player != null && bucketTransform != null
                && player.HeldObject != null
                && (player.HeldObject == bucketTransform.gameObject
                    || player.HeldObject.transform.IsChildOf(bucketTransform));
        }

        public string GetActionLabel(WoodCraftPiece heldPiece, string actionTag)
        {
            FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
            bool holdingBucket = IsPlayerHoldingBucket(fps);

            switch (actionTag)
            {
                case "water_bucket":
                    if (holdingBucket) return isBucketFilled ? "SEAU PLEIN D'EAU" : "SEAU VIDE";
                    return isBucketFilled ? "PRENDRE SEAU PLEIN (E)" : "PRENDRE SEAU D'EAU (E)";

                case "water_faucet":
                    if (!holdingBucket) return "ROBINET (PRENEZ LE SEAU D'ABORD)";
                    return isBucketFilled ? "SEAU DEJA PLEIN — VERSER AU RESERVOIR" : "REMPLIR LE SEAU AU ROBINET (E)";

                case "water_tank":
                    if (!holdingBucket) return $"RESERVOIR EAU : {Mathf.RoundToInt(waterLevelPercent)}% (APPORTEZ LE SEAU)";
                    if (!isBucketFilled) return "SEAU VIDE — REMPLISSEZ-LE AU ROBINET";
                    return waterLevelPercent >= 100f
                        ? "RESERVOIR EAU PLEIN (100%)"
                        : $"VERSER L'EAU DANS LE RESERVOIR ({Mathf.RoundToInt(waterLevelPercent)}%) [E]";

                default:
                    return $"EAU CARAVANE ({Mathf.RoundToInt(waterLevelPercent)}%)";
            }
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldPiece, string actionTag)
        {
            if (player == null) return false;

            if (actionTag == "water_bucket")
            {
                if (player.HasAnythingInHand) return false;
                if (_bucketRb == null && bucketTransform != null)
                    _bucketRb = bucketTransform.GetComponent<Rigidbody>();
                if (_bucketRb != null)
                {
                    _bucketRb.isKinematic = false;
                    player.PublicGrabRigidbody(_bucketRb, null);
                    return true;
                }
                return false;
            }

            if (actionTag == "water_faucet")
            {
                if (!IsPlayerHoldingBucket(player))
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.5f);
                    return true;
                }
                if (!isBucketFilled)
                {
                    isBucketFilled = true;
                    UpdateVisuals();
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, faucetTransform.position, 0.7f);
                }
                return true;
            }

            if (actionTag == "water_tank")
            {
                if (!IsPlayerHoldingBucket(player) || !isBucketFilled)
                {
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.55f);
                    return true;
                }

                isBucketFilled = false;
                FillTankAmount(50f);
                return true;
            }

            return false;
        }

        public void FillTankAmount(float deltaPercent)
        {
            waterLevelPercent = Mathf.Clamp(waterLevelPercent + Mathf.Max(0f, deltaPercent), 0f, 100f);
            UpdateVisuals();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip,
                tankTransform != null ? tankTransform.position : transform.position, 0.75f);

            QuestProgressTracker.Instance?.NotifyCaravanWaterLevel(waterLevelPercent);
        }

        public void SetWaterLevelFromSave(float savedPercent)
        {
            waterLevelPercent = Mathf.Clamp(savedPercent, 0f, 100f);
            UpdateVisuals();
        }

        private void UpdateVisuals()
        {
            if (bucketWaterVisual != null)
                bucketWaterVisual.SetActive(isBucketFilled);

            if (tankGaugeText != null)
            {
                int pct = Mathf.RoundToInt(waterLevelPercent);
                tankGaugeText.text = pct >= 50
                    ? $"RESERVOIR EAU\n{pct}% (PRET)"
                    : $"RESERVOIR EAU\n{pct}% (MIN 50%)";
                tankGaugeText.color = pct >= 50
                    ? new Color(0.18f, 0.85f, 0.40f)
                    : new Color(0.95f, 0.72f, 0.22f);
            }
        }
    }
}

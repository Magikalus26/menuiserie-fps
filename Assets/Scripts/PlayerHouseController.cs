using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Controleur complet de la premiere maison achetable (Maison_1_Studio_Complete) :
    /// - Verrouillage de la porte d'entree & affichage du panneau "A VENDRE - CADASTRE MAIRIE" avant achat.
    /// - Deblocage automatique des l'achat au Cadastre de la Mairie (ownedHouseIndex >= houseIndex) :
    ///   cle recue, panneau masque, acces libre a la porte d'entree, porte SdB, portillon jardin,
    ///   interrupteur lumieres, lit (dormir & sauvegarder), frigo ouvrable (stockage/snack),
    ///   robinet d'eau courante illimitee (+NRJ) et abattant WC.
    /// - Decoration libre : detecte les meubles artisanaux (FinishedFurniture) poses dans le salon
    ///   et sauvegarde automatiquement leur position/rotation.
    /// - Optimisation iPhone 16e 60 FPS : zero polling par frame (Update anime uniquement pendant une transition).
    /// </summary>
    public class PlayerHouseController : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static PlayerHouseController Maison1Instance { get; private set; }

        [Header("Identite Propriete")]
        public int houseIndex = 1;
        public string houseDisplayName = "Maison 1 - Studio";
        public int housePriceEur = 800;

        [Header("References Mobilier & Parties Mobiles")]
        public GameObject forSaleSignObject;
        public Transform frontDoorPivot;
        public Transform bathDoorPivot;
        public Transform gardenGatePivot;
        public Transform fridgeDoorPivot;
        public Transform toiletLidPivot;
        public Transform lightSwitchTransform;
        public Transform ceilingLampTransform;
        public Transform bedTransform;
        public Transform kitchenFaucetTransform;
        public Transform extFaucetTransform;
        public Transform mailboxTransform;

        public bool IsOwned => CareerProgressionManager.Instance != null
            && CareerProgressionManager.Instance.ownedHouseIndex >= houseIndex;

        public bool IsFrontDoorOpen { get; private set; }
        public bool IsBathDoorOpen { get; private set; }
        public bool IsGardenGateOpen { get; private set; }
        public bool IsFridgeOpen { get; private set; }
        public bool IsToiletLidOpen { get; private set; }
        public bool LightsOn { get; private set; } = true;
        public int PlacedFurnitureCount { get; private set; }

        private Quaternion _frontDoorClosedRot, _bathDoorClosedRot, _gateClosedRot, _fridgeClosedRot, _lidClosedRot;
        private float _frontT, _bathT, _gateT, _fridgeT, _lidT;
        private bool _animating;
        private MaterialPropertyBlock _lampMpb;
        private Renderer[] _lampRenderers;
        private bool _careerSubscribed;

        private void Awake()
        {
            if (houseIndex == 1) Maison1Instance = this;
            _lampMpb = new MaterialPropertyBlock();
        }

        private void Start()
        {
            if (frontDoorPivot != null)  { _frontDoorClosedRot = frontDoorPivot.localRotation;  BindProxy(frontDoorPivot, "front_door"); }
            if (bathDoorPivot != null)   { _bathDoorClosedRot  = bathDoorPivot.localRotation;   BindProxy(bathDoorPivot, "bath_door"); }
            if (gardenGatePivot != null) { _gateClosedRot      = gardenGatePivot.localRotation; BindProxy(gardenGatePivot, "garden_gate"); }
            if (fridgeDoorPivot != null) { _fridgeClosedRot    = fridgeDoorPivot.localRotation; BindProxy(fridgeDoorPivot, "fridge_door"); }
            if (toiletLidPivot != null)  { _lidClosedRot       = toiletLidPivot.localRotation;  BindProxy(toiletLidPivot, "toilet_lid"); }

            if (lightSwitchTransform != null)   BindProxy(lightSwitchTransform, "light_switch");
            if (bedTransform != null)           BindProxy(bedTransform, "sleep_bed");
            if (kitchenFaucetTransform != null) BindProxy(kitchenFaucetTransform, "faucet_kitchen");
            if (extFaucetTransform != null)     BindProxy(extFaucetTransform, "faucet_ext");
            if (mailboxTransform != null)       BindProxy(mailboxTransform, "mailbox");
            if (forSaleSignObject != null)      BindProxy(forSaleSignObject.transform, "for_sale_sign");

            if (ceilingLampTransform != null)
                _lampRenderers = ceilingLampTransform.GetComponentsInChildren<Renderer>(true);

            SubscribeCareer();
            RefreshOwnershipVisuals();
            ApplyLightVisuals();
        }

        private void OnEnable() => SubscribeCareer();

        private void OnDisable()
        {
            if (_careerSubscribed && CareerProgressionManager.Instance != null)
            {
                CareerProgressionManager.Instance.OnCareerChanged -= RefreshOwnershipVisuals;
                _careerSubscribed = false;
            }
        }

        private void SubscribeCareer()
        {
            if (!_careerSubscribed && CareerProgressionManager.Instance != null)
            {
                CareerProgressionManager.Instance.OnCareerChanged += RefreshOwnershipVisuals;
                _careerSubscribed = true;
            }
        }

        private void BindProxy(Transform target, string tag)
        {
            if (target == null) return;
            if (target.GetComponent<Collider>() == null)
            {
                BoxCollider bc = target.gameObject.AddComponent<BoxCollider>();
                MeshFilter mf = target.GetComponent<MeshFilter>();
                if (mf != null && mf.sharedMesh != null)
                {
                    bc.center = mf.sharedMesh.bounds.center;
                    bc.size = Vector3.Max(mf.sharedMesh.bounds.size, new Vector3(0.22f, 0.22f, 0.22f));
                }
                else
                {
                    bc.size = new Vector3(0.35f, 0.35f, 0.35f);
                }
            }
            MachineButtonProxy proxy = target.GetComponent<MachineButtonProxy>();
            if (proxy == null) proxy = target.gameObject.AddComponent<MachineButtonProxy>();
            proxy.targetMachine = this;
            proxy.actionTag = tag;
        }

        public void RefreshOwnershipVisuals()
        {
            bool owned = IsOwned;
            if (forSaleSignObject != null && forSaleSignObject.activeSelf == owned)
                forSaleSignObject.SetActive(!owned);

            if (!owned && IsFrontDoorOpen)
            {
                IsFrontDoorOpen = false;
                _animating = true;
            }
        }

        private void Update()
        {
            if (!_animating) return;

            float dt = Time.deltaTime * 4.2f;
            bool stillMoving = false;

            stillMoving |= StepHinge(frontDoorPivot,  _frontDoorClosedRot, ref _frontT,  IsFrontDoorOpen  ? 1f : 0f, Vector3.up,    94f, dt);
            stillMoving |= StepHinge(bathDoorPivot,   _bathDoorClosedRot,  ref _bathT,   IsBathDoorOpen   ? 1f : 0f, Vector3.up,    92f, dt);
            stillMoving |= StepHinge(gardenGatePivot, _gateClosedRot,      ref _gateT,   IsGardenGateOpen ? 1f : 0f, Vector3.up,   -95f, dt);
            stillMoving |= StepHinge(fridgeDoorPivot, _fridgeClosedRot,    ref _fridgeT, IsFridgeOpen     ? 1f : 0f, Vector3.up,   -98f, dt);
            stillMoving |= StepHinge(toiletLidPivot,  _lidClosedRot,       ref _lidT,    IsToiletLidOpen  ? 1f : 0f, Vector3.right, -85f, dt);

            if (!stillMoving) _animating = false;
        }

        private static bool StepHinge(Transform pivot, Quaternion closedRot, ref float cur, float target, Vector3 axis, float maxAngle, float step)
        {
            if (pivot == null || Mathf.Abs(cur - target) < 0.001f) return false;
            cur = Mathf.MoveTowards(cur, target, step);
            float smooth = cur * cur * (3f - 2f * cur);
            pivot.localRotation = closedRot * Quaternion.AngleAxis(maxAngle * smooth, axis);
            return Mathf.Abs(cur - target) >= 0.001f;
        }

        public string GetActionLabel(WoodCraftPiece heldPiece, string actionTag)
        {
            switch (actionTag)
            {
                case "front_door":
                    if (!IsOwned)
                        return $"MAISON A VENDRE ({housePriceEur} EUR) — CADASTRE MAIRIE";
                    return IsFrontDoorOpen ? "FERMER PORTE MAISON [E]" : "OUVRIR PORTE MAISON (CLE) [E]";

                case "bath_door":
                    return IsBathDoorOpen ? "FERMER SALLE D'EAU [E]" : "OUVRIR SALLE D'EAU [E]";

                case "garden_gate":
                    return IsGardenGateOpen ? "FERMER PORTILLON JARDIN [E]" : "OUVRIR PORTILLON JARDIN [E]";

                case "light_switch":
                    return LightsOn ? "ETEINDRE LUMIERES [E]" : "ALLUMER LUMIERES [E]";

                case "sleep_bed":
                    return IsOwned
                        ? "DORMIR & SAUVEGARDER (NUIT SUIVANTE) [E]"
                        : "ACHETEZ LA MAISON A LA MAIRIE POUR Y DORMIR";

                case "fridge_door":
                {
                    FPSInteractionController fps = FindAnyObjectByType<FPSInteractionController>();
                    if (IsFridgeOpen && fps != null && fps.HeldObject != null)
                    {
                        SupermarketItem food = fps.HeldObject.GetComponent<SupermarketItem>();
                        if (food != null && food.isPaid)
                            return $"RANGER {food.itemName} AU FRIGO [E]";
                    }
                    int stock = CareerProgressionManager.Instance != null ? CareerProgressionManager.Instance.homeFridgeStockCount : 0;
                    if (IsFridgeOpen && stock > 0)
                        return $"MANGER DU FRIGO ({stock} STOCK | +30 NRJ) / FERMER [E]";
                    return IsFridgeOpen ? "FERMER LE FRIGO [E]" : $"OUVRIR LE FRIGO ({stock} PROVISIONS) [E]";
                }

                case "faucet_kitchen":
                case "faucet_ext":
                    return "BOIRE / SE RAFRAICHIR (EAU COURANTE +20 NRJ) [E]";

                case "toilet_lid":
                    return IsToiletLidOpen ? "FERMER ABATTANT WC [E]" : "OUVRIR ABATTANT WC [E]";

                case "for_sale_sign":
                    return $"A VENDRE ({housePriceEur} EUR) — ACHETER AU CADASTRE MAIRIE";

                case "mailbox":
                    return IsOwned
                        ? $"BOITE AUX LETTRES — PROPRIETE : {houseDisplayName.ToUpper()}"
                        : $"MAISON A VENDRE ({housePriceEur} EUR) — CADASTRE MAIRIE";

                default:
                    return houseDisplayName;
            }
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldPiece, string actionTag)
        {
            if (player == null) return false;

            switch (actionTag)
            {
                case "front_door":
                    RefreshOwnershipVisuals();
                    if (!IsOwned)
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip,
                            frontDoorPivot != null ? frontDoorPivot.position : transform.position, 0.70f);
                        return true;
                    }
                    IsFrontDoorOpen = !IsFrontDoorOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        frontDoorPivot != null ? frontDoorPivot.position : transform.position, 0.75f);
                    return true;

                case "bath_door":
                    IsBathDoorOpen = !IsBathDoorOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        bathDoorPivot != null ? bathDoorPivot.position : transform.position, 0.65f);
                    return true;

                case "garden_gate":
                    IsGardenGateOpen = !IsGardenGateOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip,
                        gardenGatePivot != null ? gardenGatePivot.position : transform.position, 0.65f);
                    return true;

                case "light_switch":
                    LightsOn = !LightsOn;
                    ApplyLightVisuals();
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                        lightSwitchTransform != null ? lightSwitchTransform.position : transform.position, 0.80f);
                    return true;

                case "sleep_bed":
                    if (!IsOwned)
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.65f);
                        return true;
                    }
                    CareerProgressionManager.Instance?.SleepAndSave(player);
                    SaveGameManager.Instance?.SaveGame();
                    return true;

                case "fridge_door":
                {
                    // Si le frigo est ouvert et le joueur tient un produit paye -> stockage frigo !
                    if (IsFridgeOpen && player.HeldObject != null)
                    {
                        SupermarketItem food = player.HeldObject.GetComponent<SupermarketItem>();
                        if (food != null && food.isPaid)
                        {
                            player.ReleaseHeldObject();
                            CareerProgressionManager.Instance?.StoreFoodInHomeFridge(1);
                            SaveGameManager.Instance?.SaveGame();
                            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip,
                                fridgeDoorPivot != null ? fridgeDoorPivot.position : transform.position, 0.60f);
                            Destroy(food.gameObject);
                            return true;
                        }
                    }
                    // Si le frigo est ouvert et contient des provisions, mains libres -> grignoter +30 NRJ !
                    if (IsFridgeOpen && !player.HasAnythingInHand && CareerProgressionManager.Instance != null
                        && CareerProgressionManager.Instance.homeFridgeStockCount > 0)
                    {
                        CareerProgressionManager.Instance.homeFridgeStockCount--;
                        CareerProgressionManager.Instance.ApplyFoodBoost(30f, 60f);
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip,
                            fridgeDoorPivot != null ? fridgeDoorPivot.position : transform.position, 0.65f);
                        return true;
                    }
                    IsFridgeOpen = !IsFridgeOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        fridgeDoorPivot != null ? fridgeDoorPivot.position : transform.position, 0.70f);
                    return true;
                }

                case "faucet_kitchen":
                case "faucet_ext":
                    CareerProgressionManager.Instance?.RestoreEnergy(20f);
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip,
                        player.transform.position, 0.55f);
                    return true;

                case "toilet_lid":
                    IsToiletLidOpen = !IsToiletLidOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                        toiletLidPivot != null ? toiletLidPivot.position : transform.position, 0.65f);
                    return true;

                case "for_sale_sign":
                case "mailbox":
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.50f);
                    return true;
            }
            return false;
        }

        private void ApplyLightVisuals()
        {
            if (_lampRenderers == null || _lampMpb == null) return;
            Color emitCol = LightsOn ? new Color(1.00f, 0.92f, 0.70f) * 2.2f : Color.black;
            for (int i = 0; i < _lampRenderers.Length; i++)
            {
                Renderer r = _lampRenderers[i];
                if (r == null) continue;
                r.GetPropertyBlock(_lampMpb);
                _lampMpb.SetColor("_EmissionColor", emitCol);
                r.SetPropertyBlock(_lampMpb);
            }
            if (lightSwitchTransform != null)
            {
                lightSwitchTransform.localRotation = Quaternion.Euler(LightsOn ? 6f : -6f, 0f, 0f);
            }
        }

        /// <summary>
        /// Verifie si un meuble artisanal fini (FinishedFurniture) a ete pose a l'interieur de la maison.
        /// Aligne proprement sur le parquet, met a jour le compteur deco et sauvegarde sa position !
        /// </summary>
        public bool TryRegisterPlacedFurniture(FinishedFurniture furniture)
        {
            if (furniture == null || furniture.isDelivered) return false;
            Vector3 lp = transform.InverseTransformPoint(furniture.transform.position);
            // Emprise interieure Maison_1_Studio : local X in [-3.75, +3.75], Z in [-2.40, +3.60]
            if (Mathf.Abs(lp.x) <= 3.80f && lp.z >= -2.45f && lp.z <= 3.65f && lp.y >= 0.0f && lp.y <= 3.0f)
            {
                // Stabilise doucement le meuble sur le parquet (Y >= 0.22m) et sauvegarde !
                Rigidbody rb = furniture.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
                Vector3 wp = furniture.transform.position;
                float floorY = transform.position.y + 0.225f;
                if (wp.y < floorY)
                {
                    wp.y = floorY;
                    furniture.transform.position = wp;
                }

                CountFurnitureInside();
                SaveGameManager.Instance?.SaveGame();
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, wp, 0.55f);
                return true;
            }
            return false;
        }

        public int CountFurnitureInside()
        {
            int count = 0;
            FinishedFurniture[] all = FindObjectsByType<FinishedFurniture>(FindObjectsInactive.Exclude);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null || all[i].isDelivered) continue;
                Vector3 lp = transform.InverseTransformPoint(all[i].transform.position);
                if (Mathf.Abs(lp.x) <= 3.80f && lp.z >= -2.45f && lp.z <= 3.65f)
                    count++;
            }
            PlacedFurnitureCount = count;
            return count;
        }
    }
}

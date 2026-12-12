using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Controleur multi-maisons pour les maisons achetables du village (Maison_1_Studio, Maison_2_Pavillon, etc.) :
    /// - Verrouillage des portes exterieures (entree & terrasse) + affichage du panneau "A VENDRE" avant achat.
    /// - Deblocage automatique des l'achat au Cadastre de la Mairie (ownedHouseIndex >= houseIndex) :
    ///   cles recues, panneau masque, acces libre a toutes les portes (entree, terrasse, chambre, SdB, portillon),
    ///   eclairages commandes par piece, lit (dormir & sauvegarder), frigo ouvrable, eau courante et WC.
    /// - Decoration libre interieure & exterieure (terrasse bois) avec sauvegarde persistante.
    /// - Optimisation iPhone 16e 60 FPS : zero polling par frame.
    /// </summary>
    public class PlayerHouseController : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static readonly List<PlayerHouseController> AllHouses = new List<PlayerHouseController>();
        public static PlayerHouseController Maison1Instance => GetHouse(1);
        public static PlayerHouseController Maison2Instance => GetHouse(2);
        public static PlayerHouseController Maison3Instance => GetHouse(3);
        public static PlayerHouseController Maison4Instance => GetHouse(4);
        public static PlayerHouseController Maison5Instance => GetHouse(5);

        public static PlayerHouseController GetHouse(int index)
        {
            for (int i = 0; i < AllHouses.Count; i++)
                if (AllHouses[i] != null && AllHouses[i].houseIndex == index)
                    return AllHouses[i];
            return null;
        }

        public static void RefreshAllHousesOwnership()
        {
            for (int i = 0; i < AllHouses.Count; i++)
                if (AllHouses[i] != null) AllHouses[i].RefreshOwnershipVisuals();
        }

        public static bool TryRegisterPlacedFurnitureInAnyHouse(FinishedFurniture furniture)
        {
            if (furniture == null) return false;
            for (int i = 0; i < AllHouses.Count; i++)
            {
                if (AllHouses[i] != null && AllHouses[i].TryRegisterPlacedFurniture(furniture))
                    return true;
            }
            return false;
        }

        [Header("Identite Propriete")]
        public int houseIndex = 1;
        public string houseDisplayName = "Maison 1 - Studio";
        public int housePriceEur = 800;
        public float floorSurfaceLocalY = 0.225f;
        public float upperFloorSurfaceLocalY = -1f; // > 0 sur les maisons R+1 (ex: 3.245f pour Maison_3_Famille)
        public bool lockGardenGateBeforePurchase = false;
        public bool isSlidingGate = false;
        public float slidingGateOffsetX = 5.45f;

        [Header("Zone Decoration Libre (Interieur + Terrasse en local)")]
        public Vector3 decoMinLocal = new Vector3(-3.80f, 0.0f, -2.45f);
        public Vector3 decoMaxLocal = new Vector3( 3.80f, 3.0f,  3.65f);

        [Header("References Mobilier & Parties Mobiles")]
        public GameObject forSaleSignObject;
        public Transform frontDoorPivot;
        public Transform terraceDoorPivot;
        public Transform balconyDoorPivot;
        public Transform garageDoorPivot;
        public Transform garageDoor2Pivot;
        public Transform garageServiceDoorPivot;
        public Transform officeDoorPivot;
        public Transform wcDoorPivot;
        public Transform bedroomDoorPivot;
        public Transform bedroom2DoorPivot;
        public Transform bedroom3DoorPivot;
        public Transform bathDoorPivot;
        public Transform gardenGatePivot;
        public Transform fridgeDoorPivot;
        public Transform toiletLidPivot;
        public Transform secondToiletLidPivot;

        [Header("Eclairages par Piece")]
        public Transform lightSwitchTransform;
        public Transform ceilingLampTransform;
        public Transform bedroomLightSwitchTransform;
        public Transform bedroomLampTransform;
        public Transform bathLightSwitchTransform;
        public Transform bathLampTransform;

        [Header("Equipements Vie Quotidienne")]
        public Transform bedTransform;
        public Transform kitchenFaucetTransform;
        public Transform extFaucetTransform;
        public Transform mailboxTransform;

        public bool IsOwned => CareerProgressionManager.Instance != null
            && CareerProgressionManager.Instance.ownedHouseIndex >= houseIndex;

        public bool IsFrontDoorOpen { get; private set; }
        public bool IsTerraceDoorOpen { get; private set; }
        public bool IsBalconyDoorOpen { get; private set; }
        public bool IsGarageDoorOpen { get; private set; }
        public bool IsGarageDoor2Open { get; private set; }
        public bool IsGarageServiceDoorOpen { get; private set; }
        public bool IsOfficeDoorOpen { get; private set; }
        public bool IsWcDoorOpen { get; private set; }
        public bool IsBedroomDoorOpen { get; private set; }
        public bool IsBedroom2DoorOpen { get; private set; }
        public bool IsBedroom3DoorOpen { get; private set; }
        public bool IsBathDoorOpen { get; private set; }
        public bool IsGardenGateOpen { get; private set; }
        public bool IsFridgeOpen { get; private set; }
        public bool IsToiletLidOpen { get; private set; }
        public bool IsSecondToiletLidOpen { get; private set; }
        public bool LightsOn { get; private set; } = true;
        public bool BedroomLightsOn { get; private set; } = true;
        public bool BathLightsOn { get; private set; } = true;
        public int PlacedFurnitureCount { get; private set; }

        private Quaternion _frontDoorClosedRot, _terraceDoorClosedRot, _balconyDoorClosedRot;
        private Quaternion _garageDoorClosedRot, _garageDoor2ClosedRot, _garageSvcClosedRot, _officeDoorClosedRot, _wcDoorClosedRot;
        private Quaternion _bedroomDoorClosedRot, _bedroom2DoorClosedRot, _bedroom3DoorClosedRot, _bathDoorClosedRot;
        private Quaternion _gateClosedRot, _fridgeClosedRot, _lidClosedRot, _lid2ClosedRot;
        private Vector3 _gateClosedPos;
        private float _frontT, _terraceT, _balconyT, _garageT, _garage2T, _garageSvcT, _officeT, _wcT;
        private float _bedroomT, _bedroom2T, _bedroom3T, _bathT, _gateT, _fridgeT, _lidT, _lid2T;
        private bool _animating;
        private MaterialPropertyBlock _lampMpb;
        private Renderer[] _lampRenderers, _bedLampRenderers, _bathLampRenderers;
        private bool _careerSubscribed;

        private void Awake()
        {
            if (!AllHouses.Contains(this)) AllHouses.Add(this);
            _lampMpb = new MaterialPropertyBlock();
        }

        private void OnDestroy()
        {
            AllHouses.Remove(this);
        }

        private void Start()
        {
            if (frontDoorPivot != null)         { _frontDoorClosedRot   = frontDoorPivot.localRotation;         BindProxy(frontDoorPivot, "front_door"); }
            if (terraceDoorPivot != null)       { _terraceDoorClosedRot = terraceDoorPivot.localRotation;       BindProxy(terraceDoorPivot, "terrace_door"); }
            if (balconyDoorPivot != null)       { _balconyDoorClosedRot = balconyDoorPivot.localRotation;       BindProxy(balconyDoorPivot, "balcony_door"); }
            if (garageDoorPivot != null)        { _garageDoorClosedRot  = garageDoorPivot.localRotation;        BindProxy(garageDoorPivot, "garage_door"); }
            if (garageDoor2Pivot != null)       { _garageDoor2ClosedRot = garageDoor2Pivot.localRotation;       BindProxy(garageDoor2Pivot, "garage_door_2"); }
            if (garageServiceDoorPivot != null) { _garageSvcClosedRot   = garageServiceDoorPivot.localRotation; BindProxy(garageServiceDoorPivot, "garage_service_door"); }
            if (officeDoorPivot != null)        { _officeDoorClosedRot  = officeDoorPivot.localRotation;        BindProxy(officeDoorPivot, "office_door"); }
            if (wcDoorPivot != null)            { _wcDoorClosedRot      = wcDoorPivot.localRotation;            BindProxy(wcDoorPivot, "wc_door"); }
            if (bedroomDoorPivot != null)       { _bedroomDoorClosedRot = bedroomDoorPivot.localRotation;       BindProxy(bedroomDoorPivot, "bedroom_door"); }
            if (bedroom2DoorPivot != null)      { _bedroom2DoorClosedRot= bedroom2DoorPivot.localRotation;      BindProxy(bedroom2DoorPivot, "bedroom2_door"); }
            if (bedroom3DoorPivot != null)      { _bedroom3DoorClosedRot= bedroom3DoorPivot.localRotation;      BindProxy(bedroom3DoorPivot, "bedroom3_door"); }
            if (bathDoorPivot != null)          { _bathDoorClosedRot    = bathDoorPivot.localRotation;          BindProxy(bathDoorPivot, "bath_door"); }
            if (gardenGatePivot != null)        { _gateClosedRot        = gardenGatePivot.localRotation;        _gateClosedPos = gardenGatePivot.localPosition; BindProxy(gardenGatePivot, "garden_gate"); }
            if (fridgeDoorPivot != null)        { _fridgeClosedRot      = fridgeDoorPivot.localRotation;        BindProxy(fridgeDoorPivot, "fridge_door"); }
            if (toiletLidPivot != null)         { _lidClosedRot         = toiletLidPivot.localRotation;         BindProxy(toiletLidPivot, "toilet_lid"); }
            if (secondToiletLidPivot != null)   { _lid2ClosedRot        = secondToiletLidPivot.localRotation;   BindProxy(secondToiletLidPivot, "toilet_lid_2"); }

            if (lightSwitchTransform != null)        BindProxy(lightSwitchTransform, "light_switch");
            if (bedroomLightSwitchTransform != null) BindProxy(bedroomLightSwitchTransform, "light_switch_bedroom");
            if (bathLightSwitchTransform != null)    BindProxy(bathLightSwitchTransform, "light_switch_bath");
            if (bedTransform != null)                BindProxy(bedTransform, "sleep_bed");
            if (kitchenFaucetTransform != null)      BindProxy(kitchenFaucetTransform, "faucet_kitchen");
            if (extFaucetTransform != null)          BindProxy(extFaucetTransform, "faucet_ext");
            if (mailboxTransform != null)            BindProxy(mailboxTransform, "mailbox");
            if (forSaleSignObject != null)           BindProxy(forSaleSignObject.transform, "for_sale_sign");

            if (ceilingLampTransform != null) _lampRenderers = ceilingLampTransform.GetComponentsInChildren<Renderer>(true);
            if (bedroomLampTransform != null) _bedLampRenderers = bedroomLampTransform.GetComponentsInChildren<Renderer>(true);
            if (bathLampTransform != null)    _bathLampRenderers = bathLampTransform.GetComponentsInChildren<Renderer>(true);

            SubscribeCareer();
            RefreshOwnershipVisuals();
            ApplyLightVisuals(_lampRenderers, lightSwitchTransform, LightsOn);
            ApplyLightVisuals(_bedLampRenderers, bedroomLightSwitchTransform, BedroomLightsOn);
            ApplyLightVisuals(_bathLampRenderers, bathLightSwitchTransform, BathLightsOn);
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

            if (!owned && (IsFrontDoorOpen || IsTerraceDoorOpen || IsBalconyDoorOpen || IsGarageDoorOpen || IsGarageDoor2Open || (lockGardenGateBeforePurchase && IsGardenGateOpen)))
            {
                IsFrontDoorOpen = false;
                IsTerraceDoorOpen = false;
                IsBalconyDoorOpen = false;
                IsGarageDoorOpen = false;
                IsGarageDoor2Open = false;
                if (lockGardenGateBeforePurchase) IsGardenGateOpen = false;
                _animating = true;
            }
        }

        private void Update()
        {
            if (!_animating) return;

            float dt = Time.deltaTime * 4.2f;
            bool stillMoving = false;

            stillMoving |= StepHinge(frontDoorPivot,         _frontDoorClosedRot,   ref _frontT,     IsFrontDoorOpen         ? 1f : 0f, Vector3.up,    94f, dt);
            stillMoving |= StepHinge(terraceDoorPivot,       _terraceDoorClosedRot, ref _terraceT,   IsTerraceDoorOpen       ? 1f : 0f, Vector3.up,   -94f, dt);
            stillMoving |= StepHinge(balconyDoorPivot,       _balconyDoorClosedRot, ref _balconyT,   IsBalconyDoorOpen       ? 1f : 0f, Vector3.up,    94f, dt);
            stillMoving |= StepHinge(garageDoorPivot,        _garageDoorClosedRot,  ref _garageT,    IsGarageDoorOpen        ? 1f : 0f, Vector3.right, 84f, dt);
            stillMoving |= StepHinge(garageDoor2Pivot,       _garageDoor2ClosedRot, ref _garage2T,   IsGarageDoor2Open       ? 1f : 0f, Vector3.right, 84f, dt);
            stillMoving |= StepHinge(garageServiceDoorPivot, _garageSvcClosedRot,   ref _garageSvcT, IsGarageServiceDoorOpen ? 1f : 0f, Vector3.up,    92f, dt);
            stillMoving |= StepHinge(officeDoorPivot,        _officeDoorClosedRot,  ref _officeT,    IsOfficeDoorOpen        ? 1f : 0f, Vector3.up,    92f, dt);
            stillMoving |= StepHinge(wcDoorPivot,            _wcDoorClosedRot,      ref _wcT,        IsWcDoorOpen            ? 1f : 0f, Vector3.up,    92f, dt);
            stillMoving |= StepHinge(bedroomDoorPivot,       _bedroomDoorClosedRot, ref _bedroomT,   IsBedroomDoorOpen       ? 1f : 0f, Vector3.up,    92f, dt);
            stillMoving |= StepHinge(bedroom2DoorPivot,      _bedroom2DoorClosedRot,ref _bedroom2T,  IsBedroom2DoorOpen      ? 1f : 0f, Vector3.up,    92f, dt);
            stillMoving |= StepHinge(bedroom3DoorPivot,      _bedroom3DoorClosedRot,ref _bedroom3T,  IsBedroom3DoorOpen      ? 1f : 0f, Vector3.up,    92f, dt);
            stillMoving |= StepHinge(bathDoorPivot,          _bathDoorClosedRot,    ref _bathT,      IsBathDoorOpen          ? 1f : 0f, Vector3.up,    92f, dt);
            stillMoving |= isSlidingGate
                ? StepSlide(gardenGatePivot, _gateClosedPos, ref _gateT, IsGardenGateOpen ? 1f : 0f, Vector3.right * slidingGateOffsetX, dt * 0.72f)
                : StepHinge(gardenGatePivot, _gateClosedRot, ref _gateT, IsGardenGateOpen ? 1f : 0f, Vector3.up, -95f, dt);
            stillMoving |= StepHinge(fridgeDoorPivot,        _fridgeClosedRot,      ref _fridgeT,    IsFridgeOpen            ? 1f : 0f, Vector3.up,   -98f, dt);
            stillMoving |= StepHinge(toiletLidPivot,         _lidClosedRot,         ref _lidT,       IsToiletLidOpen         ? 1f : 0f, Vector3.right,-85f, dt);
            stillMoving |= StepHinge(secondToiletLidPivot,   _lid2ClosedRot,        ref _lid2T,      IsSecondToiletLidOpen   ? 1f : 0f, Vector3.right, 85f, dt);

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

        private static bool StepSlide(Transform pivot, Vector3 closedPos, ref float cur, float target, Vector3 localOffset, float step)
        {
            if (pivot == null || Mathf.Abs(cur - target) < 0.001f) return false;
            cur = Mathf.MoveTowards(cur, target, step);
            float smooth = cur * cur * (3f - 2f * cur);
            pivot.localPosition = closedPos + localOffset * smooth;
            return Mathf.Abs(cur - target) >= 0.001f;
        }

        public string GetActionLabel(WoodCraftPiece heldPiece, string actionTag)
        {
            string kind = houseIndex == 2 ? "PAVILLON"
                : (houseIndex == 3 ? "MAISON FAMILIALE"
                : (houseIndex == 4 ? "DEMEURE BOURGEOISE"
                : (houseIndex == 5 ? "VILLA D'ARCHITECTE" : "MAISON")));
            switch (actionTag)
            {
                case "front_door":
                    if (!IsOwned)
                        return $"{kind} A VENDRE ({housePriceEur} EUR) — CADASTRE MAIRIE";
                    return IsFrontDoorOpen ? $"FERMER PORTE {kind} [E]" : $"OUVRIR PORTE {kind} (CLE) [E]";

                case "terrace_door":
                    if (!IsOwned)
                        return $"{kind} A VENDRE ({housePriceEur} EUR) — CADASTRE MAIRIE";
                    return IsTerraceDoorOpen ? "FERMER PORTE TERRASSE [E]" : "OUVRIR PORTE TERRASSE [E]";

                case "balcony_door":
                    if (!IsOwned)
                        return $"{kind} A VENDRE ({housePriceEur} EUR) — CADASTRE MAIRIE";
                    return IsBalconyDoorOpen ? "FERMER PORTE BALCON [E]" : "OUVRIR PORTE BALCON [E]";

                case "garage_door":
                    if (!IsOwned)
                        return $"GARAGE VERROUILLE — ACHETER AU CADASTRE MAIRIE ({housePriceEur} EUR)";
                    if (garageDoor2Pivot == null)
                        return IsGarageDoorOpen ? "FERMER PORTE GARAGE [E]" : "OUVRIR PORTE GARAGE (RENAULT TRAFIC) [E]";
                    return IsGarageDoorOpen ? "FERMER PORTE GARAGE GAUCHE [E]" : "OUVRIR PORTE GARAGE GAUCHE (RENAULT TRAFIC) [E]";

                case "garage_door_2":
                    if (!IsOwned)
                        return $"DOUBLE GARAGE VERROUILLE — CADASTRE MAIRIE ({housePriceEur} EUR)";
                    return IsGarageDoor2Open ? "FERMER PORTE GARAGE DROITE [E]" : "OUVRIR PORTE GARAGE DROITE [E]";

                case "garage_service_door":
                    return IsGarageServiceDoorOpen ? "FERMER ACCES GARAGE [E]" : "OUVRIR ACCES GARAGE [E]";

                case "office_door":
                    return IsOfficeDoorOpen ? "FERMER BUREAU / BIBLIOTHEQUE [E]" : "OUVRIR BUREAU / BIBLIOTHEQUE [E]";

                case "wc_door":
                    return IsWcDoorOpen ? "FERMER WC [E]" : "OUVRIR WC [E]";

                case "bedroom_door":
                    return IsBedroomDoorOpen ? "FERMER SUITE PARENTALE [E]" : "OUVRIR SUITE PARENTALE [E]";

                case "bedroom2_door":
                    return IsBedroom2DoorOpen ? "FERMER CHAMBRE 2 [E]" : "OUVRIR CHAMBRE 2 [E]";

                case "bedroom3_door":
                    return IsBedroom3DoorOpen ? "FERMER CHAMBRE 3 [E]" : "OUVRIR CHAMBRE 3 [E]";

                case "bath_door":
                    return IsBathDoorOpen ? "FERMER SALLE DE BAIN [E]" : "OUVRIR SALLE DE BAIN [E]";

                case "garden_gate":
                    if (lockGardenGateBeforePurchase && !IsOwned)
                        return $"{kind} A VENDRE ({housePriceEur} EUR) — CADASTRE MAIRIE";
                    if (isSlidingGate)
                        return IsGardenGateOpen ? "FERMER PORTAIL COULISSANT [E]" : "OUVRIR PORTAIL COULISSANT [E]";
                    return IsGardenGateOpen ? "FERMER PORTAIL [E]" : "OUVRIR PORTAIL [E]";

                case "light_switch":
                    return LightsOn ? "ETEINDRE LUMIERE SEJOUR [E]" : "ALLUMER LUMIERE SEJOUR [E]";
                case "light_switch_bedroom":
                    return BedroomLightsOn ? "ETEINDRE LUMIERE CHAMBRE [E]" : "ALLUMER LUMIERE CHAMBRE [E]";
                case "light_switch_bath":
                    return BathLightsOn ? "ETEINDRE LUMIERE SALLE DE BAIN [E]" : "ALLUMER LUMIERE SALLE DE BAIN [E]";

                case "sleep_bed":
                    return IsOwned
                        ? "DORMIR & SAUVEGARDER (NUIT SUIVANTE) [E]"
                        : "ACHETEZ CETTE MAISON A LA MAIRIE POUR Y DORMIR";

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
                case "toilet_lid_2":
                    return IsSecondToiletLidOpen ? "FERMER ABATTANT WC ETAGE [E]" : "OUVRIR ABATTANT WC ETAGE [E]";

                case "for_sale_sign":
                    return $"{kind} A VENDRE ({housePriceEur} EUR) — CADASTRE MAIRIE";

                case "mailbox":
                    return IsOwned
                        ? $"BOITE AUX LETTRES — PROPRIETE : {houseDisplayName.ToUpper()}"
                        : $"{kind} A VENDRE ({housePriceEur} EUR) — CADASTRE MAIRIE";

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

                case "terrace_door":
                    RefreshOwnershipVisuals();
                    if (!IsOwned)
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip,
                            terraceDoorPivot != null ? terraceDoorPivot.position : transform.position, 0.70f);
                        return true;
                    }
                    IsTerraceDoorOpen = !IsTerraceDoorOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        terraceDoorPivot != null ? terraceDoorPivot.position : transform.position, 0.75f);
                    return true;

                case "balcony_door":
                    RefreshOwnershipVisuals();
                    if (!IsOwned)
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip,
                            balconyDoorPivot != null ? balconyDoorPivot.position : transform.position, 0.70f);
                        return true;
                    }
                    IsBalconyDoorOpen = !IsBalconyDoorOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        balconyDoorPivot != null ? balconyDoorPivot.position : transform.position, 0.75f);
                    return true;

                case "garage_door":
                    RefreshOwnershipVisuals();
                    if (!IsOwned)
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip,
                            garageDoorPivot != null ? garageDoorPivot.position : transform.position, 0.75f);
                        return true;
                    }
                    IsGarageDoorOpen = !IsGarageDoorOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        garageDoorPivot != null ? garageDoorPivot.position : transform.position, 0.85f);
                    return true;

                case "garage_door_2":
                    RefreshOwnershipVisuals();
                    if (!IsOwned)
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip,
                            garageDoor2Pivot != null ? garageDoor2Pivot.position : transform.position, 0.75f);
                        return true;
                    }
                    IsGarageDoor2Open = !IsGarageDoor2Open;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        garageDoor2Pivot != null ? garageDoor2Pivot.position : transform.position, 0.85f);
                    return true;

                case "garage_service_door":
                    IsGarageServiceDoorOpen = !IsGarageServiceDoorOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        garageServiceDoorPivot != null ? garageServiceDoorPivot.position : transform.position, 0.65f);
                    return true;

                case "office_door":
                    IsOfficeDoorOpen = !IsOfficeDoorOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        officeDoorPivot != null ? officeDoorPivot.position : transform.position, 0.65f);
                    return true;

                case "wc_door":
                    IsWcDoorOpen = !IsWcDoorOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        wcDoorPivot != null ? wcDoorPivot.position : transform.position, 0.65f);
                    return true;

                case "bedroom_door":
                    IsBedroomDoorOpen = !IsBedroomDoorOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        bedroomDoorPivot != null ? bedroomDoorPivot.position : transform.position, 0.65f);
                    return true;

                case "bedroom2_door":
                    IsBedroom2DoorOpen = !IsBedroom2DoorOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        bedroom2DoorPivot != null ? bedroom2DoorPivot.position : transform.position, 0.65f);
                    return true;

                case "bedroom3_door":
                    IsBedroom3DoorOpen = !IsBedroom3DoorOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        bedroom3DoorPivot != null ? bedroom3DoorPivot.position : transform.position, 0.65f);
                    return true;

                case "bath_door":
                    IsBathDoorOpen = !IsBathDoorOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.CarDoorLatchClip,
                        bathDoorPivot != null ? bathDoorPivot.position : transform.position, 0.65f);
                    return true;

                case "garden_gate":
                    RefreshOwnershipVisuals();
                    if (lockGardenGateBeforePurchase && !IsOwned)
                    {
                        AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip,
                            gardenGatePivot != null ? gardenGatePivot.position : transform.position, 0.70f);
                        return true;
                    }
                    IsGardenGateOpen = !IsGardenGateOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip,
                        gardenGatePivot != null ? gardenGatePivot.position : transform.position, 0.65f);
                    return true;

                case "light_switch":
                    LightsOn = !LightsOn;
                    ApplyLightVisuals(_lampRenderers, lightSwitchTransform, LightsOn);
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                        lightSwitchTransform != null ? lightSwitchTransform.position : transform.position, 0.80f);
                    return true;

                case "light_switch_bedroom":
                    BedroomLightsOn = !BedroomLightsOn;
                    ApplyLightVisuals(_bedLampRenderers, bedroomLightSwitchTransform, BedroomLightsOn);
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                        bedroomLightSwitchTransform != null ? bedroomLightSwitchTransform.position : transform.position, 0.80f);
                    return true;

                case "light_switch_bath":
                    BathLightsOn = !BathLightsOn;
                    ApplyLightVisuals(_bathLampRenderers, bathLightSwitchTransform, BathLightsOn);
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                        bathLightSwitchTransform != null ? bathLightSwitchTransform.position : transform.position, 0.80f);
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
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, player.transform.position, 0.55f);
                    return true;

                case "toilet_lid":
                    IsToiletLidOpen = !IsToiletLidOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                        toiletLidPivot != null ? toiletLidPivot.position : transform.position, 0.65f);
                    return true;

                case "toilet_lid_2":
                    IsSecondToiletLidOpen = !IsSecondToiletLidOpen;
                    _animating = true;
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip,
                        secondToiletLidPivot != null ? secondToiletLidPivot.position : transform.position, 0.65f);
                    return true;

                case "for_sale_sign":
                case "mailbox":
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.50f);
                    return true;
            }
            return false;
        }

        private void ApplyLightVisuals(Renderer[] rends, Transform sw, bool isOn)
        {
            if (rends != null && _lampMpb != null)
            {
                Color emitCol = isOn ? new Color(1.00f, 0.92f, 0.70f) * 2.2f : Color.black;
                for (int i = 0; i < rends.Length; i++)
                {
                    Renderer r = rends[i];
                    if (r == null) continue;
                    r.GetPropertyBlock(_lampMpb);
                    _lampMpb.SetColor("_EmissionColor", emitCol);
                    r.SetPropertyBlock(_lampMpb);
                }
            }
            if (sw != null)
                sw.localRotation = Quaternion.Euler(isOn ? 6f : -6f, 0f, 0f);
        }

        public bool IsPointInsideDecoBounds(Vector3 worldPos)
        {
            Vector3 lp = transform.InverseTransformPoint(worldPos);
            return lp.x >= decoMinLocal.x && lp.x <= decoMaxLocal.x
                && lp.y >= decoMinLocal.y && lp.y <= decoMaxLocal.y
                && lp.z >= decoMinLocal.z && lp.z <= decoMaxLocal.z;
        }

        public bool TryRegisterPlacedFurniture(FinishedFurniture furniture)
        {
            if (furniture == null || furniture.isDelivered) return false;
            if (!IsPointInsideDecoBounds(furniture.transform.position)) return false;

            Rigidbody rb = furniture.GetComponent<Rigidbody>();
            if (rb != null)
            {
                rb.linearVelocity = Vector3.zero;
                rb.angularVelocity = Vector3.zero;
            }
            Vector3 wp = furniture.transform.position;
            Vector3 lp = transform.InverseTransformPoint(wp);
            float localFloorY = (upperFloorSurfaceLocalY > 0f && lp.y >= upperFloorSurfaceLocalY - 0.55f)
                ? upperFloorSurfaceLocalY
                : floorSurfaceLocalY;
            float floorY = transform.position.y + localFloorY;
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

        public int CountFurnitureInside()
        {
            int count = 0;
            FinishedFurniture[] all = FindObjectsByType<FinishedFurniture>(FindObjectsInactive.Exclude);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null && !all[i].isDelivered && IsPointInsideDecoBounds(all[i].transform.position))
                    count++;
            }
            PlacedFurnitureCount = count;
            return count;
        }
    }
}

using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Emplacement physique de plan sur Atelier_Pupitre_Plan (PupitreBlueprintSlot) :
    /// - Quand le joueur tient un Plan_Meuble_Physique dans Main_Droite_Socket, vise le pupitre
    ///   et appuie sur [E], le plan quitte sa main et se POSE PHYSIQUEMENT A PLAT sur le pupitre
    ///   (maintenu sous les pinces, 100 % visible en 3D).
    /// - Declenche immediatement l'apparition du fantome 3D etape par etape sur Atelier_Table_Montage_Etabli
    ///   (ProgressiveFurnitureBuilder) et des boutons du pupitre (PupitreMethodSelector / PupitreStepGuideUI).
    /// - Reprendre le plan [E] mains vides le remet dans Main_Droite_Socket et repasse en Mode Libre Total !
    /// </summary>
    public class PupitreBlueprintSlot : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static PupitreBlueprintSlot Instance { get; private set; }

        [Header("Ancre physique sur le pupitre")]
        public Transform planDeskAnchor;

        public BlueprintSheetItem MountedPlan { get; private set; }
        public bool HasMountedPlan => MountedPlan != null;
        public FurnitureBlueprintDef ActiveBlueprint => MountedPlan != null ? MountedPlan.Definition : null;

        private FPSInteractionController _cachedFps;

        private void Awake()
        {
            Instance = this;

            if (planDeskAnchor == null)
            {
                Transform existing = transform.Find("Pupitre_Plan_SurfaceAnchor");
                if (existing != null)
                {
                    planDeskAnchor = existing;
                }
                else
                {
                    GameObject anchor = new GameObject("Pupitre_Plan_SurfaceAnchor");
                    anchor.transform.SetParent(transform, false);
                    // Surface inclinee du pupitre juste sous les pinces papier (pose bien a plat!)
                    anchor.transform.localPosition = new Vector3(0f, 1.052f, 0.010f);
                    anchor.transform.localRotation = Quaternion.Euler(22f, 0f, 0f);
                    planDeskAnchor = anchor.transform;
                }
            }
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        /// <summary>
        /// Pose physiquement le plan tenu en main a plat sur le pupitre et allume le fantome sur la table de montage.
        /// </summary>
        public bool PlacePlanOnLectern(BlueprintSheetItem sheet, FPSInteractionController player = null)
        {
            if (sheet == null) return false;

            // Si un ancien plan est deja pose, le libere proprement sur l'etagere basse du pupitre
            if (MountedPlan != null && MountedPlan != sheet)
                ReleaseOldPlanToShelf();

            // Detache proprement de Main_Droite_Socket sans le faire tomber au sol
            if (player != null)
            {
                FPSHandGripController grip = player.GetComponent<FPSHandGripController>();
                if (grip != null) grip.DetachForPlacement(sheet.gameObject);
                player.ClearHeldReferenceOnly(sheet.gameObject);
            }

            MountedPlan = sheet;
            sheet.isMountedOnLectern = true;

            if (sheet.Rb != null)
            {
                if (!sheet.Rb.isKinematic)
                {
                    sheet.Rb.linearVelocity = Vector3.zero;
                    sheet.Rb.angularVelocity = Vector3.zero;
                }
                sheet.Rb.useGravity = false;
                sheet.Rb.isKinematic = true;
            }

            // Pose physiquement a plat sur le pupitre sous les pinces — 100 % VISIBLE EN 3D !
            Transform anchor = planDeskAnchor != null ? planDeskAnchor : transform;
            sheet.transform.SetParent(anchor, false);
            sheet.transform.localPosition = Vector3.zero;
            sheet.transform.localRotation = Quaternion.identity;
            sheet.transform.localScale = new Vector3(1.18f, 1.0f, 1.18f);
            sheet.SetMountedVisualMode(true);

            // Active les colliders du plan pose pour qu'on puisse aussi viser directement la feuille pour la reprendre [E]
            Collider[] cols = sheet.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
                if (cols[i] != null) cols[i].enabled = true;

            // Synchronise le selecteur de methode [ MODE MACHINE ] / [ MODE OUTILS MANUELS ] + Annuler sur le pupitre
            PupitreMethodSelector.Instance?.SetButtonsVisible(true);

            // Synchronise le montage progressif etape par etape sur Atelier_Table_Montage_Etabli !
            ProgressiveFurnitureBuilder.Instance?.StartBlueprintSequence(sheet.Definition);

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.72f);
            return true;
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (_cachedFps == null) _cachedFps = FindAnyObjectByType<FPSInteractionController>();
            BlueprintSheetItem heldPlan = _cachedFps != null && _cachedFps.HeldObject != null
                ? _cachedFps.HeldObject.GetComponent<BlueprintSheetItem>()
                : null;
            if (heldPlan != null)
                return $"POSER PLAN ({heldPlan.Definition.DisplayName.ToUpperInvariant()}) SUR LE PUPITRE [E]";
            if (HasMountedPlan)
                return $"REPRENDRE PLAN ({MountedPlan.Definition.DisplayName.ToUpperInvariant()}) -> MODE LIBRE [E]";
            return "PUPITRE A PLAN (IMPRIMER ET APPORTER UN PLAN DE MEUBLE)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player != null && player.HeldObject != null)
            {
                BlueprintSheetItem heldPlan = player.HeldObject.GetComponent<BlueprintSheetItem>();
                if (heldPlan != null)
                    return PlacePlanOnLectern(heldPlan, player);
            }
            if (HasMountedPlan)
                return TakePlanFromLectern(player);

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.45f);
            return true;
        }

        /// <summary>
        /// Retire le plan physique du pupitre, le place directement dans Main_Droite_Socket et efface le fantome.
        /// </summary>
        public bool TakePlanFromLectern(FPSInteractionController player = null)
        {
            if (MountedPlan == null) return false;

            BlueprintSheetItem sheet = MountedPlan;
            MountedPlan = null;
            sheet.isMountedOnLectern = false;
            sheet.SetMountedVisualMode(false);
            sheet.transform.SetParent(null, true);
            sheet.transform.localScale = Vector3.one;

            // Masque le selecteur de methode sur le pupitre en Mode Libre
            PupitreMethodSelector.Instance?.SetButtonsVisible(false);

            // Efface immediatement le fantome sur Atelier_Table_Montage_Etabli -> Mode Libre Total!
            ProgressiveFurnitureBuilder.Instance?.ClearToFreeMode();

            if (player != null && !player.HasAnythingInHand && sheet.Rb != null)
            {
                player.PublicGrabRigidbody(sheet.Rb, null);
            }
            else if (sheet.Rb != null)
            {
                sheet.transform.position = transform.position + transform.forward * 0.42f + Vector3.up * 0.92f;
                sheet.Rb.isKinematic = false;
                sheet.Rb.useGravity = true;
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.6f);
            return true;
        }

        private void ReleaseOldPlanToShelf()
        {
            if (MountedPlan == null) return;
            BlueprintSheetItem old = MountedPlan;
            MountedPlan = null;
            old.isMountedOnLectern = false;
            old.SetMountedVisualMode(false);
            old.transform.SetParent(transform, false);
            old.transform.localPosition = new Vector3(0f, 0.39f, 0f);
            old.transform.localRotation = Quaternion.identity;
            old.transform.localScale = Vector3.one;
            old.transform.SetParent(null, true);
            if (old.Rb != null)
            {
                old.Rb.isKinematic = false;
                old.Rb.useGravity = true;
            }
        }
    }
}

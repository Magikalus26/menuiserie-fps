using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Zone d'Assemblage Holographique au sol de l'atelier (Atelier_Zone_Assemblage) :
    /// - Des qu'un plan est pose sur Atelier_Pupitre_Plan, projette en surbrillance holographique 3D
    ///   translucide la VRAIE silhouette complete du meuble cible (Meuble_01..10) + chaque emplacement de piece.
    /// - Le joueur apporte ses pieces taillees/conformes et appuie [E] pour les aimanter proprement
    ///   jusqu'a l'assemblage complet du meuble reel 3D (synchronise avec WorkbenchAssemblyStation).
    /// - Optimisation 60 FPS iPhone 16e : zero Update(), 100 % evenementiel + shader mobile BlueprintHaloMobile.
    /// </summary>
    public class WorkshopAssemblyZone : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static WorkshopAssemblyZone Instance { get; private set; }

        [Header("References")]
        public GameObject[] furniturePrefabs = new GameObject[10];
        public Transform hologramAnchor;
        public TextMesh zoneLabelMesh;
        public Renderer floorPadGlowRenderer;

        public bool IsHologramActive { get; private set; }
        public int ActiveBlueprintIndex { get; private set; } = -1;

        private GameObject _fullFurnitureHologram;
        private readonly List<GameObject> _slotGhostMarkers = new List<GameObject>();
        private Material _holoMat;
        private Material _slotPendingMat;
        private Material _slotFilledMat;

        private void Awake()
        {
            Instance = this;
            Shader sh = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (sh != null)
            {
                _holoMat = new Material(sh) { name = "Mat_ZoneHologram", enableInstancing = true };
                _holoMat.SetColor("_BaseColor", new Color(0.18f, 0.84f, 1.0f, 0.32f));

                _slotPendingMat = new Material(sh) { name = "Mat_ZoneSlotPending", enableInstancing = true };
                _slotPendingMat.SetColor("_BaseColor", new Color(1.0f, 0.74f, 0.18f, 0.42f));

                _slotFilledMat = new Material(sh) { name = "Mat_ZoneSlotFilled", enableInstancing = true };
                _slotFilledMat.SetColor("_BaseColor", new Color(0.20f, 1.0f, 0.48f, 0.62f));
            }
            SetHologramForBlueprint(null);
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void SetHologramForBlueprint(FurnitureBlueprintDef blueprint)
        {
            ClearHologram();

            if (blueprint == null)
            {
                IsHologramActive = false;
                ActiveBlueprintIndex = -1;
                if (floorPadGlowRenderer != null) floorPadGlowRenderer.enabled = false;
                if (zoneLabelMesh != null)
                    zoneLabelMesh.text = "ZONE D'ASSEMBLAGE\nPOSEZ UN PLAN SUR LE PUPITRE\n(OU ASSEMBLEZ LIBREMENT SUR ETABLI)";
                return;
            }

            IsHologramActive = true;
            ActiveBlueprintIndex = blueprint.Index;
            if (floorPadGlowRenderer != null) floorPadGlowRenderer.enabled = true;

            Transform anchor = hologramAnchor != null ? hologramAnchor : transform;

            // 1. Instancie la vraie silhouette 3D holographique translucide du meuble complet (sans collider ni Rigidbody!)
            if (furniturePrefabs != null && blueprint.Index >= 0 && blueprint.Index < furniturePrefabs.Length && furniturePrefabs[blueprint.Index] != null)
            {
                _fullFurnitureHologram = Instantiate(furniturePrefabs[blueprint.Index], anchor);
                _fullFurnitureHologram.name = $"Hologram_{blueprint.Id}";
                _fullFurnitureHologram.transform.localPosition = new Vector3(0f, 0.03f, 0f);
                _fullFurnitureHologram.transform.localRotation = Quaternion.identity;

                // Nettoie physique & scripts sur l'hologramme purement visuel
                foreach (var rb in _fullFurnitureHologram.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);
                foreach (var col in _fullFurnitureHologram.GetComponentsInChildren<Collider>(true)) Destroy(col);
                foreach (var ff in _fullFurnitureHologram.GetComponentsInChildren<FinishedFurniture>(true)) Destroy(ff);
                foreach (var d in _fullFurnitureHologram.GetComponentsInChildren<ArticulatedFurnitureDoor>(true)) Destroy(d);
                foreach (var dr in _fullFurnitureHologram.GetComponentsInChildren<ArticulatedFurnitureDrawer>(true)) Destroy(dr);
                foreach (var dh in _fullFurnitureHologram.GetComponentsInChildren<DiegeticHighlight>(true)) Destroy(dh);

                if (_holoMat != null)
                {
                    foreach (var mr in _fullFurnitureHologram.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        Material[] mats = new Material[mr.sharedMaterials.Length];
                        for (int i = 0; i < mats.Length; i++) mats[i] = _holoMat;
                        mr.sharedMaterials = mats;
                        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        mr.receiveShadows = false;
                    }
                }
            }

            // 2. Emplacements lumineux de chaque piece a poser
            for (int i = 0; i < blueprint.Parts.Length; i++)
            {
                GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
                marker.name = $"HoloPartSlot_{i + 1}";
                Destroy(marker.GetComponent<Collider>());
                marker.transform.SetParent(anchor, false);
                marker.transform.localPosition = blueprint.Parts[i].GhostLocalPos + new Vector3(0f, 0.05f, 0f);
                marker.transform.localScale = blueprint.Parts[i].GhostLocalSize * 0.92f;
                if (_slotPendingMat != null)
                    marker.GetComponent<Renderer>().sharedMaterial = _slotPendingMat;
                _slotGhostMarkers.Add(marker);
            }

            RefreshSlotVisuals();
        }

        public void RefreshSlotVisuals()
        {
            WorkbenchAssemblyStation wb = WorkbenchAssemblyStation.Instance;
            if (wb == null || !IsHologramActive) return;

            for (int i = 0; i < _slotGhostMarkers.Count; i++)
            {
                if (_slotGhostMarkers[i] == null) continue;
                bool filled = wb.IsSlotFilled(i);
                _slotGhostMarkers[i].GetComponent<Renderer>().sharedMaterial = filled ? _slotFilledMat : _slotPendingMat;
            }

            if (zoneLabelMesh != null)
            {
                FurnitureBlueprintDef def = FurnitureCatalog.GetByIndex(ActiveBlueprintIndex);
                string status = wb.CanAssembleNow()
                    ? "PRET ! APPUYEZ [E] POUR TERMINER LE MEUBLE"
                    : $"PIECES AIMANTEES : {wb.DepositedCount}/{wb.RequiredCount}";
                zoneLabelMesh.text = $"ZONE ASSEMBLAGE (HOLOGRAMME)\n{def.DisplayName}\n{status}";
            }
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            WorkbenchAssemblyStation wb = WorkbenchAssemblyStation.Instance;
            if (wb == null) return "ZONE D'ASSEMBLAGE";

            if (heldWood != null && !heldWood.IsSnapped)
            {
                RealWoodCarvingMesh carv = heldWood.GetComponent<RealWoodCarvingMesh>();
                string tag = (carv != null && carv.IsBlueprintConforming) ? " (CONFORME ✓)" : "";
                return $"AIMANTER {heldWood.GetDisplayLabel().ToUpperInvariant()}{tag} DANS LA ZONE [E]";
            }

            if (wb.CanAssembleNow())
                return $"FINALISER {wb.ActiveDef.DisplayName.ToUpperInvariant()} [E]";

            return IsHologramActive
                ? $"ZONE ASSEMBLAGE : {wb.ActiveDef.DisplayName.ToUpperInvariant()} ({wb.DepositedCount}/{wb.RequiredCount})"
                : "ZONE ASSEMBLAGE (POSEZ UN PLAN SUR PUPITRE)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            WorkbenchAssemblyStation wb = WorkbenchAssemblyStation.Instance;
            if (wb == null) return false;

            if (heldWood != null && !heldWood.IsSnapped)
            {
                bool ok = wb.TryDepositPiece(heldWood, player);
                if (ok)
                {
                    // Place visuellement la piece aimantee dans l'emplacement holographique de cette zone!
                    int idx = wb.DepositedCount - 1;
                    if (idx >= 0 && idx < _slotGhostMarkers.Count && _slotGhostMarkers[idx] != null)
                    {
                        heldWood.transform.SetParent(hologramAnchor != null ? hologramAnchor : transform, false);
                        heldWood.transform.localPosition = _slotGhostMarkers[idx].transform.localPosition;
                    }
                    RefreshSlotVisuals();
                    // Si toutes les pieces sont maintenant posees -> finalise automatiquement ou au clic E suivant!
                    if (wb.CanAssembleNow())
                    {
                        FinishedFurniture ff = wb.CraftActiveFurniture();
                        if (ff != null)
                        {
                            ff.transform.SetPositionAndRotation(transform.position + Vector3.up * 0.05f, transform.rotation);
                            RefreshSlotVisuals();
                        }
                    }
                }
                return ok;
            }

            if (wb.CanAssembleNow())
            {
                FinishedFurniture ff = wb.CraftActiveFurniture();
                if (ff != null)
                {
                    ff.transform.SetPositionAndRotation(transform.position + Vector3.up * 0.05f, transform.rotation);
                    RefreshSlotVisuals();
                }
                return true;
            }

            return false;
        }

        private void ClearHologram()
        {
            if (_fullFurnitureHologram != null) Destroy(_fullFurnitureHologram);
            _fullFurnitureHologram = null;
            for (int i = 0; i < _slotGhostMarkers.Count; i++)
                if (_slotGhostMarkers[i] != null) Destroy(_slotGhostMarkers[i]);
            _slotGhostMarkers.Clear();
        }
    }
}

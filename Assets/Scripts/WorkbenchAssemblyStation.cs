using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Poste d'assemblage multi-meubles monte directement sur l'Etabli (Etabli) :
    /// - Mode Guide (Plan actif sur Atelier_Pupitre_Plan) : affiche la silhouette fantome lumineuse
    ///   piece par piece sur l'etabli et guide le joueur sans rater l'assemblage.
    /// - Mode Libre Sans Plan : le joueur choisit librement n'importe lequel des 10 meubles (ou variante
    ///   personnalisee) et depose ses pieces decoupees/tournees/fraisees pour assembler.
    /// - Produit de VRAIS meubles 3D Blender PBR (Meuble_01..10) avec l'essence de bois utilisee,
    ///   portes/tiroirs ouvrables, exposables en Boutique (6 podiums) et placables dans les 5 Maisons!
    /// </summary>
    public class WorkbenchAssemblyStation : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static WorkbenchAssemblyStation Instance { get; private set; }

        [Header("Prefabs des 10 Meubles (index 0..9 = Meuble_01..10)")]
        public GameObject[] furniturePrefabs = new GameObject[10];
        public Transform ghostAnchor;
        public Transform outputSpawnPoint;
        public TextMesh statusLabel;

        public int ActiveCatalogIndex { get; private set; }
        public bool IsGuidedByBlueprint => BlueprintGuidanceSystem.Instance != null && BlueprintGuidanceSystem.Instance.HasActiveBlueprint;
        public FurnitureBlueprintDef ActiveDef => FurnitureCatalog.GetByIndex(ActiveCatalogIndex);
        public int DepositedCount => _depositedPieces.Count;
        public int RequiredCount => ActiveDef.Parts.Length;

        private readonly List<WoodCraftPiece> _depositedPieces = new List<WoodCraftPiece>();
        private readonly List<bool> _slotFilled = new List<bool>();
        private readonly List<GameObject> _ghostMeshes = new List<GameObject>();
        private Material _ghostPendingMat;
        private Material _ghostFilledMat;

        private void Awake()
        {
            Instance = this;
            Shader halo = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (halo != null)
            {
                _ghostPendingMat = new Material(halo) { name = "Mat_GhostPending", enableInstancing = true };
                _ghostPendingMat.SetColor("_BaseColor", new Color(0.18f, 0.82f, 1.0f, 0.45f));

                _ghostFilledMat = new Material(halo) { name = "Mat_GhostFilled", enableInstancing = true };
                _ghostFilledMat.SetColor("_BaseColor", new Color(0.22f, 0.96f, 0.46f, 0.62f));
            }
            RebuildGhostSlots();
            RefreshStatusLabel();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public bool IsSlotFilled(int slotIdx)
        {
            return slotIdx >= 0 && slotIdx < _slotFilled.Count && _slotFilled[slotIdx];
        }

        public void OnActiveBlueprintChanged(FurnitureBlueprintDef blueprint)
        {
            if (blueprint != null)
                SelectCatalogIndex(blueprint.Index, resetDeposited: false);
            else
                RefreshStatusLabel();
        }

        public void SelectCatalogIndex(int index, bool resetDeposited = false)
        {
            int len = FurnitureCatalog.All.Length;
            int clamped = ((index % len) + len) % len;
            if (resetDeposited && clamped != ActiveCatalogIndex)
                ReturnDepositedPiecesToBench();

            ActiveCatalogIndex = clamped;
            RebuildGhostSlots();
            RefreshStatusLabel();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            FurnitureBlueprintDef def = ActiveDef;

            if (actionTag == "cycle_free")
            {
                if (IsGuidedByBlueprint)
                    return $"PLAN ACTIF : {def.DisplayName.ToUpperInvariant()}";
                return $"MODE LIBRE — CHOIX MEUBLE : {def.DisplayName.ToUpperInvariant()} [E]";
            }

            if (actionTag == "clear")
                return "RETIRER LES PIECES POSEES [E]";

            if (heldWood != null && !heldWood.IsSnapped)
            {
                int slot = FindMatchingOpenSlot(heldWood, allowLooseFallback: !IsGuidedByBlueprint);
                if (slot >= 0)
                    return $"POSER {heldWood.GetDisplayLabel().ToUpperInvariant()} -> {def.Parts[slot].Label.ToUpperInvariant()} [E]";
                return $"PIECE NON REQUISE ({def.DisplayName}) — RETIREZ PLAN OU CHANGEZ MODE";
            }

            if (CanAssembleNow())
                return $"ASSEMBLER {def.DisplayName.ToUpperInvariant()} ({DepositedCount}/{RequiredCount}) [E]";

            return $"ETABLI : {def.DisplayName.ToUpperInvariant()} ({DepositedCount}/{RequiredCount} PIECES)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "cycle_free")
            {
                if (!IsGuidedByBlueprint)
                {
                    SelectCatalogIndex(ActiveCatalogIndex + 1, resetDeposited: true);
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.65f);
                }
                return true;
            }

            if (actionTag == "clear")
            {
                ReturnDepositedPiecesToBench();
                return true;
            }

            if (heldWood != null && !heldWood.IsSnapped)
            {
                return TryDepositPiece(heldWood, player);
            }

            if (CanAssembleNow())
            {
                CraftActiveFurniture();
                return true;
            }

            // En mode libre, si aucune piece posee et mains vides -> permet de cycler le meuble
            if (!IsGuidedByBlueprint && DepositedCount == 0)
            {
                SelectCatalogIndex(ActiveCatalogIndex + 1, resetDeposited: false);
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.6f);
                return true;
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.5f);
            return true;
        }

        public bool TryDepositPiece(WoodCraftPiece piece, FPSInteractionController player = null)
        {
            if (piece == null || piece.IsSnapped) return false;

            int slot = FindMatchingOpenSlot(piece, allowLooseFallback: !IsGuidedByBlueprint);
            if (slot < 0)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.65f);
                return false;
            }

            player?.ReleaseIfHolding(piece.gameObject);
            _depositedPieces.Add(piece);
            _slotFilled[slot] = true;

            // Place visuellement la piece dans la silhouette fantome sur l'etabli
            Transform anchor = ghostAnchor != null ? ghostAnchor : transform;
            if (piece.Rb != null)
            {
                piece.Rb.isKinematic = true;
                piece.Rb.useGravity = false;
                piece.Rb.linearVelocity = Vector3.zero;
            }
            piece.transform.SetParent(anchor, false);
            piece.transform.localPosition = ActiveDef.Parts[slot].GhostLocalPos;
            piece.transform.localRotation = Quaternion.identity;

            if (slot < _ghostMeshes.Count && _ghostMeshes[slot] != null && _ghostFilledMat != null)
                _ghostMeshes[slot].GetComponent<Renderer>().sharedMaterial = _ghostFilledMat;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, piece.transform.position, 0.8f);
            BlueprintGuidanceSystem.Instance?.RefreshNow();
            WorkshopAssemblyZone.Instance?.RefreshSlotVisuals();
            RefreshStatusLabel();
            return true;
        }

        public bool CanAssembleNow()
        {
            if (_slotFilled.Count == 0) return false;
            for (int i = 0; i < _slotFilled.Count; i++)
                if (!_slotFilled[i]) return false;
            return true;
        }

        public FinishedFurniture CraftActiveFurniture()
        {
            if (!CanAssembleNow()) return null;

            FurnitureBlueprintDef def = ActiveDef;
            GameObject prefab = (ActiveCatalogIndex >= 0 && ActiveCatalogIndex < furniturePrefabs.Length)
                ? furniturePrefabs[ActiveCatalogIndex]
                : null;

            // Calcule l'essence dominante + qualite reelle des pieces utilisees (rabotees, CNC, tournees, percees, poncees)
            WoodSpecies dominantSpecies = WoodSpecies.Pin;
            float avgMult = 0f;
            int woodCount = 0;
            int sandedCount = 0;
            var speciesCount = new Dictionary<WoodSpecies, int>();

            for (int i = 0; i < _depositedPieces.Count; i++)
            {
                WoodCraftPiece p = _depositedPieces[i];
                if (p == null) continue;
                WoodData wd = p.Data != null ? p.Data : p.GetComponent<WoodData>();
                if (wd != null)
                {
                    avgMult += wd.ComputeTotalMultiplier();
                    if (wd.isSanded || (int)wd.state >= (int)WoodState.Ponce) sandedCount++;
                    if (wd.species != WoodSpecies.Verre)
                    {
                        speciesCount[wd.species] = speciesCount.TryGetValue(wd.species, out int c) ? c + 1 : 1;
                    }
                    woodCount++;
                }
            }
            if (woodCount > 0) avgMult /= woodCount;
            else avgMult = 1.0f;

            int bestSpCount = 0;
            foreach (var kvp in speciesCount)
            {
                if (kvp.Value > bestSpCount)
                {
                    bestSpCount = kvp.Value;
                    dominantSpecies = kvp.Key;
                }
            }

            // Consomme les pieces deposees
            for (int i = 0; i < _depositedPieces.Count; i++)
            {
                if (_depositedPieces[i] != null)
                    Destroy(_depositedPieces[i].gameObject);
            }
            _depositedPieces.Clear();
            for (int i = 0; i < _slotFilled.Count; i++) _slotFilled[i] = false;

            // Instancie le vrai meuble 3D Blender PBR!
            Vector3 spawnPos = outputSpawnPoint != null
                ? outputSpawnPoint.position
                : transform.position + transform.forward * 1.15f;
            Quaternion spawnRot = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);

            GameObject go;
            if (prefab != null)
            {
                go = Instantiate(prefab, spawnPos, spawnRot);
            }
            else
            {
                go = GameObject.CreatePrimitive(PrimitiveType.Cube);
                go.transform.SetPositionAndRotation(spawnPos + Vector3.up * 0.4f, spawnRot);
                go.transform.localScale = new Vector3(0.7f, 0.7f, 0.7f);
            }

            string speciesSuffix = WoodData.GetDisplayName(dominantSpecies);
            go.name = $"{def.Id}_{speciesSuffix}";

            FinishedFurniture ff = go.GetComponent<FinishedFurniture>();
            if (ff == null) ff = go.AddComponent<FinishedFurniture>();
            ff.furnitureCatalogId = def.Id;
            ff.furnitureName = $"{def.DisplayName} ({speciesSuffix})";
            ff.saleValue = Mathf.RoundToInt(def.BasePriceEur * avgMult / 5f) * 5;
            ff.qualityMultiplier = avgMult;
            ff.wasSandedBeforeVarnish = sandedCount > 0;
            ff.finishState = sandedCount > 0 ? WoodState.Ponce : WoodState.Usine;
            ff.ApplyCraftedWoodSpecies(dominantSpecies);

            if (go.GetComponent<DiegeticHighlight>() == null)
                go.AddComponent<DiegeticHighlight>();

            // Reinitialise les fantomes pour la prochaine fabrication
            RebuildGhostSlots();
            BlueprintGuidanceSystem.Instance?.RefreshNow();
            WorkshopAssemblyZone.Instance?.RefreshSlotVisuals();
            RefreshStatusLabel();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, spawnPos, 0.9f);
            QuestProgressTracker.Instance?.NotifyStoolAssembled();
            return ff;
        }

        private int FindMatchingOpenSlot(WoodCraftPiece piece, bool allowLooseFallback)
        {
            FurnitureBlueprintDef def = ActiveDef;
            // 1. Correspondance stricte par categorie
            for (int i = 0; i < def.Parts.Length; i++)
            {
                if (_slotFilled[i]) continue;
                if (piece.MatchesCategory(def.Parts[i].Category))
                    return i;
            }
            // 2. En Mode Libre Sans Plan, accepte toute piece bois sur les emplacements bois ouverts (creation libre!)
            if (allowLooseFallback && (piece.Data == null || piece.Data.species != WoodSpecies.Verre))
            {
                for (int i = 0; i < def.Parts.Length; i++)
                {
                    if (_slotFilled[i]) continue;
                    if (def.Parts[i].Category != CraftPartCategory.PlaqueDeVerre)
                        return i;
                }
            }
            return -1;
        }

        public void ReturnDepositedPiecesToBench()
        {
            for (int i = 0; i < _depositedPieces.Count; i++)
            {
                WoodCraftPiece p = _depositedPieces[i];
                if (p == null) continue;
                p.transform.SetParent(null, true);
                p.transform.position = transform.position + new Vector3((i - 1.5f) * 0.25f, 1.05f, -0.30f);
                if (p.Rb != null) { p.Rb.isKinematic = false; p.Rb.useGravity = true; }
            }
            _depositedPieces.Clear();
            RebuildGhostSlots();
            BlueprintGuidanceSystem.Instance?.RefreshNow();
            RefreshStatusLabel();
        }

        private void RebuildGhostSlots()
        {
            for (int i = 0; i < _ghostMeshes.Count; i++)
                if (_ghostMeshes[i] != null) Destroy(_ghostMeshes[i]);
            _ghostMeshes.Clear();
            _slotFilled.Clear();

            FurnitureBlueprintDef def = ActiveDef;
            Transform anchor = ghostAnchor != null ? ghostAnchor : transform;

            for (int i = 0; i < def.Parts.Length; i++)
            {
                _slotFilled.Add(false);
                GameObject ghost = GameObject.CreatePrimitive(PrimitiveType.Cube);
                ghost.name = $"GhostSlot_{i + 1}_{def.Parts[i].Category}";
                Destroy(ghost.GetComponent<Collider>());
                ghost.transform.SetParent(anchor, false);
                ghost.transform.localPosition = def.Parts[i].GhostLocalPos;
                ghost.transform.localScale = def.Parts[i].GhostLocalSize;
                if (_ghostPendingMat != null)
                    ghost.GetComponent<Renderer>().sharedMaterial = _ghostPendingMat;
                // Affiche la silhouette fantome en permanence en mode guide, ou des qu'une piece est posee en mode libre
                ghost.SetActive(IsGuidedByBlueprint || DepositedCount > 0);
                _ghostMeshes.Add(ghost);
            }
        }

        private void RefreshStatusLabel()
        {
            bool showGhosts = IsGuidedByBlueprint || DepositedCount > 0;
            for (int i = 0; i < _ghostMeshes.Count; i++)
                if (_ghostMeshes[i] != null) _ghostMeshes[i].SetActive(showGhosts);

            if (statusLabel == null) return;
            FurnitureBlueprintDef def = ActiveDef;
            string mode = IsGuidedByBlueprint ? "MODE GUIDE (PLAN)" : "MODE LIBRE";
            string action = CanAssembleNow() ? "PRET ! APPUYEZ [E] POUR ASSEMBLER" : $"PIECES : {DepositedCount}/{RequiredCount}";
            statusLabel.text = $"{mode}\n{def.DisplayName}\n{action}";
        }
    }
}

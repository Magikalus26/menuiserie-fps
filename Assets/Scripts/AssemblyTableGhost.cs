using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Table de Montage & Etabli (Atelier_Table_Montage_Etabli) — Double mode :
    /// 1) MODE GUIDE (Plan pose sur Atelier_Pupitre_Plan) :
    ///    - Affiche la silhouette fantome 3D transparente (bleu/vert lumineux leger, shader mobile sans ombre)
    ///      du meuble choisi DIRECTEMENT posee sur le plateau de la table, decomposee piece par piece.
    ///    - Aimante chaque piece taillee posee sur la table [E] jusqu'a l'assemblage complet du meuble solide!
    /// 2) MODE LIBRE TOTAL (AUCUN plan sur le pupitre) :
    ///    - Plateau 100 % VIDE et LIBRE (zero fantome affiche !).
    ///    - Permet de poser librement n'importe quel bois sur le plateau pour le scier/raboter/ciseler/poncer
    ///      a la main ET d'assembler librement ses propres pieces taillees en creation personnalisee sans restriction!
    /// Optimisation 60 FPS iPhone 16e : 100 % evenementiel (zero Update()), shader transparent leger sans ombre.
    /// </summary>
    public class AssemblyTableGhost : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static AssemblyTableGhost Instance { get; private set; }

        [Header("References Table de Montage")]
        public GameObject[] furniturePrefabs = new GameObject[10];
        public Transform tabletopAnchor;
        public Transform outputSpawnPoint;
        public TextMesh tableStatusLabel;

        public bool IsGhostActive { get; private set; }
        public FurnitureBlueprintDef ActiveBlueprint { get; private set; }
        public int ActiveCatalogIndex => ActiveBlueprint != null ? ActiveBlueprint.Index : -1;
        public int DepositedCount => _depositedPieces.Count;
        public int RequiredCount => ActiveBlueprint != null ? ActiveBlueprint.Parts.Length : 0;
        public int FreePlacedPieceCount
        {
            get
            {
                PruneFreePieces();
                return _freeTablePieces.Count;
            }
        }

        private GameObject _ghostSilhouetteRoot;
        private readonly List<GameObject> _slotGhostMarkers = new List<GameObject>();
        private readonly List<WoodCraftPiece> _depositedPieces = new List<WoodCraftPiece>();
        private readonly List<bool> _slotFilled = new List<bool>();
        private readonly List<WoodCraftPiece> _freeTablePieces = new List<WoodCraftPiece>();

        private Material _ghostBodyMat;
        private Material _slotPendingMat;
        private Material _slotFilledMat;

        private void Awake()
        {
            Instance = this;

            if (tabletopAnchor == null)
            {
                GameObject anchor = new GameObject("TableMontage_TopAnchor");
                anchor.transform.SetParent(transform, false);
                anchor.transform.localPosition = new Vector3(0f, 0.905f, 0f);
                anchor.transform.localRotation = Quaternion.identity;
                tabletopAnchor = anchor.transform;
            }

            if (outputSpawnPoint == null)
            {
                GameObject sp = new GameObject("TableMontage_OutputSpawn");
                sp.transform.SetParent(transform, false);
                sp.transform.localPosition = new Vector3(0f, 0.91f, 0f);
                outputSpawnPoint = sp.transform;
            }

            // Shader transparent mobile ultra-leger sans ombre portee (60 FPS iPhone 16e)
            Shader sh = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (sh != null)
            {
                _ghostBodyMat = new Material(sh) { name = "Mat_TableGhostBody", enableInstancing = true };
                _ghostBodyMat.SetColor("_BaseColor", new Color(0.14f, 0.88f, 0.92f, 0.30f));

                _slotPendingMat = new Material(sh) { name = "Mat_TableSlotPending", enableInstancing = true };
                _slotPendingMat.SetColor("_BaseColor", new Color(0.24f, 0.92f, 0.72f, 0.44f));

                _slotFilledMat = new Material(sh) { name = "Mat_TableSlotFilled", enableInstancing = true };
                _slotFilledMat.SetColor("_BaseColor", new Color(0.20f, 1.0f, 0.46f, 0.68f));
            }

            // Demarre en Mode Libre Total : AUCUN fantome affiche tant qu'aucun plan n'est pose sur le pupitre!
            ClearGhost();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public bool IsSlotFilled(int idx)
        {
            return idx >= 0 && idx < _slotFilled.Count && _slotFilled[idx];
        }

        public bool CanAssembleGuidedNow()
        {
            if (!IsGhostActive || _slotFilled.Count == 0) return false;
            for (int i = 0; i < _slotFilled.Count; i++)
                if (!_slotFilled[i]) return false;
            return true;
        }

        /// <summary>
        /// Appele par PupitreBlueprintSlot des qu'un plan physique est pose sur le pupitre.
        /// Affiche la silhouette 3D transparente decomposee piece par piece sur le plateau de la table.
        /// </summary>
        public void ShowGhostForBlueprint(FurnitureBlueprintDef blueprint)
        {
            if (blueprint == null)
            {
                ClearGhost();
                return;
            }

            if (ActiveBlueprint != null && ActiveBlueprint.Index != blueprint.Index)
                ReturnDepositedPiecesToTable();

            ClearGhostVisualsOnly();
            ActiveBlueprint = blueprint;
            IsGhostActive = true;

            _slotFilled.Clear();
            for (int i = 0; i < blueprint.Parts.Length; i++)
                _slotFilled.Add(false);

            Transform anchor = tabletopAnchor != null ? tabletopAnchor : transform;

            // 1. Silhouette fantome 3D transparente complete du meuble posee sur le plateau de la table
            if (furniturePrefabs != null && blueprint.Index >= 0 && blueprint.Index < furniturePrefabs.Length && furniturePrefabs[blueprint.Index] != null)
            {
                _ghostSilhouetteRoot = Instantiate(furniturePrefabs[blueprint.Index], anchor);
                _ghostSilhouetteRoot.name = $"TableGhost_{blueprint.Id}";
                _ghostSilhouetteRoot.transform.localPosition = new Vector3(0f, 0.008f, 0f);
                _ghostSilhouetteRoot.transform.localRotation = Quaternion.identity;

                // Ajuste legerement si le meuble depasse la largeur utile du plateau (ex: Lit Double 2m)
                float scaleFactor = blueprint.Index == 9 ? 0.78f : (blueprint.Index == 8 ? 0.85f : 0.95f);
                _ghostSilhouetteRoot.transform.localScale = Vector3.one * scaleFactor;

                // Supprime toute physique/collider/script de la silhouette purement visuelle
                foreach (var rb in _ghostSilhouetteRoot.GetComponentsInChildren<Rigidbody>(true)) Destroy(rb);
                foreach (var col in _ghostSilhouetteRoot.GetComponentsInChildren<Collider>(true)) Destroy(col);
                foreach (var ff in _ghostSilhouetteRoot.GetComponentsInChildren<FinishedFurniture>(true)) Destroy(ff);
                foreach (var d in _ghostSilhouetteRoot.GetComponentsInChildren<ArticulatedFurnitureDoor>(true)) Destroy(d);
                foreach (var dr in _ghostSilhouetteRoot.GetComponentsInChildren<ArticulatedFurnitureDrawer>(true)) Destroy(dr);
                foreach (var dh in _ghostSilhouetteRoot.GetComponentsInChildren<DiegeticHighlight>(true)) Destroy(dh);

                if (_ghostBodyMat != null)
                {
                    foreach (var mr in _ghostSilhouetteRoot.GetComponentsInChildren<MeshRenderer>(true))
                    {
                        Material[] mats = new Material[mr.sharedMaterials.Length];
                        for (int m = 0; m < mats.Length; m++) mats[m] = _ghostBodyMat;
                        mr.sharedMaterials = mats;
                        mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                        mr.receiveShadows = false;
                    }
                }
            }

            // 2. Emplacements piece par piece (pieds, traverses, plateau, tiroirs...) dans le fantome
            for (int i = 0; i < blueprint.Parts.Length; i++)
            {
                GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cube);
                marker.name = $"TableGhostSlot_{i + 1}_{blueprint.Parts[i].Label}";
                Destroy(marker.GetComponent<Collider>());
                marker.transform.SetParent(anchor, false);
                marker.transform.localPosition = blueprint.Parts[i].GhostLocalPos + new Vector3(0f, 0.012f, 0f);
                marker.transform.localScale = blueprint.Parts[i].GhostLocalSize * 0.94f;
                Renderer mr = marker.GetComponent<Renderer>();
                mr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                mr.receiveShadows = false;
                if (_slotPendingMat != null) mr.sharedMaterial = _slotPendingMat;
                _slotGhostMarkers.Add(marker);
            }

            RefreshLabel();
        }

        /// <summary>
        /// Efface totalement le fantome : la table repasse en Mode Libre Total (plateau 100 % vide et libre).
        /// </summary>
        public void ClearGhost()
        {
            ReturnDepositedPiecesToTable();
            ClearGhostVisualsOnly();
            ActiveBlueprint = null;
            IsGhostActive = false;
            _slotFilled.Clear();
            RefreshLabel();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (IsGhostActive && ActiveBlueprint != null)
            {
                if (heldWood != null && !heldWood.IsSnapped)
                {
                    int slot = FindMatchingOpenSlot(heldWood);
                    if (slot >= 0)
                        return $"AIMANTER {heldWood.GetDisplayLabel().ToUpperInvariant()} -> {ActiveBlueprint.Parts[slot].Label.ToUpperInvariant()} [E]";
                    return $"POSER {heldWood.GetDisplayLabel().ToUpperInvariant()} SUR L'ETABLI [E]";
                }
                if (CanAssembleGuidedNow())
                    return $"TERMINER {ActiveBlueprint.DisplayName.ToUpperInvariant()} [E]";
                return $"MONTAGE PLAN : {ActiveBlueprint.DisplayName.ToUpperInvariant()} ({DepositedCount}/{RequiredCount})";
            }

            // MODE LIBRE TOTAL (aucun plan sur le pupitre)
            if (heldWood != null && !heldWood.IsSnapped)
                return $"POSER {heldWood.GetDisplayLabel().ToUpperInvariant()} SUR L'ETABLI (MODE LIBRE) [E]";

            int freeCount = FreePlacedPieceCount;
            if (freeCount >= 2)
                return $"ASSEMBLER CREATION LIBRE ({freeCount} PIECES) [E]";

            return "TABLE DE MONTAGE & ETABLI (MODE LIBRE — POSEZ BOIS OU PLAN)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            // CAS 1 : Le joueur tient un morceau de bois en main
            if (heldWood != null && !heldWood.IsSnapped)
            {
                // En Mode Guide (plan sur pupitre), aimante dans le fantome transparent!
                if (IsGhostActive && ActiveBlueprint != null)
                {
                    if (TrySnapPieceIntoGhost(heldWood, player))
                    {
                        if (CanAssembleGuidedNow())
                            FinalizeGuidedFurniture();
                        return true;
                    }
                }

                // Sinon (Mode Libre Total ou piece non demandee par le plan), pose proprement a plat sur l'etabli pour tailler/assembler librement!
                PlaceWoodFreeOnTabletop(heldWood, player);
                return true;
            }

            // CAS 2 : Mains vides — Finalise un meuble guide pret
            if (IsGhostActive && CanAssembleGuidedNow())
            {
                FinalizeGuidedFurniture();
                return true;
            }

            // CAS 3 : Mains vides en Mode Libre Total avec >= 2 pieces posees sur le plateau -> assemble une creation libre!
            if (!IsGhostActive && FreePlacedPieceCount >= 2)
            {
                AssembleFreeCustomFurniture();
                return true;
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.45f);
            return true;
        }

        /// <summary>
        /// Aimante une piece de bois dans son emplacement du fantome transparent sur la table.
        /// </summary>
        public bool TrySnapPieceIntoGhost(WoodCraftPiece piece, FPSInteractionController player = null)
        {
            if (!IsGhostActive || ActiveBlueprint == null || piece == null || piece.IsSnapped) return false;

            int slot = FindMatchingOpenSlot(piece);
            if (slot < 0) return false;

            DetachPieceFromPlayer(piece, player);
            _depositedPieces.Add(piece);
            _slotFilled[slot] = true;

            Transform anchor = tabletopAnchor != null ? tabletopAnchor : transform;
            if (piece.Rb != null)
            {
                piece.Rb.linearVelocity = Vector3.zero;
                piece.Rb.angularVelocity = Vector3.zero;
                piece.Rb.useGravity = false;
                piece.Rb.isKinematic = true;
            }
            piece.transform.SetParent(anchor, false);
            piece.transform.localPosition = ActiveBlueprint.Parts[slot].GhostLocalPos + new Vector3(0f, 0.015f, 0f);
            piece.transform.localRotation = Quaternion.identity;

            if (slot < _slotGhostMarkers.Count && _slotGhostMarkers[slot] != null && _slotFilledMat != null)
                _slotGhostMarkers[slot].GetComponent<Renderer>().sharedMaterial = _slotFilledMat;

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, piece.transform.position, 0.82f);
            BlueprintGuidanceSystem.Instance?.RefreshNow();
            RefreshLabel();
            return true;
        }

        /// <summary>
        /// Pose librement un morceau de bois a plat sur le plateau en hetre de la table (Mode Libre Total)
        /// pour pouvoir le tailler a la main (scie, rabot, ciseau, poncage) ou l'assembler librement.
        /// </summary>
        public void PlaceWoodFreeOnTabletop(WoodCraftPiece piece, FPSInteractionController player = null)
        {
            if (piece == null) return;
            DetachPieceFromPlayer(piece, player);
            PruneFreePieces();

            Transform anchor = tabletopAnchor != null ? tabletopAnchor : transform;
            Vector3 worldTarget = anchor.position;

            // Si le joueur vise un point precis du plateau, pose exactement la !
            if (player != null && player.playerCamera != null)
            {
                Ray ray = new Ray(player.playerCamera.transform.position, player.playerCamera.transform.forward);
                if (Physics.Raycast(ray, out RaycastHit hit, 3.6f, ~0, QueryTriggerInteraction.Ignore) &&
                    hit.collider.transform.IsChildOf(transform))
                {
                    worldTarget = new Vector3(hit.point.x, anchor.position.y, hit.point.z);
                }
                else
                {
                    float offsetX = ((_freeTablePieces.Count % 4) - 1.5f) * 0.42f;
                    float offsetZ = (_freeTablePieces.Count / 4) * 0.34f - 0.14f;
                    worldTarget = anchor.TransformPoint(new Vector3(offsetX, 0f, offsetZ));
                }
            }

            float halfH = 0.04f;
            BoxCollider bc = piece.GetComponent<BoxCollider>();
            if (bc != null) halfH = Mathf.Max(0.015f, bc.size.y * piece.transform.lossyScale.y * 0.5f);

            piece.transform.SetParent(null, true);
            Quaternion rot = player != null ? Quaternion.Euler(0f, player.transform.eulerAngles.y, 0f) : transform.rotation;
            piece.transform.SetPositionAndRotation(worldTarget + Vector3.up * (halfH + 0.004f), rot);

            if (piece.Rb != null)
            {
                piece.Rb.isKinematic = false;
                piece.Rb.useGravity = true;
                piece.Rb.linearVelocity = Vector3.zero;
                piece.Rb.angularVelocity = Vector3.zero;
            }

            if (!_freeTablePieces.Contains(piece))
                _freeTablePieces.Add(piece);

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, piece.transform.position, 0.65f);
            RefreshLabel();
        }

        /// <summary>
        /// Finalise le meuble guide : consomme les pieces aimantees, solidifie le vrai meuble 3D
        /// saisissable en main (E) et rafraichit le fantome.
        /// </summary>
        public FinishedFurniture FinalizeGuidedFurniture()
        {
            if (!IsGhostActive || ActiveBlueprint == null || !CanAssembleGuidedNow()) return null;

            FurnitureBlueprintDef def = ActiveBlueprint;
            GameObject prefab = (def.Index >= 0 && def.Index < furniturePrefabs.Length) ? furniturePrefabs[def.Index] : null;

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
                        speciesCount[wd.species] = speciesCount.TryGetValue(wd.species, out int c) ? c + 1 : 1;
                    woodCount++;
                }
            }
            avgMult = woodCount > 0 ? avgMult / woodCount : 1.0f;

            int bestCount = 0;
            foreach (var kvp in speciesCount)
            {
                if (kvp.Value > bestCount) { bestCount = kvp.Value; dominantSpecies = kvp.Key; }
            }

            for (int i = 0; i < _depositedPieces.Count; i++)
                if (_depositedPieces[i] != null) Destroy(_depositedPieces[i].gameObject);
            _depositedPieces.Clear();
            for (int i = 0; i < _slotFilled.Count; i++) _slotFilled[i] = false;

            // Pose le meuble solide fini directement sur le plateau de la table (saisissable avec E!)
            Vector3 spawnPos = outputSpawnPoint != null
                ? outputSpawnPoint.position
                : (tabletopAnchor != null ? tabletopAnchor.position + Vector3.up * 0.04f : transform.position + Vector3.up * 0.94f);
            Quaternion spawnRot = Quaternion.Euler(0f, transform.eulerAngles.y, 0f);

            GameObject go = prefab != null
                ? Instantiate(prefab, spawnPos, spawnRot)
                : GameObject.CreatePrimitive(PrimitiveType.Cube);

            if (prefab == null)
            {
                go.transform.SetPositionAndRotation(spawnPos + Vector3.up * 0.35f, spawnRot);
                go.transform.localScale = new Vector3(0.6f, 0.6f, 0.6f);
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

            // Reinitialise les couleurs des emplacements du fantome
            for (int i = 0; i < _slotGhostMarkers.Count; i++)
                if (_slotGhostMarkers[i] != null && _slotPendingMat != null)
                    _slotGhostMarkers[i].GetComponent<Renderer>().sharedMaterial = _slotPendingMat;

            BlueprintGuidanceSystem.Instance?.RefreshNow();
            RefreshLabel();
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, spawnPos, 0.92f);
            QuestProgressTracker.Instance?.NotifyStoolAssembled();
            return ff;
        }

        /// <summary>
        /// Mode Libre Total : assemble les pieces decoupees/sculptees posees sur le plateau
        /// en un vrai meuble artisanal personnalise saisissable, vendable et placable dans les maisons!
        /// </summary>
        public FinishedFurniture AssembleFreeCustomFurniture()
        {
            PruneFreePieces();
            if (_freeTablePieces.Count < 2) return null;

            Vector3 center = Vector3.zero;
            WoodSpecies dominantSpecies = WoodSpecies.Pin;
            float avgMult = 0f;
            int validCount = 0;

            for (int i = 0; i < _freeTablePieces.Count; i++)
            {
                WoodCraftPiece p = _freeTablePieces[i];
                if (p == null) continue;
                center += p.transform.position;
                WoodData wd = p.Data != null ? p.Data : p.GetComponent<WoodData>();
                if (wd != null)
                {
                    avgMult += wd.ComputeTotalMultiplier();
                    if (wd.species != WoodSpecies.Verre) dominantSpecies = wd.species;
                }
                else avgMult += 1.0f;
                validCount++;
            }
            if (validCount < 2) return null;
            center /= validCount;
            avgMult /= validCount;

            GameObject customRoot = new GameObject($"Creation_Libre_{WoodData.GetDisplayName(dominantSpecies)}");
            customRoot.transform.position = center;
            customRoot.transform.rotation = Quaternion.identity;

            Bounds combined = new Bounds(center, Vector3.zero);
            bool hasBounds = false;

            for (int i = 0; i < _freeTablePieces.Count; i++)
            {
                WoodCraftPiece p = _freeTablePieces[i];
                if (p == null) continue;

                Renderer r = p.GetComponentInChildren<Renderer>();
                if (r != null)
                {
                    if (!hasBounds) { combined = r.bounds; hasBounds = true; }
                    else combined.Encapsulate(r.bounds);
                }

                // Supprime le Rigidbody et les scripts individuels pour fusionner solidement dans la creation libre
                Rigidbody childRb = p.GetComponent<Rigidbody>();
                if (childRb != null) Destroy(childRb);
                foreach (var c in p.GetComponentsInChildren<Collider>(true)) Destroy(c);
                Destroy(p);
                p.transform.SetParent(customRoot.transform, true);
            }
            _freeTablePieces.Clear();

            BoxCollider rootCol = customRoot.AddComponent<BoxCollider>();
            rootCol.center = customRoot.transform.InverseTransformPoint(combined.center);
            rootCol.size = new Vector3(
                Mathf.Max(0.18f, combined.size.x),
                Mathf.Max(0.14f, combined.size.y),
                Mathf.Max(0.18f, combined.size.z));

            Rigidbody rootRb = customRoot.AddComponent<Rigidbody>();
            rootRb.mass = Mathf.Clamp(validCount * 2.2f, 3.5f, 18f);

            FinishedFurniture ff = customRoot.AddComponent<FinishedFurniture>();
            ff.furnitureCatalogId = "Custom_FreeBuild";
            ff.furnitureName = $"Creation Libre ({WoodData.GetDisplayName(dominantSpecies)}, {validCount} pcs)";
            ff.saleValue = Mathf.RoundToInt((85f + validCount * 45f) * avgMult / 5f) * 5;
            ff.qualityMultiplier = avgMult;
            ff.finishState = WoodState.Usine;

            if (customRoot.GetComponent<DiegeticHighlight>() == null)
                customRoot.AddComponent<DiegeticHighlight>();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, center, 0.9f);
            QuestProgressTracker.Instance?.NotifyStoolAssembled();
            RefreshLabel();
            return ff;
        }

        private int FindMatchingOpenSlot(WoodCraftPiece piece)
        {
            if (ActiveBlueprint == null) return -1;
            // 1. Correspondance exacte par categorie
            for (int i = 0; i < ActiveBlueprint.Parts.Length; i++)
            {
                if (_slotFilled[i]) continue;
                if (piece.MatchesCategory(ActiveBlueprint.Parts[i].Category))
                    return i;
            }
            // 2. Fallback souple : si le joueur a decoupe manuellement un morceau de bois, accepte sur un slot bois ouvert
            if (piece.Data == null || piece.Data.species != WoodSpecies.Verre)
            {
                for (int i = 0; i < ActiveBlueprint.Parts.Length; i++)
                {
                    if (_slotFilled[i]) continue;
                    if (ActiveBlueprint.Parts[i].Category != CraftPartCategory.PlaqueDeVerre)
                        return i;
                }
            }
            return -1;
        }

        private void ReturnDepositedPiecesToTable()
        {
            Transform anchor = tabletopAnchor != null ? tabletopAnchor : transform;
            for (int i = 0; i < _depositedPieces.Count; i++)
            {
                WoodCraftPiece p = _depositedPieces[i];
                if (p == null) continue;
                p.transform.SetParent(null, true);
                p.transform.position = anchor.TransformPoint(new Vector3((i - 1.5f) * 0.35f, 0.08f, -0.35f));
                if (p.Rb != null)
                {
                    p.Rb.isKinematic = false;
                    p.Rb.useGravity = true;
                }
                if (!_freeTablePieces.Contains(p))
                    _freeTablePieces.Add(p);
            }
            _depositedPieces.Clear();
        }

        private void ClearGhostVisualsOnly()
        {
            if (_ghostSilhouetteRoot != null) Destroy(_ghostSilhouetteRoot);
            _ghostSilhouetteRoot = null;
            for (int i = 0; i < _slotGhostMarkers.Count; i++)
                if (_slotGhostMarkers[i] != null) Destroy(_slotGhostMarkers[i]);
            _slotGhostMarkers.Clear();
        }

        private void DetachPieceFromPlayer(WoodCraftPiece piece, FPSInteractionController player)
        {
            if (player != null)
            {
                FPSHandGripController grip = player.GetComponent<FPSHandGripController>();
                if (grip != null) grip.DetachForPlacement(piece.gameObject);
                player.ClearHeldReferenceOnly(piece.gameObject);
            }
        }

        private void PruneFreePieces()
        {
            Transform anchor = tabletopAnchor != null ? tabletopAnchor : transform;
            for (int i = _freeTablePieces.Count - 1; i >= 0; i--)
            {
                WoodCraftPiece p = _freeTablePieces[i];
                if (p == null || p.IsSnapped)
                {
                    _freeTablePieces.RemoveAt(i);
                    continue;
                }
                Vector3 local = anchor.InverseTransformPoint(p.transform.position);
                if (Mathf.Abs(local.x) > 1.45f || Mathf.Abs(local.z) > 0.85f || local.y < -0.25f || local.y > 0.90f)
                    _freeTablePieces.RemoveAt(i);
            }
        }

        private void RefreshLabel()
        {
            if (tableStatusLabel == null) return;
            if (IsGhostActive && ActiveBlueprint != null)
            {
                string st = CanAssembleGuidedNow()
                    ? "PRET — APPUYEZ [E] POUR FINALISER"
                    : $"PIECES AIMANTEES : {DepositedCount}/{RequiredCount}";
                tableStatusLabel.text = $"TABLE DE MONTAGE (PLAN ACTIF)\n{ActiveBlueprint.DisplayName}\n{st}";
            }
            else
            {
                int fc = FreePlacedPieceCount;
                tableStatusLabel.text = fc >= 2
                    ? $"TABLE DE MONTAGE (MODE LIBRE)\n{fc} PIECES POSEES — [E] ASSEMBLER"
                    : "TABLE DE MONTAGE & ETABLI\nMODE LIBRE (AUCUN PLAN SUR PUPITRE)";
            }
        }
    }
}

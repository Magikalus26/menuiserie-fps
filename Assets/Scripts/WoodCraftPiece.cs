using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    public enum WoodPieceType
    {
        PlancheBrute = 0,
        DemiPlanche = 1,
        PoutreBrute = 2,
        DemiPoutre = 3,
        BoisMassifBrut = 4,
        PoutreCarree = 5,
        PlancheLongue = 6,
        PanneauLarge = 7,
        PiedTourneRond = 8,
        Tasseau = 9,
        Traverse = 10,
        Tablette = 11,
        BarreauTourne = 12,
        PlaqueContreplaque = 13,
        PlaqueVerre = 14,
        PlateauMoule = 15
    }

    /// <summary>
    /// Categorie fonctionnelle de piece pour le guidage par plan et l'assemblage des 10 meubles.
    /// Permet une compatibilite fluide de toutes les essences et formats sans blocage inutile.
    /// </summary>
    public enum CraftPartCategory
    {
        PlancheOuPanneau = 0, // PlancheBrute, PlancheLongue, DemiPlanche, PanneauLarge, PlaqueContreplaque, PlateauMoule, Tablette
        PoutreOuPied = 1,     // PoutreBrute, PoutreCarree, DemiPoutre, Tasseau, PiedTourneRond, BarreauTourne
        TraverseOuLatte = 2,  // Traverse, Tasseau, DemiPlanche, PlancheLongue, DemiPoutre
        PieceTournee = 3,     // PiedTourneRond, BarreauTourne (ou Poutre/Tasseau accepte en mode libre)
        PanneauLargeOuCP = 4, // PanneauLarge, PlaqueContreplaque, Tablette, PlancheLongue, PlateauMoule
        PlaqueDeVerre = 5,    // PlaqueVerre (ou WoodSpecies.Verre)
        BoisMassif = 6        // BoisMassifBrut
    }

    /// <summary>
    /// Piece de bois ou panneau manipulable physiquement (saisie, coupe multi-etapes, rabotage,
    /// tournage, CNC, percage, poncage, collage et assemblage sur etabli).
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class WoodCraftPiece : MonoBehaviour
    {
        public static readonly List<WoodCraftPiece> ActivePieces = new List<WoodCraftPiece>();

        public WoodPieceType pieceType = WoodPieceType.PlancheBrute;
        public string shapedProfileTag = "";
        public bool isCraftedPiece;
        public bool isWoodScrap;
        public string piecePartId = "";
        public bool isHeld;
        public StoolAssembly CurrentAssembly { get; set; }
        public WoodStorageRack CurrentRack { get; set; }
        public int AssignedSlotIndex { get; set; } = -1;
        public bool IsSnapped => CurrentAssembly != null;

        public Rigidbody Rb { get; private set; }
        public WoodData Data { get; private set; }

        [Header("Parametres d'aimantation")]
        [SerializeField] private float snapSearchRadius = 0.55f;

        private bool _blueprintHighlighted;
        private MaterialPropertyBlock _haloMpb;
        private static readonly int EmissionColorId = Shader.PropertyToID("_EmissionColor");

        private void Awake()
        {
            Rb = GetComponent<Rigidbody>();
            Data = GetComponent<WoodData>();
            if (Data == null) Data = gameObject.AddComponent<WoodData>();
            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
            if (pieceType == WoodPieceType.PlaqueVerre || Data.species == WoodSpecies.Verre)
            {
                // Le verre trempe est deja pret a etre pose dans son cadre
                isCraftedPiece = true;
            }
            else
            {
                if (GetComponent<RealWoodCarvingMesh>() == null)
                    gameObject.AddComponent<RealWoodCarvingMesh>();
                if (GetComponent<WoodCarvingGuideOverlay>() == null)
                    gameObject.AddComponent<WoodCarvingGuideOverlay>();
            }
        }

        /// <summary>
        /// Marque ce morceau de bois comme reellement decoupe/faconne pour l'etape active du plan
        /// (obligatoire avant de pouvoir le poser sur le fantome de la Table de Montage!).
        /// </summary>
        public void MarkAsCraftedForCurrentStep()
        {
            isCraftedPiece = true;
            ProgressiveFurnitureBuilder prog = ProgressiveFurnitureBuilder.Instance;
            if (prog != null && prog.IsGuidedActive && prog.CurrentStepIndex >= 0)
            {
                piecePartId = prog.GetExpectedPartIdForCurrentStep();
            }
            else if (string.IsNullOrEmpty(piecePartId))
            {
                piecePartId = "free_crafted";
            }
        }

        private void OnEnable()
        {
            if (!ActivePieces.Contains(this))
                ActivePieces.Add(this);
        }

        private void OnDisable()
        {
            ActivePieces.Remove(this);
        }

        public bool MatchesCategory(CraftPartCategory cat)
        {
            if (Data != null && Data.species == WoodSpecies.Verre)
                return cat == CraftPartCategory.PlaqueDeVerre;

            switch (cat)
            {
                case CraftPartCategory.PlaqueDeVerre:
                    return pieceType == WoodPieceType.PlaqueVerre
                        || (Data != null && Data.species == WoodSpecies.Verre);

                case CraftPartCategory.PieceTournee:
                    return pieceType == WoodPieceType.PiedTourneRond
                        || pieceType == WoodPieceType.BarreauTourne
                        || (Data != null && Data.isTurned);

                case CraftPartCategory.PanneauLargeOuCP:
                    return pieceType == WoodPieceType.PanneauLarge
                        || pieceType == WoodPieceType.PlaqueContreplaque
                        || pieceType == WoodPieceType.PlateauMoule
                        || pieceType == WoodPieceType.Tablette
                        || pieceType == WoodPieceType.PlancheLongue
                        || pieceType == WoodPieceType.PlancheBrute
                        || pieceType == WoodPieceType.DemiPlanche;

                case CraftPartCategory.PlancheOuPanneau:
                    return pieceType == WoodPieceType.PlancheBrute
                        || pieceType == WoodPieceType.PlancheLongue
                        || pieceType == WoodPieceType.DemiPlanche
                        || pieceType == WoodPieceType.PanneauLarge
                        || pieceType == WoodPieceType.PlaqueContreplaque
                        || pieceType == WoodPieceType.PlateauMoule
                        || pieceType == WoodPieceType.Tablette
                        || pieceType == WoodPieceType.BoisMassifBrut;

                case CraftPartCategory.PoutreOuPied:
                    return pieceType == WoodPieceType.PoutreBrute
                        || pieceType == WoodPieceType.PoutreCarree
                        || pieceType == WoodPieceType.DemiPoutre
                        || pieceType == WoodPieceType.Tasseau
                        || pieceType == WoodPieceType.PiedTourneRond
                        || pieceType == WoodPieceType.BarreauTourne
                        || pieceType == WoodPieceType.Traverse;

                case CraftPartCategory.TraverseOuLatte:
                    return pieceType == WoodPieceType.Traverse
                        || pieceType == WoodPieceType.Tasseau
                        || pieceType == WoodPieceType.DemiPlanche
                        || pieceType == WoodPieceType.PlancheLongue
                        || pieceType == WoodPieceType.DemiPoutre
                        || pieceType == WoodPieceType.Tablette;

                case CraftPartCategory.BoisMassif:
                    return pieceType == WoodPieceType.BoisMassifBrut;

                default:
                    return true;
            }
        }

        public string GetDisplayLabel()
        {
            string typeName;
            switch (pieceType)
            {
                case WoodPieceType.PlancheBrute: typeName = "Planche"; break;
                case WoodPieceType.DemiPlanche: typeName = "Demi-Planche"; break;
                case WoodPieceType.PoutreBrute: typeName = "Poutre"; break;
                case WoodPieceType.DemiPoutre: typeName = "Demi-Poutre"; break;
                case WoodPieceType.BoisMassifBrut: typeName = "Bois Massif Brut"; break;
                case WoodPieceType.PoutreCarree: typeName = "Poutre Carree"; break;
                case WoodPieceType.PlancheLongue: typeName = "Planche Longue"; break;
                case WoodPieceType.PanneauLarge: typeName = "Panneau Large"; break;
                case WoodPieceType.PiedTourneRond: typeName = "Pied Tourne"; break;
                case WoodPieceType.Tasseau: typeName = "Tasseau"; break;
                case WoodPieceType.Traverse: typeName = string.IsNullOrEmpty(shapedProfileTag) ? "Traverse" : shapedProfileTag; break;
                case WoodPieceType.Tablette: typeName = "Tablette"; break;
                case WoodPieceType.BarreauTourne: typeName = "Barreau Tourne"; break;
                case WoodPieceType.PlaqueContreplaque: typeName = "Contreplaque"; break;
                case WoodPieceType.PlaqueVerre: typeName = "Plaque Verre"; break;
                case WoodPieceType.PlateauMoule: typeName = "Plateau Moule"; break;
                default: typeName = pieceType.ToString(); break;
            }
            string sp = Data != null ? WoodData.GetDisplayName(Data.species) : "Pin";
            return $"{typeName} ({sp})";
        }

        /// <summary>
        /// Applique ou retire une surbrillance douce GPU-instanced (zero surcout mobile iPhone 16e)
        /// utilisee par BlueprintGuidanceSystem pour indiquer les materiaux requis du plan actif.
        /// </summary>
        public void SetBlueprintGlow(bool active, Color glowColor)
        {
            if (_blueprintHighlighted == active && !active) return;
            _blueprintHighlighted = active;

            if (_haloMpb == null) _haloMpb = new MaterialPropertyBlock();
            MeshRenderer[] renderers = GetComponentsInChildren<MeshRenderer>(false);
            Color em = active ? glowColor : Color.black;
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null) continue;
                mr.GetPropertyBlock(_haloMpb);
                _haloMpb.SetColor(EmissionColorId, em);
                mr.SetPropertyBlock(_haloMpb);
            }
        }

        public bool CanSnapAssemble()
        {
            return !IsSnapped && (
                pieceType == WoodPieceType.DemiPlanche
                || pieceType == WoodPieceType.DemiPoutre
                || pieceType == WoodPieceType.PanneauLarge
                || pieceType == WoodPieceType.PiedTourneRond
                || pieceType == WoodPieceType.PlancheLongue
                || pieceType == WoodPieceType.PoutreCarree);
        }

        public bool TryFindSnapTarget(
            Vector3 probePos,
            out Vector3 snapPos,
            out Quaternion snapRot,
            out StoolAssembly targetAssembly,
            out WoodCraftPiece anchorPiece,
            out FurnitureRecipeType resolvedRecipe,
            out int targetSlot)
        {
            snapPos = probePos;
            snapRot = transform.rotation;
            targetAssembly = null;
            anchorPiece = null;
            resolvedRecipe = FurnitureRecipeType.Tabouret;
            targetSlot = -1;

            if (!CanSnapAssemble()) return false;

            float bestDist = snapSearchRadius;

            for (int i = 0; i < StoolAssembly.ActiveAssemblies.Count; i++)
            {
                StoolAssembly assembly = StoolAssembly.ActiveAssemblies[i];
                if (assembly == null || assembly.IsCompleted) continue;

                if (assembly.TryFindBestOpenSlot(this, probePos, bestDist, out int slotIdx, out Vector3 sPos, out Quaternion sRot, out float dist))
                {
                    bestDist = dist;
                    targetAssembly = assembly;
                    anchorPiece = null;
                    resolvedRecipe = assembly.RecipeType;
                    targetSlot = slotIdx;
                    snapPos = sPos;
                    snapRot = sRot;
                }
            }

            if (targetAssembly != null) return true;

            for (int i = 0; i < ActivePieces.Count; i++)
            {
                WoodCraftPiece other = ActivePieces[i];
                if (other == null || other == this || other.isHeld || other.IsSnapped) continue;

                if (!StoolAssembly.TryResolveRecipeFromPair(other, this, out FurnitureRecipeType recipe, out int candidateSlot))
                    continue;

                float d = Vector3.Distance(probePos, other.transform.position);
                if (d < bestDist)
                {
                    bestDist = d;
                    anchorPiece = other;
                    resolvedRecipe = recipe;
                    targetSlot = candidateSlot;
                    StoolAssembly.ComputeSlotTransformFromAnchor(
                        recipe, other.transform.position, other.transform.rotation, targetSlot,
                        out snapPos, out snapRot);
                }
            }

            return anchorPiece != null;
        }

        private GameObject _snapPreviewGhost;

        public void UpdateSnapPreview()
        {
            if (!CanSnapAssemble())
            {
                HideSnapPreview();
                return;
            }
            if (TryFindSnapTarget(transform.position, out Vector3 snapPos, out Quaternion snapRot, out _, out _, out _, out _))
            {
                if (_snapPreviewGhost == null)
                {
                    _snapPreviewGhost = GameObject.CreatePrimitive(PrimitiveType.Cube);
                    _snapPreviewGhost.name = "WoodSnapPreviewGhost";
                    Destroy(_snapPreviewGhost.GetComponent<Collider>());
                    Shader s = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
                    if (s != null)
                    {
                        Material m = new Material(s) { enableInstancing = true };
                        m.SetColor("_BaseColor", new Color(0.22f, 0.96f, 0.50f, 0.45f));
                        _snapPreviewGhost.GetComponent<Renderer>().sharedMaterial = m;
                    }
                    BoxCollider bc = GetComponent<BoxCollider>();
                    _snapPreviewGhost.transform.localScale = bc != null ? bc.size : new Vector3(0.4f, 0.05f, 0.15f);
                }
                _snapPreviewGhost.SetActive(true);
                _snapPreviewGhost.transform.SetPositionAndRotation(snapPos, snapRot);
            }
            else
            {
                HideSnapPreview();
            }
        }

        public void HideSnapPreview()
        {
            if (_snapPreviewGhost != null)
                _snapPreviewGhost.SetActive(false);
        }

        public bool TryCommitSnap(GameObject screwPrefab)
        {
            HideSnapPreview();
            return TryCommitSnap(transform.position, screwPrefab);
        }

        public bool TryCommitSnap(Vector3 probePos, GameObject screwPrefab)
        {
            if (!TryFindSnapTarget(
                probePos, out _, out _,
                out StoolAssembly existingAssembly,
                out WoodCraftPiece anchorPiece,
                out FurnitureRecipeType recipe,
                out int slotIdx))
            {
                return false;
            }

            if (existingAssembly != null)
            {
                return existingAssembly.AttachPiece(this, slotIdx);
            }

            if (anchorPiece != null)
            {
                StoolAssembly newAssembly = StoolAssembly.CreateFromAnchor(anchorPiece, recipe, screwPrefab);
                return newAssembly.AttachPiece(this, slotIdx);
            }

            return false;
        }
    }
}

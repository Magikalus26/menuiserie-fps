using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    public enum WoodSpecies
    {
        Pin = 0,     // x1.0
        Hetre = 1,   // x1.3
        Chene = 2,   // x1.6
        Erable = 3,  // x2.0
        Noyer = 4    // x2.5
    }

    public enum WoodState
    {
        Brut = 0,
        Rabote = 1,
        Usine = 2,
        Ponce = 3,
        Verni = 4
    }

    public enum CNCMotif
    {
        Rainure = 0,
        Mortaise = 1,
        DecoupeCourbe = 2
    }

    /// <summary>
    /// Porte l'essence (Pin, Hetre, Chene, Erable, Noyer) et l'etat progressif d'une piece de bois
    /// (Brut -> Rabote -> Usine/Tourne -> Ponce -> Verni). Applique automatiquement le materiau GPU-instanced
    /// correspondant et calcule les multiplicateurs de valeur marchande.
    /// </summary>
    public class WoodData : MonoBehaviour
    {
        [Header("Essence & Etat")]
        public WoodSpecies species = WoodSpecies.Pin;
        public WoodState state = WoodState.Brut;

        [Header("Transformations effectuees")]
        public bool isPlaned;
        public bool isCncMachined;
        public CNCMotif appliedMotif = CNCMotif.Rainure;
        public bool isTurned;
        public bool isSanded;
        public bool isDrilled;
        public bool isMarkedForCut;
        public bool hasPrecisionCut;
        public bool hasGlueApplied;
        public bool isGluedAndClamped;

        [Header("Cotes personnalisees (Mode Taille Libre Sur-Mesure)")]
        public bool isCustomSized;
        public float customThicknessCm = 3f;
        public float customLengthM = 0.60f;
        public float customCutAngleDeg = 0f;

        [Header("Palette partagee des 5 essences (assignation automatique)")]
        public Material matPin;
        public Material matHetre;
        public Material matChene;
        public Material matErable;
        public Material matNoyer;

        private static readonly Dictionary<WoodSpecies, Material> SharedSpeciesMaterials = new Dictionary<WoodSpecies, Material>();
        private static readonly int SmoothnessId = Shader.PropertyToID("_Smoothness");
        private static readonly int BaseColorId = Shader.PropertyToID("_BaseColor");

        /// <summary>
        /// Bois durs (Chene, Hetre, Erable, Noyer) : necessitent un pre-percage (avant-trou)
        /// a la Perceuse ou Perceuse_Colonne avant vissage pour eviter de fendre le bois.
        /// Le Pin (bois tendre) peut etre visse directement.
        /// </summary>
        public static bool IsHardwood(WoodSpecies sp) => sp != WoodSpecies.Pin;
        public bool IsHardwoodPiece => IsHardwood(species);

        /// <summary>
        /// Les bois massifs durs (Chene, Erable, Noyer) requierent un percage a la perceuse a colonne
        /// avant l'assemblage massif (Commode / Etagere Massive).
        /// </summary>
        public bool RequiresDrillPress =>
            species == WoodSpecies.Chene || species == WoodSpecies.Erable || species == WoodSpecies.Noyer;

        private void Awake()
        {
            RegisterSerializedPalette();
            ApplySpeciesMaterial();
        }

        public static void RegisterSpeciesMaterial(WoodSpecies sp, Material mat)
        {
            if (mat == null) return;
            mat.enableInstancing = true;
            SharedSpeciesMaterials[sp] = mat;
        }

        public void RegisterSerializedPalette()
        {
            if (matPin != null) RegisterSpeciesMaterial(WoodSpecies.Pin, matPin);
            if (matHetre != null) RegisterSpeciesMaterial(WoodSpecies.Hetre, matHetre);
            if (matChene != null) RegisterSpeciesMaterial(WoodSpecies.Chene, matChene);
            if (matErable != null) RegisterSpeciesMaterial(WoodSpecies.Erable, matErable);
            if (matNoyer != null) RegisterSpeciesMaterial(WoodSpecies.Noyer, matNoyer);
        }

        public static Material GetMaterialForSpecies(WoodSpecies sp)
        {
            if (SharedSpeciesMaterials.TryGetValue(sp, out Material mat) && mat != null)
                return mat;

            // Fallback procedural GPU-instanced si appele avant l'enregistrement
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            mat = new Material(lit)
            {
                name = $"Mat_Bois_{sp}",
                enableInstancing = true
            };
            mat.SetColor(BaseColorId, GetDefaultSpeciesColor(sp));
            mat.SetFloat(SmoothnessId, sp == WoodSpecies.Erable ? 0.56f : 0.42f);
            SharedSpeciesMaterials[sp] = mat;
            return mat;
        }

        public static float GetSpeciesPriceMultiplier(WoodSpecies sp)
        {
            switch (sp)
            {
                case WoodSpecies.Pin: return 1.0f;
                case WoodSpecies.Hetre: return 1.3f;
                case WoodSpecies.Chene: return 1.6f;
                case WoodSpecies.Erable: return 2.0f;
                case WoodSpecies.Noyer: return 2.5f;
                default: return 1.0f;
            }
        }

        public static float GetStatePriceMultiplier(WoodState st)
        {
            switch (st)
            {
                case WoodState.Brut: return 1.00f;
                case WoodState.Rabote: return 1.15f;
                case WoodState.Usine: return 1.30f;
                case WoodState.Ponce: return 1.50f;
                case WoodState.Verni: return 1.75f;
                default: return 1.00f;
            }
        }

        public float ComputeTotalMultiplier()
        {
            float mult = GetSpeciesPriceMultiplier(species) * GetStatePriceMultiplier(state);
            if (isCncMachined) mult *= 1.15f;
            if (isDrilled) mult *= 1.08f;
            if (hasPrecisionCut) mult *= 1.10f;
            if (isGluedAndClamped) mult *= 1.12f;
            if (isCustomSized) mult *= 1.08f;
            return mult;
        }

        public void SetSpecies(WoodSpecies newSpecies)
        {
            species = newSpecies;
            ApplySpeciesMaterial();
        }

        public void AdvanceState(WoodState newState)
        {
            if ((int)newState > (int)state)
                state = newState;

            if (newState == WoodState.Rabote) isPlaned = true;
            else if (newState == WoodState.Ponce) isSanded = true;

            ApplySpeciesMaterial();
        }

        public void MarkCncMachined(CNCMotif motif)
        {
            isCncMachined = true;
            appliedMotif = motif;
            AdvanceState(WoodState.Usine);
        }

        public void MarkDrilled()
        {
            isDrilled = true;
            AddDrilledHoleMarkers();
        }

        public void CopyMetadataFrom(WoodData source)
        {
            if (source == null) return;
            species = source.species;
            state = source.state;
            isPlaned = source.isPlaned;
            isCncMachined = source.isCncMachined;
            appliedMotif = source.appliedMotif;
            isTurned = source.isTurned;
            isSanded = source.isSanded;
            isDrilled = source.isDrilled;
            isMarkedForCut = source.isMarkedForCut;
            hasPrecisionCut = source.hasPrecisionCut;
            hasGlueApplied = source.hasGlueApplied;
            isGluedAndClamped = source.isGluedAndClamped;
            isCustomSized = source.isCustomSized;
            customThicknessCm = source.customThicknessCm;
            customLengthM = source.customLengthM;
            customCutAngleDeg = source.customCutAngleDeg;
            matPin = source.matPin;
            matHetre = source.matHetre;
            matChene = source.matChene;
            matErable = source.matErable;
            matNoyer = source.matNoyer;
            ApplySpeciesMaterial();
        }

        public void ApplySpeciesMaterial()
        {
            Material woodMat = GetMaterialForSpecies(species);
            if (woodMat == null) return;

            MeshRenderer[] renderers = GetComponentsInChildren<MeshRenderer>(true);
            for (int i = 0; i < renderers.Length; i++)
            {
                MeshRenderer mr = renderers[i];
                if (mr == null) continue;
                if (mr.gameObject.name.StartsWith("MachinedDetail")
                    || mr.gameObject.name.StartsWith("DrillHoleMarker")
                    || mr.gameObject.name.StartsWith("CutLine_")
                    || mr.gameObject.name.StartsWith("GlueBead_"))
                    continue;

                Material[] mats = mr.sharedMaterials;
                if (mats == null || mats.Length == 0) continue;

                // Sur Bois_Massif_Brut (2 materiaux : coeur + ecorce), on remplace uniquement l'index 0 (coeur)
                mats[0] = woodMat;
                mr.sharedMaterials = mats;

                // Legere brillance supplementaire quand ponce ou verni (via MaterialPropertyBlock pour preserver GPU Instancing!)
                MaterialPropertyBlock mpb = new MaterialPropertyBlock();
                mr.GetPropertyBlock(mpb);
                float smooth = state == WoodState.Verni ? 0.78f : (state == WoodState.Ponce ? 0.62f : 0.40f);
                mpb.SetFloat(SmoothnessId, smooth);
                mr.SetPropertyBlock(mpb);
            }
        }

        private void AddDrilledHoleMarkers()
        {
            if (transform.Find("DrillHoleMarker_L") != null) return;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            Material holeMat = new Material(lit) { name = "Mat_DrillHole", enableInstancing = true };
            holeMat.SetColor(BaseColorId, new Color(0.10f, 0.06f, 0.04f, 1f));

            float[] xOffsets = { -0.45f, 0.45f };
            for (int i = 0; i < xOffsets.Length; i++)
            {
                GameObject marker = GameObject.CreatePrimitive(PrimitiveType.Cylinder);
                marker.name = i == 0 ? "DrillHoleMarker_L" : "DrillHoleMarker_R";
                Destroy(marker.GetComponent<Collider>());
                marker.transform.SetParent(transform, false);
                marker.transform.localPosition = new Vector3(xOffsets[i], 0.017f, 0f);
                marker.transform.localScale = new Vector3(0.018f, 0.002f, 0.018f);
                marker.GetComponent<Renderer>().sharedMaterial = holeMat;
            }
        }

        private static Color GetDefaultSpeciesColor(WoodSpecies sp)
        {
            switch (sp)
            {
                case WoodSpecies.Pin: return new Color(0.84f, 0.67f, 0.42f);
                case WoodSpecies.Hetre: return new Color(0.78f, 0.55f, 0.44f);
                case WoodSpecies.Chene: return new Color(0.60f, 0.40f, 0.17f);
                case WoodSpecies.Erable: return new Color(0.91f, 0.84f, 0.72f);
                case WoodSpecies.Noyer: return new Color(0.24f, 0.14f, 0.08f);
                default: return new Color(0.80f, 0.62f, 0.38f);
            }
        }
    }
}

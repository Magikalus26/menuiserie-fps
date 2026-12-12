using System;
using UnityEngine;

namespace MenuiserieFPS
{
    public struct FurniturePartRequirement
    {
        public CraftPartCategory Category;
        public string Label;
        public Vector3 GhostLocalPos;
        public Vector3 GhostLocalSize;
    }

    public class FurnitureBlueprintDef
    {
        public int Index;
        public string Id;
        public string DisplayName;
        public string PrefabName;
        public string DimensionsLabel;
        public int BasePriceEur;
        public string PrimaryMachine;        // "ScieTable", "TourABois", "Raboteuse", "FraiseuseCNC", "ScieRuban"
        public TableSawCutProfile RecommendedSawProfile;
        public CNCMotif RecommendedCncMotif;
        public LatheTurnProfile RecommendedLatheProfile;
        public string StepHint;
        public FurniturePartRequirement[] Parts;
    }

    /// <summary>
    /// Catalogue officiel des 10 meubles artisanaux fabricables a l'atelier (en Mode Guide par Plan ou Mode Libre),
    /// exposables en Boutique (6 podiums) et placables dans les 5 Maisons du village.
    /// </summary>
    public static class FurnitureCatalog
    {
        public static readonly FurnitureBlueprintDef[] All = new FurnitureBlueprintDef[]
        {
            // 1. Tabouret d'Atelier
            new FurnitureBlueprintDef
            {
                Index = 0,
                Id = "Meuble_01_Tabouret_Atelier",
                DisplayName = "01. Tabouret d'Atelier",
                PrefabName = "Meuble_01_Tabouret_Atelier",
                DimensionsLabel = "42 x 42 x 56 cm",
                BasePriceEur = 120,
                PrimaryMachine = "ScieTable",
                RecommendedSawProfile = TableSawCutProfile.Debit4Tasseaux,
                RecommendedCncMotif = CNCMotif.Mortaise,
                RecommendedLatheProfile = LatheTurnProfile.PiedTourne,
                StepHint = "1) Scie sur table (4x Tasseaux)\n2) Poser 1 Assise + 2 Pieds sur l'Etabli",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Assise (Planche)", GhostLocalPos = new Vector3(0f, 0.34f, 0f), GhostLocalSize = new Vector3(0.38f, 0.045f, 0.38f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pieds G (Tasseau/Poutre)", GhostLocalPos = new Vector3(-0.14f, 0.16f, 0f), GhostLocalSize = new Vector3(0.06f, 0.32f, 0.28f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pieds D (Tasseau/Poutre)", GhostLocalPos = new Vector3( 0.14f, 0.16f, 0f), GhostLocalSize = new Vector3(0.06f, 0.32f, 0.28f) },
                }
            },

            // 2. Chaise de Bistrot
            new FurnitureBlueprintDef
            {
                Index = 1,
                Id = "Meuble_02_Chaise_Bistrot",
                DisplayName = "02. Chaise de Bistrot",
                PrefabName = "Meuble_02_Chaise_Bistrot",
                DimensionsLabel = "46 x 48 x 88 cm",
                BasePriceEur = 195,
                PrimaryMachine = "TourABois",
                RecommendedSawProfile = TableSawCutProfile.Debit3Traverses,
                RecommendedCncMotif = CNCMotif.DecoupeCourbe,
                RecommendedLatheProfile = LatheTurnProfile.BarreauxChaiseX2,
                StepHint = "1) Tour a bois (Pieds / Barreaux)\n2) Poser 1 Assise + 2 Pieces Tournees sur l'Etabli",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Assise (Planche)", GhostLocalPos = new Vector3(0f, 0.28f, 0f), GhostLocalSize = new Vector3(0.40f, 0.04f, 0.40f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pieds Tournes", GhostLocalPos = new Vector3(0f, 0.14f, 0f), GhostLocalSize = new Vector3(0.36f, 0.26f, 0.36f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Dossier & Barreaux", GhostLocalPos = new Vector3(0f, 0.50f, 0.18f), GhostLocalSize = new Vector3(0.40f, 0.40f, 0.05f) },
                }
            },

            // 3. Table Basse Vitree
            new FurnitureBlueprintDef
            {
                Index = 2,
                Id = "Meuble_03_Table_Basse_Vitree",
                DisplayName = "03. Table Basse Vitree",
                PrefabName = "Meuble_03_Table_Basse_Vitree",
                DimensionsLabel = "112 x 64 x 46 cm",
                BasePriceEur = 310,
                PrimaryMachine = "FraiseuseCNC",
                RecommendedSawProfile = TableSawCutProfile.Debit4Tasseaux,
                RecommendedCncMotif = CNCMotif.Rainure,
                RecommendedLatheProfile = LatheTurnProfile.PiedTourne,
                StepHint = "1) CNC (Rainure Vitre) + 1 Plaque de Verre\n2) Poser Cadre Bois + Verre + Pieds sur l'Etabli",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Cadre & Tablette (Bois)", GhostLocalPos = new Vector3(0f, 0.14f, 0f), GhostLocalSize = new Vector3(0.72f, 0.04f, 0.42f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pieds Biseautes", GhostLocalPos = new Vector3(0f, 0.20f, 0f), GhostLocalSize = new Vector3(0.68f, 0.34f, 0.38f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlaqueDeVerre,    Label = "Plateau Plaque de Verre", GhostLocalPos = new Vector3(0f, 0.37f, 0f), GhostLocalSize = new Vector3(0.66f, 0.025f, 0.38f) },
                }
            },

            // 4. Table a Manger 6 Places
            new FurnitureBlueprintDef
            {
                Index = 3,
                Id = "Meuble_04_Table_Manger_6Places",
                DisplayName = "04. Table a Manger 6 Places",
                PrefabName = "Meuble_04_Table_Manger_6Places",
                DimensionsLabel = "185 x 96 x 77 cm",
                BasePriceEur = 480,
                PrimaryMachine = "Raboteuse",
                RecommendedSawProfile = TableSawCutProfile.DelignageLongueur,
                RecommendedCncMotif = CNCMotif.PlateauMoule,
                RecommendedLatheProfile = LatheTurnProfile.PiedTourne,
                StepHint = "1) Degauchisseuse-Raboteuse (Planches lisses)\n2) Poser 2 Planches Plateau + 2 Poutres Pieds",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Plateau Planches 1", GhostLocalPos = new Vector3(0f, 0.42f, -0.14f), GhostLocalSize = new Vector3(0.92f, 0.045f, 0.26f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Plateau Planches 2", GhostLocalPos = new Vector3(0f, 0.42f,  0.14f), GhostLocalSize = new Vector3(0.92f, 0.045f, 0.26f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pieds Massifs G", GhostLocalPos = new Vector3(-0.40f, 0.20f, 0f), GhostLocalSize = new Vector3(0.08f, 0.40f, 0.44f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pieds Massifs D", GhostLocalPos = new Vector3( 0.40f, 0.20f, 0f), GhostLocalSize = new Vector3(0.08f, 0.40f, 0.44f) },
                }
            },

            // 5. Bibliotheque 5 Etageres
            new FurnitureBlueprintDef
            {
                Index = 4,
                Id = "Meuble_05_Bibliotheque_5Etageres",
                DisplayName = "05. Bibliotheque 5 Etageres",
                PrefabName = "Meuble_05_Bibliotheque_5Etageres",
                DimensionsLabel = "98 x 36 x 188 cm",
                BasePriceEur = 440,
                PrimaryMachine = "ScieTable",
                RecommendedSawProfile = TableSawCutProfile.Debit2Tablettes,
                RecommendedCncMotif = CNCMotif.Rainure,
                RecommendedLatheProfile = LatheTurnProfile.PiedTourne,
                StepHint = "1) Scie sur table (2x Tablettes) + CNC Rainure\n2) Poser 2 Montants + 2 Tablettes sur l'Etabli",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Montants & Fond (Panneau)", GhostLocalPos = new Vector3(-0.28f, 0.45f, 0f), GhostLocalSize = new Vector3(0.05f, 0.88f, 0.26f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Montant Droit (Panneau)", GhostLocalPos = new Vector3( 0.28f, 0.45f, 0f), GhostLocalSize = new Vector3(0.05f, 0.88f, 0.26f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Etageres Basses (Tablettes)", GhostLocalPos = new Vector3(0f, 0.26f, 0f), GhostLocalSize = new Vector3(0.54f, 0.04f, 0.24f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Etageres Hautes (Tablettes)", GhostLocalPos = new Vector3(0f, 0.64f, 0f), GhostLocalSize = new Vector3(0.54f, 0.04f, 0.24f) },
                }
            },

            // 6. Commode 4 Tiroirs
            new FurnitureBlueprintDef
            {
                Index = 5,
                Id = "Meuble_06_Commode_4Tiroirs",
                DisplayName = "06. Commode 4 Tiroirs",
                PrefabName = "Meuble_06_Commode_4Tiroirs",
                DimensionsLabel = "96 x 48 x 94 cm",
                BasePriceEur = 540,
                PrimaryMachine = "FraiseuseCNC",
                RecommendedSawProfile = TableSawCutProfile.Debit3Traverses,
                RecommendedCncMotif = CNCMotif.Mortaise,
                RecommendedLatheProfile = LatheTurnProfile.PiedTourne,
                StepHint = "1) CNC (Tenon-Mortaise) + Scie (Traverses tiroirs)\n2) Poser 2 Caissons + 2 Facades Tiroirs",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Caisson & Plateau", GhostLocalPos = new Vector3(0f, 0.54f, 0f), GhostLocalSize = new Vector3(0.64f, 0.05f, 0.34f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Flancs & Fond", GhostLocalPos = new Vector3(0f, 0.26f, 0.06f), GhostLocalSize = new Vector3(0.60f, 0.50f, 0.24f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Tiroirs 1-2", GhostLocalPos = new Vector3(0f, 0.18f, -0.14f), GhostLocalSize = new Vector3(0.54f, 0.20f, 0.06f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Tiroirs 3-4", GhostLocalPos = new Vector3(0f, 0.40f, -0.14f), GhostLocalSize = new Vector3(0.54f, 0.20f, 0.06f) },
                }
            },

            // 7. Bureau d'Artisan
            new FurnitureBlueprintDef
            {
                Index = 6,
                Id = "Meuble_07_Bureau_Artisan",
                DisplayName = "07. Bureau d'Artisan",
                PrefabName = "Meuble_07_Bureau_Artisan",
                DimensionsLabel = "146 x 72 x 77 cm",
                BasePriceEur = 590,
                PrimaryMachine = "FraiseuseCNC",
                RecommendedSawProfile = TableSawCutProfile.Debit2Tablettes,
                RecommendedCncMotif = CNCMotif.PlateauMoule,
                RecommendedLatheProfile = LatheTurnProfile.PiedTourne,
                StepHint = "1) CNC (Plateau Moule) + Perceuse Colonne\n2) Poser Plateau + Caisson Tiroirs + Pieds",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Plateau Moule", GhostLocalPos = new Vector3(0f, 0.44f, 0f), GhostLocalSize = new Vector3(0.86f, 0.045f, 0.44f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Caisson 3 Tiroirs", GhostLocalPos = new Vector3(0.28f, 0.22f, 0f), GhostLocalSize = new Vector3(0.28f, 0.42f, 0.40f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pietement Gauche", GhostLocalPos = new Vector3(-0.38f, 0.22f, 0f), GhostLocalSize = new Vector3(0.08f, 0.42f, 0.40f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Voile de Fond", GhostLocalPos = new Vector3(-0.06f, 0.30f, 0.18f), GhostLocalSize = new Vector3(0.52f, 0.24f, 0.04f) },
                }
            },

            // 8. Banc de Jardin en Chene
            new FurnitureBlueprintDef
            {
                Index = 7,
                Id = "Meuble_08_Banc_Jardin_Chene",
                DisplayName = "08. Banc de Jardin Chene",
                PrefabName = "Meuble_08_Banc_Jardin_Chene",
                DimensionsLabel = "148 x 64 x 88 cm",
                BasePriceEur = 410,
                PrimaryMachine = "ScieRuban",
                RecommendedSawProfile = TableSawCutProfile.Debit3Traverses,
                RecommendedCncMotif = CNCMotif.DecoupeCourbe,
                RecommendedLatheProfile = LatheTurnProfile.PiedTourne,
                StepHint = "1) Scie a Ruban (2x Lattes Galbees) + Ponceuse\n2) Poser 2 Lattes Galbees + 2 Pietements",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte, Label = "Lattes Assise Galbees", GhostLocalPos = new Vector3(0f, 0.24f, -0.02f), GhostLocalSize = new Vector3(0.82f, 0.05f, 0.28f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte, Label = "Lattes Dossier Galbees", GhostLocalPos = new Vector3(0f, 0.44f, 0.14f), GhostLocalSize = new Vector3(0.82f, 0.26f, 0.05f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,    Label = "Accoudoir & Pieds G", GhostLocalPos = new Vector3(-0.38f, 0.26f, 0f), GhostLocalSize = new Vector3(0.07f, 0.46f, 0.36f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,    Label = "Accoudoir & Pieds D", GhostLocalPos = new Vector3( 0.38f, 0.26f, 0f), GhostLocalSize = new Vector3(0.07f, 0.46f, 0.36f) },
                }
            },

            // 9. Armoire 2 Portes Battantes
            new FurnitureBlueprintDef
            {
                Index = 8,
                Id = "Meuble_09_Armoire_2Portes",
                DisplayName = "09. Armoire 2 Portes",
                PrefabName = "Meuble_09_Armoire_2Portes",
                DimensionsLabel = "112 x 56 x 194 cm",
                BasePriceEur = 720,
                PrimaryMachine = "ScieTable",
                RecommendedSawProfile = TableSawCutProfile.Debit2Tablettes,
                RecommendedCncMotif = CNCMotif.Mortaise,
                RecommendedLatheProfile = LatheTurnProfile.PiedTourne,
                StepHint = "1) Scie (Tablettes) + CNC (Mortaise portes)\n2) Poser 3 Panneaux Caisson/Portes + 2 Montants",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Caisson & Fond", GhostLocalPos = new Vector3(0f, 0.46f, 0.10f), GhostLocalSize = new Vector3(0.58f, 0.90f, 0.18f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Porte Battante Gauche", GhostLocalPos = new Vector3(-0.15f, 0.46f, -0.12f), GhostLocalSize = new Vector3(0.28f, 0.84f, 0.04f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Porte Battante Droite", GhostLocalPos = new Vector3( 0.15f, 0.46f, -0.12f), GhostLocalSize = new Vector3(0.28f, 0.84f, 0.04f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Montants & Corniche", GhostLocalPos = new Vector3(0f, 0.92f, 0f), GhostLocalSize = new Vector3(0.62f, 0.06f, 0.32f) },
                }
            },

            // 10. Lit Double Massif
            new FurnitureBlueprintDef
            {
                Index = 9,
                Id = "Meuble_10_Lit_Double_Massif",
                DisplayName = "10. Lit Double Massif",
                PrefabName = "Meuble_10_Lit_Double_Massif",
                DimensionsLabel = "166 x 208 x 108 cm",
                BasePriceEur = 880,
                PrimaryMachine = "Raboteuse",
                RecommendedSawProfile = TableSawCutProfile.Debit3Traverses,
                RecommendedCncMotif = CNCMotif.DecoupeCourbe,
                RecommendedLatheProfile = LatheTurnProfile.ColonneDeco,
                StepHint = "1) Raboteuse + CNC (Tete de lit sculptee)\n2) Poser Tete de Lit + Sommier Lattes + 2 Poutres",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Tete de Lit Sculptee", GhostLocalPos = new Vector3(0f, 0.34f, 0.38f), GhostLocalSize = new Vector3(0.76f, 0.50f, 0.06f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Cadre & Pied de Lit", GhostLocalPos = new Vector3(0f, 0.16f, -0.36f), GhostLocalSize = new Vector3(0.76f, 0.24f, 0.06f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Sommier a Lattes", GhostLocalPos = new Vector3(0f, 0.16f, 0f), GhostLocalSize = new Vector3(0.72f, 0.05f, 0.72f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Poteaux & Traverses", GhostLocalPos = new Vector3(0f, 0.14f, 0f), GhostLocalSize = new Vector3(0.78f, 0.14f, 0.78f) },
                }
            }
        };

        public static FurnitureBlueprintDef GetByIndex(int index)
        {
            if (index < 0 || index >= All.Length) return All[0];
            return All[index];
        }

        public static FurnitureBlueprintDef GetById(string id)
        {
            if (string.IsNullOrEmpty(id)) return All[0];
            for (int i = 0; i < All.Length; i++)
                if (All[i].Id == id || All[i].PrefabName == id)
                    return All[i];
            return All[0];
        }

        public static string GetCategoryShortName(CraftPartCategory cat)
        {
            switch (cat)
            {
                case CraftPartCategory.PlancheOuPanneau: return "Planche / Panneau";
                case CraftPartCategory.PoutreOuPied:     return "Poutre / Pied / Tasseau";
                case CraftPartCategory.TraverseOuLatte:  return "Traverse / Latte";
                case CraftPartCategory.PieceTournee:     return "Pied / Barreau Tourne";
                case CraftPartCategory.PanneauLargeOuCP: return "Panneau / Contreplaque";
                case CraftPartCategory.PlaqueDeVerre:    return "Plaque de Verre";
                case CraftPartCategory.BoisMassif:       return "Bois Massif";
                default: return "Bois";
            }
        }
    }
}

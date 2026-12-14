using System;
using UnityEngine;

namespace MenuiserieFPS
{
    public struct FurniturePartRequirement
    {
        public CraftPartCategory Category;
        public string Label;
        public WoodSpecies RequiredSpecies;
        public string RecommendedMachine; // "ScieTable", "TourABois", "FraiseuseCNC", "Raboteuse", "ScieRuban", "Etabli"
        public string CutHint;
        public Vector3 GhostLocalPos;
        public Vector3 GhostLocalSize;
        public Vector3 TargetVoxelSize;   // Cotes exactes (X longueur, Y epaisseur, Z largeur) a tailler en micro-voxels
        public bool TurnedCylinder;       // True si piece tournee cylindrique autour de X
        public bool SingleMeshPart;       // True si l'etape correspond a 1 piece individuelle (ex. Pied Arriere Gauche)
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
    /// Catalogue officiel des 10 meubles artisanaux decoupes chacun en 4 a 6 etapes sequentielles
    /// logiques (essence exacte, machine recommandee, pointilles de taille et position sur l'etabli).
    /// </summary>
    public static class FurnitureCatalog
    {
        public static readonly FurnitureBlueprintDef[] All = new FurnitureBlueprintDef[]
        {
            // 1. Tabouret d'Atelier (4 etapes)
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
                StepHint = "4 etapes : Pieds Arriere -> Pieds Avant -> Traverses -> Assise",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pieds Arriere",      RequiredSpecies = WoodSpecies.Pin,   RecommendedMachine = "ScieTable",    CutHint = "Couper 2 pieds 52 cm (Scie Table)",  GhostLocalPos = new Vector3(0f, 0.22f,  0.14f), GhostLocalSize = new Vector3(0.32f, 0.44f, 0.06f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pieds Avant",        RequiredSpecies = WoodSpecies.Pin,   RecommendedMachine = "ScieTable",    CutHint = "Couper 2 pieds 52 cm (Scie Table)",  GhostLocalPos = new Vector3(0f, 0.22f, -0.14f), GhostLocalSize = new Vector3(0.32f, 0.44f, 0.06f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Traverses Renfort",  RequiredSpecies = WoodSpecies.Pin,   RecommendedMachine = "ScieTable",    CutHint = "Debiter traverses 34 cm",            GhostLocalPos = new Vector3(0f, 0.16f,  0.00f), GhostLocalSize = new Vector3(0.32f, 0.05f, 0.28f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Assise Epaisse",     RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "Raboteuse",    CutHint = "Raboter & poncer assise 42x42 cm",   GhostLocalPos = new Vector3(0f, 0.46f,  0.00f), GhostLocalSize = new Vector3(0.42f, 0.045f, 0.42f) },
                }
            },

            // 2. Chaise Simple (Blueprint_Chaise_Simple — 6 etapes multi-axes coherentes!)
            new FurnitureBlueprintDef
            {
                Index = 1,
                Id = "Blueprint_Chaise_Simple",
                DisplayName = "02. Chaise Simple (6 Et.)",
                PrefabName = "Meuble_02_Chaise_Bistrot",
                DimensionsLabel = "46 x 48 x 88 cm",
                BasePriceEur = 195,
                PrimaryMachine = "ScieTable",
                RecommendedSawProfile = TableSawCutProfile.Debit4Tasseaux,
                RecommendedCncMotif = CNCMotif.Mortaise,
                RecommendedLatheProfile = LatheTurnProfile.PiedTourne,
                StepHint = "6 etapes : Pied Arr. G -> Pied Arr. D -> Pied Av. G -> Pied Av. D -> Assise -> Dossier",
                Parts = new[]
                {
                    new FurniturePartRequirement
                    {
                        Category = CraftPartCategory.PoutreOuPied,
                        Label = "Pied Arriere Gauche",
                        RequiredSpecies = WoodSpecies.Hetre,
                        RecommendedMachine = "ScieTable",
                        CutHint = "Couper longueur (X) + affiner section (Y/Z)",
                        GhostLocalPos = new Vector3(-0.18f, 0.41f, 0.18f),
                        GhostLocalSize = new Vector3(0.055f, 0.82f, 0.055f),
                        TargetVoxelSize = new Vector3(0.56f, 0.055f, 0.06f),
                        SingleMeshPart = true
                    },
                    new FurniturePartRequirement
                    {
                        Category = CraftPartCategory.PoutreOuPied,
                        Label = "Pied Arriere Droit",
                        RequiredSpecies = WoodSpecies.Hetre,
                        RecommendedMachine = "ScieTable",
                        CutHint = "Couper longueur (X) + affiner section (Y/Z)",
                        GhostLocalPos = new Vector3(0.18f, 0.41f, 0.18f),
                        GhostLocalSize = new Vector3(0.055f, 0.82f, 0.055f),
                        TargetVoxelSize = new Vector3(0.56f, 0.055f, 0.06f),
                        SingleMeshPart = true
                    },
                    new FurniturePartRequirement
                    {
                        Category = CraftPartCategory.PoutreOuPied,
                        Label = "Pied Avant Gauche",
                        RequiredSpecies = WoodSpecies.Hetre,
                        RecommendedMachine = "TourABois",
                        CutHint = "Couper plus court (X) + chanfreiner/tourner (Y/Z)",
                        GhostLocalPos = new Vector3(-0.18f, 0.21f, -0.18f),
                        GhostLocalSize = new Vector3(0.055f, 0.42f, 0.055f),
                        TargetVoxelSize = new Vector3(0.40f, 0.055f, 0.06f),
                        TurnedCylinder = true,
                        SingleMeshPart = true
                    },
                    new FurniturePartRequirement
                    {
                        Category = CraftPartCategory.PoutreOuPied,
                        Label = "Pied Avant Droit",
                        RequiredSpecies = WoodSpecies.Hetre,
                        RecommendedMachine = "TourABois",
                        CutHint = "Couper plus court (X) + chanfreiner/tourner (Y/Z)",
                        GhostLocalPos = new Vector3(0.18f, 0.21f, -0.18f),
                        GhostLocalSize = new Vector3(0.055f, 0.42f, 0.055f),
                        TargetVoxelSize = new Vector3(0.40f, 0.055f, 0.06f),
                        TurnedCylinder = true,
                        SingleMeshPart = true
                    },
                    new FurniturePartRequirement
                    {
                        Category = CraftPartCategory.PlancheOuPanneau,
                        Label = "Assise de la Chaise",
                        RequiredSpecies = WoodSpecies.Chene,
                        RecommendedMachine = "Raboteuse",
                        CutHint = "Deligner (X & Z) + raboter surface (Y)",
                        GhostLocalPos = new Vector3(0f, 0.43f, 0f),
                        GhostLocalSize = new Vector3(0.44f, 0.04f, 0.44f),
                        TargetVoxelSize = new Vector3(0.44f, 0.04f, 0.36f),
                        SingleMeshPart = true
                    },
                    new FurniturePartRequirement
                    {
                        Category = CraftPartCategory.TraverseOuLatte,
                        Label = "Dossier de la Chaise",
                        RequiredSpecies = WoodSpecies.Hetre,
                        RecommendedMachine = "ScieTable",
                        CutHint = "Decouper traverse haute & montants (X & Z)",
                        GhostLocalPos = new Vector3(0f, 0.72f, 0.18f),
                        GhostLocalSize = new Vector3(0.42f, 0.24f, 0.045f),
                        TargetVoxelSize = new Vector3(0.42f, 0.045f, 0.22f),
                        SingleMeshPart = true
                    },
                }
            },

            // 3. Table Basse Vitree (5 etapes)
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
                StepHint = "5 etapes : Pieds Arriere -> Pieds Avant -> Tablette Basse -> Cadre CNC -> Vitre",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pieds Arriere",        RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "ScieTable",    CutHint = "Couper 2 pieds 42 cm",               GhostLocalPos = new Vector3(0f, 0.20f,  0.22f), GhostLocalSize = new Vector3(0.86f, 0.40f, 0.07f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pieds Avant",          RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "ScieTable",    CutHint = "Couper 2 pieds 42 cm",               GhostLocalPos = new Vector3(0f, 0.20f, -0.22f), GhostLocalSize = new Vector3(0.86f, 0.40f, 0.07f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Tablette Basse",       RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "Raboteuse",    CutHint = "Raboter tablette 84x44 cm",          GhostLocalPos = new Vector3(0f, 0.14f,  0.00f), GhostLocalSize = new Vector3(0.82f, 0.035f, 0.42f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Cadre Rainure CNC",    RequiredSpecies = WoodSpecies.Noyer, RecommendedMachine = "FraiseuseCNC", CutHint = "Fraiser rainure vitre sur CNC",      GhostLocalPos = new Vector3(0f, 0.39f,  0.00f), GhostLocalSize = new Vector3(0.92f, 0.055f, 0.52f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlaqueDeVerre,    Label = "Plateau Vitre",        RequiredSpecies = WoodSpecies.Verre, RecommendedMachine = "Etabli",       CutHint = "Poser plaque de verre trempe",       GhostLocalPos = new Vector3(0f, 0.43f,  0.00f), GhostLocalSize = new Vector3(0.82f, 0.022f, 0.44f) },
                }
            },

            // 4. Table a Manger 6 Places (5 etapes)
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
                StepHint = "5 etapes : Pieds Gauche -> Pieds Droite -> Ceinture -> Demi-Plateau Avant -> Arriere",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pieds Massifs Gauche", RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "ScieTable",    CutHint = "Couper 2 poutres 72 cm",             GhostLocalPos = new Vector3(-0.56f, 0.24f, 0f),    GhostLocalSize = new Vector3(0.09f, 0.48f, 0.56f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pieds Massifs Droite", RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "ScieTable",    CutHint = "Couper 2 poutres 72 cm",             GhostLocalPos = new Vector3( 0.56f, 0.24f, 0f),    GhostLocalSize = new Vector3(0.09f, 0.48f, 0.56f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Ceinture & Traverses", RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "ScieTable",    CutHint = "Debiter traverses 110 cm",           GhostLocalPos = new Vector3( 0.00f, 0.42f, 0f),    GhostLocalSize = new Vector3(1.12f, 0.08f, 0.54f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Demi-Plateau Avant",   RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "Raboteuse",    CutHint = "Raboter planche lisse",              GhostLocalPos = new Vector3( 0.00f, 0.50f, -0.18f),GhostLocalSize = new Vector3(1.30f, 0.05f, 0.34f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Demi-Plateau Arriere", RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "Raboteuse",    CutHint = "Raboter & jointer planche",          GhostLocalPos = new Vector3( 0.00f, 0.50f,  0.18f),GhostLocalSize = new Vector3(1.30f, 0.05f, 0.34f) },
                }
            },

            // 5. Bibliotheque 5 Etageres (5 etapes)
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
                StepHint = "5 etapes : Montant G -> Montant D -> Fond -> Etageres Basses -> Etageres Hautes",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Montant Gauche",       RequiredSpecies = WoodSpecies.Bouleau,      RecommendedMachine = "ScieTable",    CutHint = "Couper montant vertical",            GhostLocalPos = new Vector3(-0.34f, 0.44f, 0f),    GhostLocalSize = new Vector3(0.05f, 0.88f, 0.30f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Montant Droit",        RequiredSpecies = WoodSpecies.Bouleau,      RecommendedMachine = "ScieTable",    CutHint = "Couper montant vertical",            GhostLocalPos = new Vector3( 0.34f, 0.44f, 0f),    GhostLocalSize = new Vector3(0.05f, 0.88f, 0.30f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Panneau de Fond",      RequiredSpecies = WoodSpecies.Contreplaque, RecommendedMachine = "FraiseuseCNC", CutHint = "Fraiser rainure de fond",            GhostLocalPos = new Vector3( 0.00f, 0.44f, 0.14f), GhostLocalSize = new Vector3(0.68f, 0.86f, 0.03f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Etageres Basses",      RequiredSpecies = WoodSpecies.Pin,          RecommendedMachine = "ScieTable",    CutHint = "Debiter 2 tablettes 64 cm",          GhostLocalPos = new Vector3( 0.00f, 0.26f, 0f),    GhostLocalSize = new Vector3(0.64f, 0.04f, 0.28f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Etageres Hautes",      RequiredSpecies = WoodSpecies.Pin,          RecommendedMachine = "ScieTable",    CutHint = "Debiter 2 tablettes + dessus",       GhostLocalPos = new Vector3( 0.00f, 0.66f, 0f),    GhostLocalSize = new Vector3(0.64f, 0.04f, 0.28f) },
                }
            },

            // 6. Commode 4 Tiroirs (6 etapes)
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
                StepHint = "6 etapes : Socle -> Caisson -> Glissieres -> Tiroirs Bas -> Tiroirs Hauts -> Plateau",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Socle & Pieds",        RequiredSpecies = WoodSpecies.Noyer, RecommendedMachine = "ScieTable",    CutHint = "Couper socle 76x40 cm",              GhostLocalPos = new Vector3(0f, 0.06f,  0.00f), GhostLocalSize = new Vector3(0.76f, 0.12f, 0.40f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Flancs & Fond",        RequiredSpecies = WoodSpecies.Noyer, RecommendedMachine = "FraiseuseCNC", CutHint = "Usiner mortaises caisson",           GhostLocalPos = new Vector3(0f, 0.34f,  0.06f), GhostLocalSize = new Vector3(0.74f, 0.48f, 0.28f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Glissieres Tiroirs",   RequiredSpecies = WoodSpecies.Pin,   RecommendedMachine = "ScieTable",    CutHint = "Debiter 4 tasseaux glissieres",      GhostLocalPos = new Vector3(0f, 0.32f, -0.02f), GhostLocalSize = new Vector3(0.68f, 0.05f, 0.34f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Tiroirs Bas 1-2",      RequiredSpecies = WoodSpecies.Hetre, RecommendedMachine = "FraiseuseCNC", CutHint = "Usiner facades tiroirs bas",         GhostLocalPos = new Vector3(0f, 0.22f, -0.18f), GhostLocalSize = new Vector3(0.66f, 0.18f, 0.06f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Tiroirs Hauts 3-4",    RequiredSpecies = WoodSpecies.Hetre, RecommendedMachine = "FraiseuseCNC", CutHint = "Usiner facades tiroirs hauts",       GhostLocalPos = new Vector3(0f, 0.44f, -0.18f), GhostLocalSize = new Vector3(0.66f, 0.18f, 0.06f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Plateau Superieur",    RequiredSpecies = WoodSpecies.Noyer, RecommendedMachine = "Raboteuse",    CutHint = "Raboter & chanfreiner dessus",       GhostLocalPos = new Vector3(0f, 0.60f,  0.00f), GhostLocalSize = new Vector3(0.80f, 0.05f, 0.44f) },
                }
            },

            // 7. Bureau d'Artisan (5 etapes)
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
                StepHint = "5 etapes : Pietement G -> Caisson Droite -> Voile Fond -> Traverses -> Grand Plateau",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Pietement Gauche",     RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "ScieTable",    CutHint = "Couper 2 pieds 70 cm",               GhostLocalPos = new Vector3(-0.48f, 0.24f, 0f),    GhostLocalSize = new Vector3(0.09f, 0.48f, 0.48f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Caisson 3 Tiroirs",    RequiredSpecies = WoodSpecies.Noyer, RecommendedMachine = "FraiseuseCNC", CutHint = "Usiner caisson tiroirs",             GhostLocalPos = new Vector3( 0.36f, 0.24f, 0f),    GhostLocalSize = new Vector3(0.32f, 0.48f, 0.46f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Voile de Fond",        RequiredSpecies = WoodSpecies.Hetre, RecommendedMachine = "ScieTable",    CutHint = "Couper panneau fond 68 cm",          GhostLocalPos = new Vector3(-0.08f, 0.30f, 0.20f), GhostLocalSize = new Vector3(0.68f, 0.26f, 0.04f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Traverses Support",    RequiredSpecies = WoodSpecies.Pin,   RecommendedMachine = "ScieTable",    CutHint = "Couper traverses renfort",           GhostLocalPos = new Vector3(-0.08f, 0.44f, -0.14f),GhostLocalSize = new Vector3(0.68f, 0.06f, 0.06f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Grand Plateau Moule",  RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "FraiseuseCNC", CutHint = "Fraiser bordure moulee CNC",         GhostLocalPos = new Vector3( 0.00f, 0.50f, 0f),    GhostLocalSize = new Vector3(1.12f, 0.05f, 0.56f) },
                }
            },

            // 8. Banc de Jardin en Chene (5 etapes)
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
                StepHint = "5 etapes : Pietement G -> Pietement D -> Traverses -> Lattes Assise -> Lattes Dossier",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,    Label = "Pietement Gauche",     RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "ScieTable", CutHint = "Couper accoudoir & pieds G",         GhostLocalPos = new Vector3(-0.46f, 0.26f, 0f),     GhostLocalSize = new Vector3(0.08f, 0.50f, 0.42f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,    Label = "Pietement Droit",      RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "ScieTable", CutHint = "Couper accoudoir & pieds D",         GhostLocalPos = new Vector3( 0.46f, 0.26f, 0f),     GhostLocalSize = new Vector3(0.08f, 0.50f, 0.42f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte, Label = "Traverses Basses",     RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "ScieTable", CutHint = "Couper traverses renfort 92 cm",     GhostLocalPos = new Vector3( 0.00f, 0.16f, 0f),     GhostLocalSize = new Vector3(0.88f, 0.06f, 0.28f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte, Label = "Lattes Assise Galbees",RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "ScieRuban", CutHint = "Chantourner lattes Scie Ruban",      GhostLocalPos = new Vector3( 0.00f, 0.28f, -0.04f), GhostLocalSize = new Vector3(0.96f, 0.05f, 0.34f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte, Label = "Lattes Dossier Galbees",RequiredSpecies = WoodSpecies.Chene,RecommendedMachine = "ScieRuban", CutHint = "Chantourner dossier Scie Ruban",     GhostLocalPos = new Vector3( 0.00f, 0.50f,  0.16f), GhostLocalSize = new Vector3(0.96f, 0.30f, 0.05f) },
                }
            },

            // 9. Armoire 2 Portes Battantes (6 etapes)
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
                StepHint = "6 etapes : Socle -> Caisson -> Etageres -> Porte G -> Porte D -> Corniche",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Socle & Base",         RequiredSpecies = WoodSpecies.Noyer,        RecommendedMachine = "ScieTable",    CutHint = "Couper base armoire 70x38 cm",       GhostLocalPos = new Vector3( 0.00f, 0.06f,  0.00f), GhostLocalSize = new Vector3(0.70f, 0.12f, 0.38f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Caisson & Fond",       RequiredSpecies = WoodSpecies.Contreplaque, RecommendedMachine = "FraiseuseCNC", CutHint = "Rainurer caisson sur CNC",           GhostLocalPos = new Vector3( 0.00f, 0.50f,  0.10f), GhostLocalSize = new Vector3(0.68f, 0.80f, 0.18f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Etageres Interieures", RequiredSpecies = WoodSpecies.Pin,          RecommendedMachine = "ScieTable",    CutHint = "Debiter 2 tablettes 64 cm",          GhostLocalPos = new Vector3( 0.00f, 0.48f,  0.00f), GhostLocalSize = new Vector3(0.64f, 0.04f, 0.32f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Porte Gauche",         RequiredSpecies = WoodSpecies.Chene,        RecommendedMachine = "FraiseuseCNC", CutHint = "Usiner mortaise porte G",            GhostLocalPos = new Vector3(-0.17f, 0.50f, -0.16f), GhostLocalSize = new Vector3(0.32f, 0.78f, 0.04f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Porte Droite",         RequiredSpecies = WoodSpecies.Chene,        RecommendedMachine = "FraiseuseCNC", CutHint = "Usiner mortaise porte D",            GhostLocalPos = new Vector3( 0.17f, 0.50f, -0.16f), GhostLocalSize = new Vector3(0.32f, 0.78f, 0.04f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Corniche Superieure",  RequiredSpecies = WoodSpecies.Noyer,        RecommendedMachine = "Raboteuse",    CutHint = "Raboter corniche moulee",            GhostLocalPos = new Vector3( 0.00f, 0.92f,  0.00f), GhostLocalSize = new Vector3(0.74f, 0.07f, 0.42f) },
                }
            },

            // 10. Lit Double Massif (6 etapes)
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
                StepHint = "6 etapes : Poteaux Tete -> Poteaux Pied -> Longerons -> Sommier -> Pied -> Tete CNC",
                Parts = new[]
                {
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Poteaux Tete de Lit",  RequiredSpecies = WoodSpecies.Noyer, RecommendedMachine = "TourABois",    CutHint = "Tourner 2 poteaux tete",             GhostLocalPos = new Vector3(0f, 0.24f,  0.42f), GhostLocalSize = new Vector3(0.92f, 0.48f, 0.08f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PoutreOuPied,     Label = "Poteaux Pied de Lit",  RequiredSpecies = WoodSpecies.Noyer, RecommendedMachine = "TourABois",    CutHint = "Tourner 2 poteaux pied",             GhostLocalPos = new Vector3(0f, 0.16f, -0.42f), GhostLocalSize = new Vector3(0.92f, 0.32f, 0.08f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Longerons Lateraux",   RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "Raboteuse",    CutHint = "Raboter 2 longerons 86 cm",          GhostLocalPos = new Vector3(0f, 0.16f,  0.00f), GhostLocalSize = new Vector3(0.90f, 0.12f, 0.80f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.TraverseOuLatte,  Label = "Sommier a Lattes",     RequiredSpecies = WoodSpecies.Pin,   RecommendedMachine = "ScieTable",    CutHint = "Debiter lattes sommier",             GhostLocalPos = new Vector3(0f, 0.20f,  0.00f), GhostLocalSize = new Vector3(0.84f, 0.04f, 0.76f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PlancheOuPanneau, Label = "Panneau Pied de Lit",  RequiredSpecies = WoodSpecies.Chene, RecommendedMachine = "Raboteuse",    CutHint = "Raboter panneau pied",               GhostLocalPos = new Vector3(0f, 0.22f, -0.40f), GhostLocalSize = new Vector3(0.86f, 0.22f, 0.05f) },
                    new FurniturePartRequirement { Category = CraftPartCategory.PanneauLargeOuCP, Label = "Tete de Lit CNC",      RequiredSpecies = WoodSpecies.Noyer, RecommendedMachine = "FraiseuseCNC", CutHint = "Sculpter tete de lit CNC",           GhostLocalPos = new Vector3(0f, 0.40f,  0.40f), GhostLocalSize = new Vector3(0.88f, 0.42f, 0.06f) },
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

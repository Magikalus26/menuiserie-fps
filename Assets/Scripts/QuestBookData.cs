using System;
using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    public enum QuestNodeState
    {
        Locked = 0,
        Available = 1,
        ReadyToClaim = 2,
        Completed = 3
    }

    [Serializable]
    public class QuestDefinition
    {
        public string id;
        public int chapterIndex;
        public string title;
        public string description;
        public string shortCode;      // Ex: "1.1"
        public Vector2 silhouettePos; // Coordonnees normalisees (0..1, 0..1) sur la page gauche formant la silhouette d'outil/machine!
        public string[] prerequisites;
        public string goalKey;
        public int targetCount;
        public int fixedCashReward;
        public string fixedBonusLabel; // Ex: "+1 Contreplaque", "+1 Verre", "+1 Charnieres"
        public string fixedBonusMaterialKey; // "plywood", "glass", "fabric", "hinges", ""
    }

    [Serializable]
    public class QuestChapterDefinition
    {
        public int index;
        public string title;
        public string silhouetteName;
        public List<QuestDefinition> quests = new List<QuestDefinition>();
    }

    /// <summary>
    /// Base de donnees modulaire du Quest Book :
    /// 6 chapitres complets x 12 quetes = 72 quetes reliees par fleches d'embranchements,
    /// disposees sur la page gauche selon la silhouette d'un outil ou d'une machine emblematique.
    /// </summary>
    public static class QuestBookData
    {
        public static List<QuestChapterDefinition> BuildFullCatalog()
        {
            var chapters = new List<QuestChapterDefinition>(6);

            // =========================================================================
            // CHAPITRE 1 : "Les Premiers Copeaux" — Silhouette : SCIE A MAIN / MARTEAU
            // =========================================================================
            var ch1 = new QuestChapterDefinition { index = 0, title = "Ch.1 : Les Premiers Copeaux", silhouetteName = "Scie a Main" };
            // Poignee boucle a gauche + longue lame dentee vers la droite (12 noeuds)
            AddQ(ch1, "c1_q1",  "1.1", "Reveil a la Caravane",       "Prenez connaissance de votre caravane et ouvrez le manuel.",       0.12f, 0.52f, new string[0],                  "always_ready", 1, 25,  "+1 Planche Pin", "");
            AddQ(ch1, "c1_q2",  "1.2", "Prise en main : Scie",       "Prenez votre Scie a main posee sur l'etabli avec E.",              0.20f, 0.72f, new[] { "c1_q1" },              "tool_scie_main", 1, 30, "", "");
            AddQ(ch1, "c1_q3",  "1.3", "Prise en main : Rabot",      "Equipez votre Rabot a main de depart.",                            0.20f, 0.32f, new[] { "c1_q1" },              "tool_rabot", 1, 30, "", "");
            AddQ(ch1, "c1_q4",  "1.4", "Prise en main : Ciseau",     "Equipez votre Ciseau a bois / Gouge.",                             0.30f, 0.52f, new[] { "c1_q2", "c1_q3" },     "tool_ciseau", 1, 35, "", "");
            AddQ(ch1, "c1_q5",  "1.5", "Premiere Coupe Manuelle",    "Sciez une planche brute en deux demi-planches a la main.",         0.42f, 0.68f, new[] { "c1_q4" },              "has_half_plank", 1, 45, "+1 Contreplaque", "plywood");
            AddQ(ch1, "c1_q6",  "1.6", "Premier Rabotage",           "Degrossissez une piece de bois a la main avec le rabot.",          0.42f, 0.36f, new[] { "c1_q4" },              "always_ready", 1, 45, "", "");
            AddQ(ch1, "c1_q7",  "1.7", "Sculpture au Ciseau",        "Taillez un assemblage au ciseau a bois sur l'etabli.",             0.55f, 0.66f, new[] { "c1_q5" },              "always_ready", 1, 50, "", "");
            AddQ(ch1, "c1_q8",  "1.8", "Empilage sur Rack",          "Rangez vos planches bien a plat sur le rack mural.",               0.55f, 0.38f, new[] { "c1_q6" },              "always_ready", 1, 50, "", "");
            AddQ(ch1, "c1_q9",  "1.9", "Servante a Tiroirs",         "Explorez les 4 tiroirs de votre servante metallique.",             0.68f, 0.62f, new[] { "c1_q7" },              "always_ready", 1, 55, "+1 Charnieres", "hinges");
            AddQ(ch1, "c1_q10", "1.10","Premier Tabouret",           "Assemblez votre premier Tabouret artisanal en Pin.",                 0.68f, 0.40f, new[] { "c1_q8" },              "furniture_sold", 1, 75, "", "");
            AddQ(ch1, "c1_q11", "1.11","Porte de Garage",            "Ouvrez le rideau metallique de votre atelier vers le village.",    0.81f, 0.56f, new[] { "c1_q9", "c1_q10" },    "always_ready", 1, 60, "", "");
            AddQ(ch1, "c1_q12", "1.12","Cap sur Brico Materiaux",    "Rendez-vous chez Brico Materiaux et atteignez 250 EUR.",           0.92f, 0.50f, new[] { "c1_q11" },             "cash_amount", 250, 100, "+1 Contreplaque", "plywood");
            chapters.Add(ch1);

            // =========================================================================
            // CHAPITRE 2 : "L'Atelier Electrique" — Silhouette : VISSEUSE SANS FIL
            // =========================================================================
            var ch2 = new QuestChapterDefinition { index = 1, title = "Ch.2 : L'Atelier Electrique", silhouetteName = "Visseuse sans fil" };
            // Batterie en bas + poignee montante + corps moteur + mandrin a droite
            AddQ(ch2, "c2_q1",  "2.1", "Achat Visseuse sans fil",    "Achetez la Visseuse sans fil chez Brico Materiaux (90 EUR).",      0.24f, 0.16f, new string[0],                  "unlock_visseuse", 1, 50, "", "");
            AddQ(ch2, "c2_q2",  "2.2", "Achat Perceuse + Forets",    "Achetez la Perceuse sans fil chez Brico Materiaux (110 EUR).",     0.42f, 0.16f, new[] { "c2_q1" },              "unlock_perceuse", 1, 60, "", "");
            AddQ(ch2, "c2_q3",  "2.3", "Pack Tournevis & Marteau",   "Completez vos outils a main chez Brico Materiaux.",                0.33f, 0.34f, new[] { "c2_q1" },              "unlock_tournevis", 1, 45, "", "");
            AddQ(ch2, "c2_q4",  "2.4", "Pre-percage Bois Durs",      "Percez un avant-trou sur du Chene avant de visser.",               0.35f, 0.52f, new[] { "c2_q2", "c2_q3" },     "unlock_perceuse", 1, 65, "", "");
            AddQ(ch2, "c2_q5",  "2.5", "Achat Scie sur Table",       "Investissez dans la Scie sur Table (220 EUR).",                    0.22f, 0.72f, new[] { "c2_q4" },              "machine_scietable", 1, 90, "+1 Contreplaque", "plywood");
            AddQ(ch2, "c2_q6",  "2.6", "Coupe Rapide a la Lame",     "Allumez la Scie sur table et debitez vos premieres planches.",     0.38f, 0.78f, new[] { "c2_q5" },              "machine_scietable", 1, 70, "", "");
            AddQ(ch2, "c2_q7",  "2.7", "Mode Taille Libre",          "Activez le mode Taille Libre dans Options pour couper sur-mesure.",0.54f, 0.78f, new[] { "c2_q6" },              "free_cut_mode", 1, 75, "", "");
            AddQ(ch2, "c2_q8",  "2.8", "Achat Ponceuse a Bande",     "Achetez la Ponceuse a bande stationnaire (260 EUR).",              0.52f, 0.60f, new[] { "c2_q5" },              "machine_ponceuse", 1, 95, "", "");
            AddQ(ch2, "c2_q9",  "2.9", "Finition Douce",             "Poncez un meuble avant livraison pour augmenter sa valeur.",       0.68f, 0.74f, new[] { "c2_q7", "c2_q8" },     "machine_ponceuse", 1, 80, "", "");
            AddQ(ch2, "c2_q10", "2.10","Achat Aspirateur Copeaux",   "Equipez l'atelier de l'Aspirateur a copeaux (190 EUR).",           0.68f, 0.58f, new[] { "c2_q8" },              "machine_aspirateur", 1, 90, "+1 Verre", "glass");
            AddQ(ch2, "c2_q11", "2.11","Atelier Propre 100%",        "Allumez l'aspirateur pour garder vos machines a pleine vitesse.",  0.80f, 0.68f, new[] { "c2_q9", "c2_q10" },    "extractor_on", 1, 85, "", "");
            AddQ(ch2, "c2_q12", "2.12","Electricite Maitrisee",      "Debloquez 3 machines d'atelier au total.",                         0.92f, 0.68f, new[] { "c2_q11" },             "machines_count", 3, 140, "+1 Charnieres", "hinges");
            chapters.Add(ch2);

            // =========================================================================
            // CHAPITRE 3 : "Le Maitre du Bois Massif" — Silhouette : TOUR A BOIS
            // =========================================================================
            var ch3 = new QuestChapterDefinition { index = 2, title = "Ch.3 : Maitre du Bois Massif", silhouetteName = "Tour a Bois" };
            // Pieds gauche/droite + long banc horizontal + poupee fixe + mandrin + contre-pointe
            AddQ(ch3, "c3_q1",  "3.1", "Degauchisseuse-Raboteuse",   "Achetez la Degauchisseuse-Raboteuse (320 EUR).",                   0.14f, 0.22f, new string[0],                  "machine_raboteuse", 1, 110, "", "");
            AddQ(ch3, "c3_q2",  "3.2", "Rabotage Bois Massif",       "Passez un bloc de Bois_Massif_Brut dans la raboteuse.",            0.14f, 0.52f, new[] { "c3_q1" },              "machine_raboteuse", 1, 85, "", "");
            AddQ(ch3, "c3_q3",  "3.3", "Epaisseur Sur-Mesure",       "Reglez le volant d'epaisseur (1 a 10 cm) en Taille Libre.",        0.20f, 0.76f, new[] { "c3_q2" },              "free_cut_mode", 1, 90, "", "");
            AddQ(ch3, "c3_q4",  "3.4", "Perceuse a Colonne",         "Achetez la Perceuse a colonne pour les bois massifs (280 EUR).",   0.34f, 0.72f, new[] { "c3_q2" },              "machine_perceusecol", 1, 100, "", "");
            AddQ(ch3, "c3_q5",  "3.5", "Achat Tour a Bois",          "Achetez le Tour a bois horizontal (340 EUR).",                     0.48f, 0.74f, new[] { "c3_q3", "c3_q4" },     "machine_tour", 1, 120, "+1 Contreplaque", "plywood");
            AddQ(ch3, "c3_q6",  "3.6", "Tournage Pieds Ronds",       "Tournez une poutre en Hetre pour creer un Pied_Tourne_Rond.",      0.62f, 0.74f, new[] { "c3_q5" },              "machine_tour", 1, 95, "", "");
            AddQ(ch3, "c3_q7",  "3.7", "Essence : Chene & Hetre",    "Travaillez le Chene (x1.6) et le Hetre (x1.3) dans l'atelier.",    0.34f, 0.44f, new[] { "c3_q1" },              "always_ready", 1, 75, "", "");
            AddQ(ch3, "c3_q8",  "3.8", "Essence : Erable Dur",       "Stockez de l'Erable (x2.0) pour vos meubles haut de gamme.",       0.50f, 0.44f, new[] { "c3_q7" },              "always_ready", 1, 85, "", "");
            AddQ(ch3, "c3_q9",  "3.9", "Essence : Noyer Noble",      "Travaillez le Noyer (x2.5) pour maximiser vos marges.",            0.66f, 0.44f, new[] { "c3_q8" },              "always_ready", 1, 100, "+1 Verre", "glass");
            AddQ(ch3, "c3_q10", "3.10","Scie a Ruban (Courbes)",     "Achetez la Scie a ruban pour les decoupes courbes (290 EUR).",     0.78f, 0.70f, new[] { "c3_q6" },              "machine_ruban", 1, 110, "", "");
            AddQ(ch3, "c3_q11", "3.11","Scie a Onglet 45 deg",       "Achetez la Scie a onglet 45 deg pour vos cadres (240 EUR).",       0.84f, 0.46f, new[] { "c3_q9", "c3_q10" },    "machine_onglet", 1, 110, "", "");
            AddQ(ch3, "c3_q12", "3.12","Maitre des 5 Essences",      "Possedez au moins 6 machines installees dans l'atelier.",          0.86f, 0.22f, new[] { "c3_q11" },             "machines_count", 6, 180, "+1 Charnieres", "hinges");
            chapters.Add(ch3);

            // =========================================================================
            // CHAPITRE 4 : "Precision Numerique & Finitions" — Silhouette : FRAISEUSE CNC
            // =========================================================================
            var ch4 = new QuestChapterDefinition { index = 3, title = "Ch.4 : CNC & Finitions", silhouetteName = "Fraiseuse CNC" };
            // Plateau horizontal bas + 2 montants portique + traverse haute + broche centrale descendante
            AddQ(ch4, "c4_q1",  "4.1", "Kit Tracage & Finition",     "Achetez le Kit Tracage/Colle/Vernis chez Brico (75 EUR).",         0.16f, 0.22f, new string[0],                  "unlock_finition", 1, 60, "", "");
            AddQ(ch4, "c4_q2",  "4.2", "Tracage a l'Equerre",        "Equipez l'Equerre + Crayon pour tracer vos traits de coupe.",      0.34f, 0.22f, new[] { "c4_q1" },              "unlock_finition", 1, 65, "", "");
            AddQ(ch4, "c4_q3",  "4.3", "Collage sous Serre-Joints",  "Appliquez la colle blanche et serrez deux planches 4 secondes.",   0.52f, 0.22f, new[] { "c4_q2" },              "unlock_finition", 1, 80, "", "");
            AddQ(ch4, "c4_q4",  "4.4", "Vernis Satine (+50%)",       "Trempez le pinceau et vernissez un meuble ponce.",                 0.70f, 0.22f, new[] { "c4_q3" },              "unlock_finition", 1, 95, "", "");
            AddQ(ch4, "c4_q5",  "4.5", "Achat Fraiseuse CNC",        "Achetez la Fraiseuse CNC 3 axes chez Brico (650 EUR).",            0.86f, 0.22f, new[] { "c4_q4" },              "machine_cnc", 1, 180, "+1 Contreplaque", "plywood");
            AddQ(ch4, "c4_q6",  "4.6", "Portique X : Rainurage",     "Usinez un premier motif Rainure sur la CNC 3 axes.",               0.18f, 0.50f, new[] { "c4_q5" },              "machine_cnc", 1, 95, "", "");
            AddQ(ch4, "c4_q7",  "4.7", "Chariot Y : Mortaisage",     "Selectionnez le motif Mortaise et usinez un panneau.",             0.18f, 0.78f, new[] { "c4_q6" },              "machine_cnc", 1, 105, "", "");
            AddQ(ch4, "c4_q8",  "4.8", "Broche Z : Courbes CNC",     "Usinez une decoupe courbe de precision a la CNC.",                 0.48f, 0.80f, new[] { "c4_q7" },              "machine_cnc", 1, 115, "+1 Verre", "glass");
            AddQ(ch4, "c4_q9",  "4.9", "Broche Haute Vitesse",       "Combinez CNC + Aspirateur allume pour un usinage optimal.",        0.50f, 0.56f, new[] { "c4_q8" },              "extractor_on", 1, 120, "", "");
            AddQ(ch4, "c4_q10", "4.10","Armoire Portes Battantes",   "Assemblez une Armoire a portes articulees au poste avance.",       0.82f, 0.78f, new[] { "c4_q8" },              "has_materials_armoire", 1, 140, "+1 Charnieres", "hinges");
            AddQ(ch4, "c4_q11", "4.11","Table Basse Vitree",         "Assemblez une Table basse bois-verre avec plaque de verre.",       0.82f, 0.50f, new[] { "c4_q9", "c4_q10" },    "has_materials_table", 1, 145, "", "");
            AddQ(ch4, "c4_q12", "4.12","Atelier High-Tech Complet",  "Possedez toutes les 9 machines de menuiserie dans l'atelier.",     0.50f, 0.38f, new[] { "c4_q11" },             "machines_count", 9, 280, "+1 Verre", "glass");
            chapters.Add(ch4);

            // =========================================================================
            // CHAPITRE 5 : "Commerce & Reputation" — Silhouette : TABOURET / ARMOIRE
            // =========================================================================
            var ch5 = new QuestChapterDefinition { index = 4, title = "Ch.5 : Commerce & Boutique", silhouetteName = "Armoire / Tabouret" };
            // Cadre rectangulaire d'armoire + double porte centrale + corniche haute
            AddQ(ch5, "c5_q1",  "5.1", "Ouverture de la Boutique",   "Traversez la porte laterale vers votre Boutique attenante.",       0.20f, 0.18f, new string[0],                  "always_ready", 1, 45, "", "");
            AddQ(ch5, "c5_q2",  "5.2", "Premier Meuble en Vitrine",  "Exposez un meuble fini sur l'un des 6 podiums de vente.",          0.80f, 0.18f, new[] { "c5_q1" },              "shop_displayed", 1, 70, "", "");
            AddQ(ch5, "c5_q3",  "5.3", "Etiquetage des Prix",        "Ajustez le prix d'un meuble directement sur le podium.",           0.20f, 0.42f, new[] { "c5_q2" },              "shop_displayed", 1, 75, "", "");
            AddQ(ch5, "c5_q4",  "5.4", "Premier Client PNJ",         "Realisez votre premiere vente a la caisse de la boutique.",        0.80f, 0.42f, new[] { "c5_q3" },              "shop_sales", 1, 110, "+1 Contreplaque", "plywood");
            AddQ(ch5, "c5_q5",  "5.5", "Panneau des Commandes",      "Consultez les 3 commandes villageois devant l'atelier.",           0.40f, 0.42f, new[] { "c5_q1" },              "always_ready", 1, 50, "", "");
            AddQ(ch5, "c5_q6",  "5.6", "Commande Honoree (+40%)",    "Livrez une commande villageoise avec bonus +40 %.",                0.60f, 0.42f, new[] { "c5_q5" },              "orders_completed", 1, 130, "", "");
            AddQ(ch5, "c5_q7",  "5.7", "Vitrine Bien Garnie",        "Vendez 3 meubles au total (boutique ou commandes).",               0.20f, 0.66f, new[] { "c5_q4", "c5_q6" },     "furniture_sold", 3, 140, "+1 Charnieres", "hinges");
            AddQ(ch5, "c5_q8",  "5.8", "Reputation au Village",      "Honorez 2 commandes villageoises dans les delais.",                0.80f, 0.66f, new[] { "c5_q6" },              "orders_completed", 2, 160, "", "");
            AddQ(ch5, "c5_q9",  "5.9", "Achat Materiaux Nobles",     "Achetez du Verre, Tissu ou Contreplaque chez Brico Materiaux.",    0.40f, 0.66f, new[] { "c5_q7" },              "advmat_owned", 1, 90, "", "");
            AddQ(ch5, "c5_q10", "5.10","Artisan Reconnu",            "Vendez 5 meubles au total dans le village.",                       0.60f, 0.66f, new[] { "c5_q8", "c5_q9" },     "furniture_sold", 5, 190, "+1 Verre", "glass");
            AddQ(ch5, "c5_q11", "5.11","Tresorerie Solide",          "Atteignez 1 000 EUR en poche ou en banque.",                       0.32f, 0.86f, new[] { "c5_q10" },             "net_worth", 1000, 200, "", "");
            AddQ(ch5, "c5_q12", "5.12","Boutique de Reference",      "Realisez 3 ventes en boutique ou 3 commandes villageois.",         0.68f, 0.86f, new[] { "c5_q11" },             "furniture_sold", 7, 260, "+1 Contreplaque", "plywood");
            chapters.Add(ch5);

            // =========================================================================
            // CHAPITRE 6 : "Grand Entrepreneur du Village" — Silhouette : FOURGON UTILITAIRE
            // =========================================================================
            var ch6 = new QuestChapterDefinition { index = 5, title = "Ch.6 : Grand Entrepreneur", silhouetteName = "Fourgon Trafic" };
            // 2 Roues en bas + plancher long + caisse arriere haute + pare-brise incline a droite
            AddQ(ch6, "c6_q1",  "6.1", "Visite a la Poste-Banque",   "Effectuez un depot ou un pret au guichet Poste-Banque.",           0.16f, 0.50f, new string[0],                  "bank_used", 1, 75, "", "");
            AddQ(ch6, "c6_q2",  "6.2", "Achat du Renault Trafic",    "Achetez votre fourgon utilitaire blanc (600 EUR).",                0.24f, 0.24f, new[] { "c6_q1" },              "owns_van", 1, 150, "", "");
            AddQ(ch6, "c6_q3",  "6.3", "Chargement de la Soute",     "Ouvrez les portes arriere et arrimez un colis dans le fourgon.",   0.18f, 0.74f, new[] { "c6_q2" },              "van_cargo", 1, 110, "", "");
            AddQ(ch6, "c6_q4",  "6.4", "Premier Tour de Roues",      "Prenez le volant du fourgon sur l'avenue du village.",             0.76f, 0.24f, new[] { "c6_q2" },              "owns_van", 1, 100, "", "");
            AddQ(ch6, "c6_q5",  "6.5", "Pause au Supermarche",       "Achetez un snack ou un repas au supermarche du village.",          0.42f, 0.76f, new[] { "c6_q3" },              "always_ready", 1, 60, "", "");
            AddQ(ch6, "c6_q6",  "6.6", "Maison 1 : Le Studio",       "Achetez Maison_1_Studio a la Mairie (800 EUR).",                   0.50f, 0.48f, new[] { "c6_q4", "c6_q5" },     "house_level", 1, 180, "", "");
            AddQ(ch6, "c6_q7",  "6.7", "Maison 2 : Le Pavillon",     "Achetez Maison_2_Pavillon a la Mairie (1 500 EUR).",               0.64f, 0.74f, new[] { "c6_q6" },              "house_level", 2, 240, "", "");
            AddQ(ch6, "c6_q8",  "6.8", "Maison 3 : Maison Famille",  "Achetez Maison_3_Famille a etage (2 600 EUR).",                    0.78f, 0.66f, new[] { "c6_q7" },              "house_level", 3, 320, "", "");
            AddQ(ch6, "c6_q9",  "6.9", "Maison 4 : La Bourgeoise",   "Achetez Maison_4_Bourgeoise avec balcon (4 200 EUR).",             0.88f, 0.50f, new[] { "c6_q8" },              "house_level", 4, 420, "", "");
            AddQ(ch6, "c6_q10", "6.10","Sauvegarde au Bureau",       "Sauvegardez votre carriere sur le PC du bureau mezzanine.",        0.50f, 0.26f, new[] { "c6_q6" },              "save_done", 1, 95, "", "");
            AddQ(ch6, "c6_q11", "6.11","Maison 5 : La Villa",        "Achetez Maison_5_Villa avec terrasse (6 500 EUR).",                0.86f, 0.34f, new[] { "c6_q9", "c6_q10" },    "house_level", 5, 600, "", "");
            AddQ(ch6, "c6_q12", "6.12","Legende de l'Ebenisterie",   "Possedez la Villa, le Fourgon et un atelier prospere !",           0.66f, 0.48f, new[] { "c6_q11" },             "house_level", 5, 1000, "+2 Verre", "glass");
            chapters.Add(ch6);

            return chapters;
        }

        private static void AddQ(
            QuestChapterDefinition ch, string id, string code, string title, string desc,
            float nx, float ny, string[] prereqs, string goalKey, int target, int cash, string bonusLbl, string bonusKey)
        {
            ch.quests.Add(new QuestDefinition
            {
                id = id,
                chapterIndex = ch.index,
                shortCode = code,
                title = title,
                description = desc,
                silhouettePos = new Vector2(nx, ny),
                prerequisites = prereqs,
                goalKey = goalKey,
                targetCount = target,
                fixedCashReward = cash,
                fixedBonusLabel = bonusLbl,
                fixedBonusMaterialKey = bonusKey
            });
        }

        public static int EvaluateProgress(QuestDefinition q)
        {
            CareerProgressionManager c = CareerProgressionManager.Instance;
            FPSInteractionController fps = UnityEngine.Object.FindAnyObjectByType<FPSInteractionController>();
            PlayerFurnitureShop shop = UnityEngine.Object.FindAnyObjectByType<PlayerFurnitureShop>();
            VillageOrderBoard board = VillageOrderBoard.Instance;
            TraficVehicleController trafic = UnityEngine.Object.FindAnyObjectByType<TraficVehicleController>();
            VanController van = UnityEngine.Object.FindAnyObjectByType<VanController>();
            DustExtractorMachine asp = DustExtractorMachine.Instance;
            SaveGameManager save = SaveGameManager.Instance;

            switch (q.goalKey)
            {
                case "always_ready": return q.targetCount;
                case "tool_scie_main": return (c != null && c.IsToolUnlocked(WorkshopToolType.ScieAMain)) ? 1 : 0;
                case "tool_rabot": return (c != null && c.IsToolUnlocked(WorkshopToolType.RabotBois)) ? 1 : 0;
                case "tool_ciseau": return (c != null && c.IsToolUnlocked(WorkshopToolType.CiseauBois)) ? 1 : 0;
                case "has_half_plank":
                    return UnityEngine.Object.FindObjectsByType<WoodCraftPiece>(FindObjectsInactive.Exclude).Length > 0 ? 1 : 0;
                case "unlock_visseuse": return (c != null && c.IsToolUnlocked(WorkshopToolType.Visseuse)) ? 1 : 0;
                case "unlock_perceuse": return (c != null && c.IsToolUnlocked(WorkshopToolType.Perceuse)) ? 1 : 0;
                case "unlock_tournevis": return (c != null && c.IsToolUnlocked(WorkshopToolType.Tournevis)) ? 1 : 0;
                case "unlock_finition": return (c != null && c.IsToolUnlocked(WorkshopToolType.Pinceau)) ? 1 : 0;
                case "machine_scietable": return (c != null && c.IsMachineUnlocked(WorkshopMachineId.ScieTable)) ? 1 : 0;
                case "machine_raboteuse": return (c != null && c.IsMachineUnlocked(WorkshopMachineId.Raboteuse)) ? 1 : 0;
                case "machine_ponceuse": return (c != null && c.IsMachineUnlocked(WorkshopMachineId.Ponceuse)) ? 1 : 0;
                case "machine_perceusecol": return (c != null && c.IsMachineUnlocked(WorkshopMachineId.PerceuseColonne)) ? 1 : 0;
                case "machine_tour": return (c != null && c.IsMachineUnlocked(WorkshopMachineId.TourABois)) ? 1 : 0;
                case "machine_cnc": return (c != null && c.IsMachineUnlocked(WorkshopMachineId.FraiseuseCNC)) ? 1 : 0;
                case "machine_ruban": return (c != null && c.IsMachineUnlocked(WorkshopMachineId.ScieRuban)) ? 1 : 0;
                case "machine_onglet": return (c != null && c.IsMachineUnlocked(WorkshopMachineId.ScieOnglet)) ? 1 : 0;
                case "machine_aspirateur": return (c != null && c.IsMachineUnlocked(WorkshopMachineId.AspirateurCopeaux)) ? 1 : 0;
                case "extractor_on": return (asp != null && asp.IsRunning) ? 1 : 0;
                case "free_cut_mode": return WoodCuttingSettings.IsFreeMode ? 1 : 0;
                case "machines_count":
                    if (c == null) return 0;
                    int mc = 0;
                    for (int i = 0; i < 9; i++) if (c.IsMachineUnlocked((WorkshopMachineId)i)) mc++;
                    return mc;
                case "cash_amount": return c != null ? c.cash : 0;
                case "net_worth": return c != null ? c.cash + c.bankBalance : 0;
                case "furniture_sold": return c != null ? c.totalFurnitureSold : 0;
                case "shop_sales": return shop != null ? shop.ShopSalesCount : 0;
                case "shop_displayed":
                    if (shop == null) return 0;
                    int disp = 0;
                    for (int i = 0; i < shop.podiums.Count; i++) if (shop.podiums[i] != null && shop.podiums[i].HasFurniture) disp++;
                    return disp + shop.ShopSalesCount;
                case "orders_completed": return board != null ? board.CompletedOrdersCount : 0;
                case "has_materials_armoire": return (c != null && (c.plywoodCount > 0 || c.hingesCount > 0)) ? 1 : 0;
                case "has_materials_table": return (c != null && (c.glassCount > 0 || c.plywoodCount > 0)) ? 1 : 0;
                case "advmat_owned": return c != null ? (c.plywoodCount + c.glassCount + c.fabricCount + c.hingesCount) : 0;
                case "bank_used": return (c != null && (c.bankBalance > 0 || c.loanDebt > 0)) ? 1 : 0;
                case "owns_van": return (c != null && c.ownsVan) ? 1 : 0;
                case "van_cargo": return ((trafic != null && trafic.SecuredCargoCount > 0) || (van != null && van.SecuredCargoCount > 0)) ? 1 : 0;
                case "house_level": return c != null ? c.ownedHouseIndex : 0;
                case "save_done": return (save != null && save.SaveCount > 0) ? 1 : 0;
                default: return 0;
            }
        }
    }
}

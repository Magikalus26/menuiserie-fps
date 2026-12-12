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
        public Vector2 silhouettePos; // Coordonnees normalisees (0..1, 0..1) sur la page gauche
        public string[] prerequisites;
        public string goalKey;
        public int targetCount;
        public int fixedCashReward;
        public string fixedBonusLabel;       // Ex: "+1 Contreplaque", "+1 Verre"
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
    /// Catalogue officiel des 5 Chapitres du Quest Book a embranchements.
    /// ZERO validation manuelle ou "always_ready" : chaque quete est strictement cablee
    /// sur une action reelle detectee en jeu via QuestProgressTracker.
    /// </summary>
    public static class QuestBookData
    {
        public static List<QuestChapterDefinition> BuildFullCatalog()
        {
            var chapters = new List<QuestChapterDefinition>(5);

            // =========================================================================
            // CHAPITRE 1 — Installation & Caravane
            // =========================================================================
            var ch1 = new QuestChapterDefinition
            {
                index = 0,
                title = "Ch.1 : Installation & Caravane",
                silhouetteName = "Caravane & Trafic"
            };
            AddQ(ch1, "c1_q1", "1.1", "Eau de la Caravane",
                "Entrez dans votre caravane, prenez le seau (E), remplissez-le au robinet puis versez-le dans le reservoir d'eau (>= 50 %).",
                0.28f, 0.56f, new string[0], "caravan_water_50", 50, 60, "+1 Contreplaque", "plywood");
            AddQ(ch1, "c1_q2", "1.2", "Demarrer le Renault Trafic",
                "Prenez la carte de demarrage du Renault Trafic 2026, inserez-la dans le lecteur du tableau de bord et demarrez le moteur.",
                0.72f, 0.56f, new[] { "c1_q1" }, "trafic_engine_started", 1, 90, "", "");
            chapters.Add(ch1);

            // =========================================================================
            // CHAPITRE 2 — Approvisionnement au Magasin Brico-Materiaux
            // =========================================================================
            var ch2 = new QuestChapterDefinition
            {
                index = 1,
                title = "Ch.2 : Brico-Materiaux",
                silhouetteName = "Cour des Bois"
            };
            AddQ(ch2, "c2_q1", "2.1", "Prendre 2 Planches de Pin",
                "Allez au Magasin Brico-Materiaux (Allee 1) et saisissez 2 planches de Pin en rayon avec E (en main ou chariot).",
                0.20f, 0.56f, new[] { "c1_q2" }, "brico_pick_pine_2", 2, 70, "", "");
            AddQ(ch2, "c2_q2", "2.2", "Scanner & Payer en Caisse",
                "Scannez et reglez reellement vos achats a l'une des 5 caisses automatiques (ou a la borne Drive exterieure).",
                0.50f, 0.56f, new[] { "c2_q1" }, "brico_checkout_paid", 1, 95, "+1 Charnieres", "hinges");
            AddQ(ch2, "c2_q3", "2.3", "Ramener le Bois a l'Atelier",
                "Rapportez physiquement vos planches payees jusqu'a l'interieur de votre Atelier Principal.",
                0.80f, 0.56f, new[] { "c2_q2" }, "brico_return_workshop", 1, 110, "", "");
            chapters.Add(ch2);

            // =========================================================================
            // CHAPITRE 3 — Premiers Pas de Menuisier a l'Atelier
            // =========================================================================
            var ch3 = new QuestChapterDefinition
            {
                index = 2,
                title = "Ch.3 : Premiers Pas Atelier",
                silhouetteName = "Scie & Etabli"
            };
            AddQ(ch3, "c3_q1", "3.1", "Decoupe sur Scie",
                "Usinez et decoupez une planche sur votre Scie sur table ou votre Scie a onglet dans l'atelier.",
                0.28f, 0.56f, new[] { "c2_q3" }, "workshop_cut_plank", 1, 120, "+1 Contreplaque", "plywood");
            AddQ(ch3, "c3_q2", "3.2", "Premier Tabouret en Pin",
                "Assemblez completement votre premier Tabouret en Pin sur l'Etabli avec la colle et les vis.",
                0.72f, 0.56f, new[] { "c3_q1" }, "workshop_assemble_stool", 1, 160, "", "");
            chapters.Add(ch3);

            // =========================================================================
            // CHAPITRE 4 — Vente & Gestion Financiere
            // =========================================================================
            var ch4 = new QuestChapterDefinition
            {
                index = 3,
                title = "Ch.4 : Vente & Finances",
                silhouetteName = "Boutique & Banque"
            };
            AddQ(ch4, "c4_q1", "4.1", "Premiere Vente en Boutique",
                "Exposez votre tabouret sur un podium de votre Boutique attenante et concluez votre premiere vente client.",
                0.28f, 0.56f, new[] { "c3_q2" }, "boutique_first_sale", 1, 200, "+1 Verre", "glass");
            AddQ(ch4, "c4_q2", "4.2", "Banque : ATM & Solde",
                "Allez a la Banque du Village, inserez votre carte dans l'ATM, saisissez votre code PIN a 4 chiffres puis consultez votre solde (G3).",
                0.72f, 0.56f, new[] { "c4_q1" }, "bank_atm_balance", 1, 150, "", "");
            chapters.Add(ch4);

            // =========================================================================
            // CHAPITRE 5 — Expansion & Immobilier (Embranchements)
            // =========================================================================
            var ch5 = new QuestChapterDefinition
            {
                index = 4,
                title = "Ch.5 : Expansion & Maisons",
                silhouetteName = "Machine CNC & Villa"
            };
            // Deux embranchements paralleles debloques apres 4.2 !
            AddQ(ch5, "c5_q1", "5.1", "Machine d'Atelier Avancee",
                "Achetez une machine avancee chez Brico-Materiaux : Degauchisseuse-Raboteuse, Tour a bois ou Fraiseuse CNC.",
                0.30f, 0.72f, new[] { "c4_q2" }, "buy_advanced_machine", 1, 280, "+1 Contreplaque", "plywood");
            AddQ(ch5, "c5_q2", "5.2", "Premiere Maison du Village",
                "Rendez-vous au guichet Cadastre de la Mairie et achetez votre premiere maison : Maison_1_Studio.",
                0.70f, 0.36f, new[] { "c4_q2" }, "buy_maison_1_studio", 1, 450, "+1 Verre", "glass");
            chapters.Add(ch5);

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
            if (q == null) return 0;
            QuestProgressTracker tracker = QuestProgressTracker.Instance;
            if (tracker == null) return 0;
            return tracker.EvaluateGoal(q.goalKey);
        }
    }
}

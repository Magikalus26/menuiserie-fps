using UnityEngine;

namespace MenuiserieFPS
{
    public enum CraftMethodMode
    {
        MachineAtelier = 0, // Scie sur table, Tour a bois, Fraiseuse CNC, Degauchisseuse
        OutilsManuels = 1   // Scie egoine, Rabot a main, Ciseau a bois, Papier de verre
    }

    /// <summary>
    /// Selecteur physique/diegetique sur Atelier_Pupitre_Plan (PupitreMethodSelector) :
    /// - Affiche deux boutons physiques cliquables directement sur le rebord avant du pupitre :
    ///   [ MODE MACHINE ] et [ MODE OUTILS MANUELS ].
    /// - Changer de mode met immediatement a jour :
    ///   1) Les consignes & alerte rouge sur PupitreStepGuideUI,
    ///   2) La surbrillance de l'equipement dans l'atelier (machine vs outil manuel sur etabli),
    ///   3) Le guidage en pointilles rouges sur le bois (RedCutGuideVisualizer).
    /// </summary>
    public class PupitreMethodSelector : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static PupitreMethodSelector Instance { get; private set; }

        public CraftMethodMode CurrentMode { get; private set; } = CraftMethodMode.MachineAtelier;

        public GameObject btnMachineGo { get; private set; }
        public GameObject btnManualGo { get; private set; }
        public GameObject btnUndoPieceGo { get; private set; }

        private Renderer _btnMachineRend;
        private Renderer _btnManualRend;
        private Renderer _btnUndoRend;
        private TextMesh _btnMachineTxt;
        private TextMesh _btnManualTxt;
        private TextMesh _btnUndoTxt;
        private Material _activeMat;
        private Material _inactiveMat;
        private Material _undoMat;
        private bool _buttonsVisible;

        private void Awake()
        {
            Instance = this;
            BuildMethodButtons();
            SetButtonsVisible(false);
            RefreshButtonVisuals();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void SetButtonsVisible(bool visible)
        {
            _buttonsVisible = visible;
            if (btnMachineGo != null) btnMachineGo.SetActive(visible);
            if (btnManualGo != null) btnManualGo.SetActive(visible);
            if (btnUndoPieceGo != null) btnUndoPieceGo.SetActive(visible);
        }

        public void SetMethodMode(CraftMethodMode mode)
        {
            CurrentMode = mode;
            RefreshButtonVisuals();

            ProgressiveFurnitureBuilder.Instance?.OnCraftMethodChanged(mode);
            PupitreStepGuideUI.Instance?.RefreshStepGuide();
            RedCutGuideVisualizer.Instance?.RefreshGuideNow();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.72f);
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "mode_machine")
                return CurrentMode == CraftMethodMode.MachineAtelier
                    ? "[ ACTIF ] MODE MACHINE D'ATELIER"
                    : "PASSER EN [ MODE MACHINE D'ATELIER ] [E]";

            if (actionTag == "mode_manual")
                return CurrentMode == CraftMethodMode.OutilsManuels
                    ? "[ ACTIF ] MODE OUTILS MANUELS"
                    : "PASSER EN [ MODE OUTILS MANUELS ] [E]";

            if (actionTag == "undo_last_piece")
                return "ANNULER LA DERNIERE PIECE POSEE / FIXEE [E]";

            return "CHOISIR MODE MACHINE / OUTILS MANUELS [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (actionTag == "mode_machine")
            {
                SetMethodMode(CraftMethodMode.MachineAtelier);
                return true;
            }
            if (actionTag == "mode_manual")
            {
                SetMethodMode(CraftMethodMode.OutilsManuels);
                return true;
            }
            if (actionTag == "undo_last_piece")
            {
                bool undone = ProgressiveFurnitureBuilder.Instance != null
                    && ProgressiveFurnitureBuilder.Instance.UndoLastPlacedOrFixedPiece();
                if (!undone)
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.55f);
                return true;
            }

            // Bascule par defaut
            SetMethodMode(CurrentMode == CraftMethodMode.MachineAtelier
                ? CraftMethodMode.OutilsManuels
                : CraftMethodMode.MachineAtelier);
            return true;
        }

        /// <summary>
        /// Retourne l'outil manuel recommande pour faconner une etape en [ MODE OUTILS MANUELS ].
        /// </summary>
        public static WorkshopToolType GetRecommendedManualToolForStep(FurniturePartRequirement step)
        {
            string m = step.RecommendedMachine ?? "";
            if (m == "Raboteuse") return WorkshopToolType.RabotBois;
            if (m == "TourABois" || m == "FraiseuseCNC") return WorkshopToolType.CiseauBois;
            return WorkshopToolType.ScieAMain;
        }

        private void BuildMethodButtons()
        {
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _activeMat = new Material(lit) { name = "Mat_MethodBtn_Active", enableInstancing = true };
            _activeMat.SetColor("_BaseColor", new Color(0.14f, 0.78f, 0.36f));
            _activeMat.EnableKeyword("_EMISSION");
            _activeMat.SetColor("_EmissionColor", new Color(0.10f, 0.55f, 0.24f));

            _inactiveMat = new Material(lit) { name = "Mat_MethodBtn_Inactive", enableInstancing = true };
            _inactiveMat.SetColor("_BaseColor", new Color(0.16f, 0.22f, 0.32f));

            _undoMat = new Material(lit) { name = "Mat_MethodBtn_Undo", enableInstancing = true };
            _undoMat.SetColor("_BaseColor", new Color(0.76f, 0.22f, 0.14f));
            _undoMat.EnableKeyword("_EMISSION");
            _undoMat.SetColor("_EmissionColor", new Color(0.45f, 0.10f, 0.06f));

            // Deux gros boutons physiques bien lisibles sur le rebord inferieur incline du pupitre (+Z local = face joueur)
            btnMachineGo = CreatePhysicalMethodButton(
                "Btn_Pupitre_Mode_Machine",
                new Vector3(0.19f, 0.962f, 0.285f),
                "mode_machine",
                "MODE MACHINE",
                out _btnMachineRend,
                out _btnMachineTxt);

            btnManualGo = CreatePhysicalMethodButton(
                "Btn_Pupitre_Mode_Manuel",
                new Vector3(-0.19f, 0.962f, 0.285f),
                "mode_manual",
                "MODE OUTILS MANUELS",
                out _btnManualRend,
                out _btnManualTxt);

            // Bouton physique "ANNULER LA DERNIERE PIECE" juste sous les boutons de mode sur le rebord du pupitre
            btnUndoPieceGo = CreatePhysicalMethodButton(
                "Btn_Pupitre_Annuler_Piece",
                new Vector3(0f, 0.916f, 0.375f),
                "undo_last_piece",
                "ANNULER DERNIERE PIECE",
                out _btnUndoRend,
                out _btnUndoTxt);
            if (btnUndoPieceGo != null)
            {
                btnUndoPieceGo.transform.localScale = new Vector3(0.48f, 0.036f, 0.088f);
                if (_btnUndoTxt != null)
                    _btnUndoTxt.transform.localScale = new Vector3(1f / 0.48f, 1f / 0.088f, 1f / 0.036f);
                if (_btnUndoRend != null)
                    _btnUndoRend.sharedMaterial = _undoMat;
            }
        }

        private GameObject CreatePhysicalMethodButton(
            string name, Vector3 localPos, string actionTag, string label,
            out Renderer rend, out TextMesh tm)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = name;
            go.transform.SetParent(transform, false);
            go.transform.localPosition = localPos;
            go.transform.localRotation = Quaternion.Euler(22f, 0f, 0f);
            go.transform.localScale = new Vector3(0.34f, 0.036f, 0.095f);

            BoxCollider bc = go.GetComponent<BoxCollider>();
            bc.size = new Vector3(1.06f, 1.80f, 1.25f);

            rend = go.GetComponent<Renderer>();
            rend.sharedMaterial = _inactiveMat;

            MachineButtonProxy proxy = go.AddComponent<MachineButtonProxy>();
            proxy.targetMachine = this;
            proxy.actionTag = actionTag;

            GameObject txtGo = new GameObject("Label");
            txtGo.transform.SetParent(go.transform, false);
            txtGo.transform.localPosition = new Vector3(0f, 0.56f, 0f);
            txtGo.transform.localRotation = Quaternion.Euler(90f, 180f, 0f);
            txtGo.transform.localScale = new Vector3(1f / 0.34f, 1f / 0.095f, 1f / 0.036f);

            tm = txtGo.AddComponent<TextMesh>();
            tm.text = label;
            tm.fontSize = 36;
            tm.characterSize = 0.0056f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontStyle = FontStyle.Bold;
            tm.color = Color.white;

            return go;
        }

        private void RefreshButtonVisuals()
        {
            bool isMachine = CurrentMode == CraftMethodMode.MachineAtelier;
            if (_btnMachineRend != null) _btnMachineRend.sharedMaterial = isMachine ? _activeMat : _inactiveMat;
            if (_btnManualRend != null)  _btnManualRend.sharedMaterial  = !isMachine ? _activeMat : _inactiveMat;
            if (_btnMachineTxt != null)  _btnMachineTxt.text = isMachine ? "[*] MODE MACHINE" : "MODE MACHINE";
            if (_btnManualTxt != null)   _btnManualTxt.text  = !isMachine ? "[*] OUTILS MANUELS" : "OUTILS MANUELS";
        }
    }
}

using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Projette directement SUR le morceau de bois tenu en main (ou pose pres d'une machine / etabli)
    /// le guidage de taille en surbrillance issu du plan pose sur Atelier_Pupitre_Plan :
    /// - Zone VERTE cible : dimensions exactes de la piece a obtenir.
    /// - Zone ROUGE / DOREE a retirer : exces a scier / raboter / cisailler librement.
    /// - Validation visuelle & sonore "Piece conforme ✓" des que la decoupe correspond a la silhouette verte!
    /// Zero allocation par frame -> 60 FPS iPhone 16e.
    /// </summary>
    public class WoodCarvingGuideOverlay : MonoBehaviour
    {
        public bool IsGuideVisible { get; private set; }
        public bool IsPieceConforming { get; private set; }
        public string ActiveTargetPartLabel { get; private set; } = "";

        private RealWoodCarvingMesh _carving;
        private WoodCraftPiece _piece;
        private GameObject _greenTargetBox;
        private GameObject _redExcessBox;
        private TextMesh _conformanceBadge;
        private Vector3 _targetNormMin = new Vector3(0.0f, 0.0f, 0.0f);
        private Vector3 _targetNormMax = new Vector3(0.55f, 1.0f, 1.0f);

        private static Material s_greenMat;
        private static Material s_redGoldMat;
        private static Material s_validMat;

        private void Awake()
        {
            _carving = GetComponent<RealWoodCarvingMesh>();
            _piece = GetComponent<WoodCraftPiece>();
        }

        public void ShowGuideForSlot(FurnitureBlueprintDef blueprint, int slotIndex)
        {
            if (blueprint == null || slotIndex < 0 || slotIndex >= blueprint.Parts.Length)
            {
                HideGuide();
                return;
            }

            if (_carving == null) _carving = GetComponent<RealWoodCarvingMesh>();
            if (_piece == null) _piece = GetComponent<WoodCraftPiece>();
            if (_piece != null && _piece.Data != null && _piece.Data.species == WoodSpecies.Verre)
            {
                HideGuide();
                return;
            }

            FurniturePartRequirement req = blueprint.Parts[slotIndex];
            ActiveTargetPartLabel = req.Label;

            // Definit le volume cible normalise (0..1) selon la categorie de piece du plan
            switch (req.Category)
            {
                case CraftPartCategory.PoutreOuPied:
                    _targetNormMin = new Vector3(0.0f, 0.0f, 0.0f);
                    _targetNormMax = new Vector3(0.50f, 1.0f, 0.75f); // Couper a mi-longueur / affiner
                    break;
                case CraftPartCategory.TraverseOuLatte:
                    _targetNormMin = new Vector3(0.0f, 0.0f, 0.0f);
                    _targetNormMax = new Vector3(0.58f, 0.70f, 1.0f); // Couper longueur + raboter epaisseur
                    break;
                case CraftPartCategory.PieceTournee:
                    _targetNormMin = new Vector3(0.0f, 0.15f, 0.15f);
                    _targetNormMax = new Vector3(0.65f, 0.85f, 0.85f); // Tourner cylindrique
                    break;
                default: // Planche / Panneau / Tablette
                    _targetNormMin = new Vector3(0.0f, 0.0f, 0.0f);
                    _targetNormMax = new Vector3(0.66f, 1.0f, 1.0f); // Couper au trait vert (2/3)
                    break;
            }

            EnsureVisualObjects();
            IsGuideVisible = true;
            RefreshConformanceVisual();
        }

        public void HideGuide()
        {
            IsGuideVisible = false;
            if (_greenTargetBox != null) _greenTargetBox.SetActive(false);
            if (_redExcessBox != null) _redExcessBox.SetActive(false);
            if (_conformanceBadge != null) _conformanceBadge.gameObject.SetActive(false);
        }

        public void RefreshConformanceVisual()
        {
            if (!IsGuideVisible) return;
            EnsureVisualObjects();

            float score = _carving != null ? _carving.EvaluateBlueprintConformance(_targetNormMin, _targetNormMax) : 0.5f;
            IsPieceConforming = _carving != null && _carving.IsBlueprintConforming;

            BoxCollider bc = GetComponent<BoxCollider>();
            Vector3 fullSize = bc != null ? bc.size : new Vector3(1.0f, 0.04f, 0.16f);
            Vector3 fullMin = (bc != null ? bc.center : Vector3.zero) - fullSize * 0.5f;

            Vector3 tMin = fullMin + Vector3.Scale(_targetNormMin, fullSize);
            Vector3 tMax = fullMin + Vector3.Scale(_targetNormMax, fullSize);
            Vector3 tCenter = (tMin + tMax) * 0.5f;
            Vector3 tSize = (tMax - tMin) + new Vector3(0.008f, 0.010f, 0.008f);

            // 1. Silhouette VERTE cible directement sur le morceau de bois
            _greenTargetBox.SetActive(true);
            _greenTargetBox.transform.localPosition = tCenter;
            _greenTargetBox.transform.localScale = tSize;
            _greenTargetBox.GetComponent<Renderer>().sharedMaterial = IsPieceConforming ? s_validMat : s_greenMat;

            // 2. Zone ROUGE/DOREE a retirer (masquee automatiquement des que la piece est conforme!)
            bool hasExcess = !IsPieceConforming && _targetNormMax.x < 0.95f;
            _redExcessBox.SetActive(hasExcess);
            if (hasExcess)
            {
                Vector3 eMin = new Vector3(tMax.x, fullMin.y, fullMin.z);
                Vector3 eMax = fullMin + fullSize;
                _redExcessBox.transform.localPosition = (eMin + eMax) * 0.5f;
                _redExcessBox.transform.localScale = Vector3.Max(eMax - eMin, new Vector3(0.02f, 0.02f, 0.02f)) + new Vector3(0.006f, 0.012f, 0.006f);
                _redExcessBox.GetComponent<Renderer>().sharedMaterial = s_redGoldMat;
            }

            // 3. Badge diegetique discret au-dessus de la piece
            _conformanceBadge.gameObject.SetActive(true);
            _conformanceBadge.transform.localPosition = new Vector3(0f, fullSize.y * 0.5f + 0.09f, 0f);
            if (IsPieceConforming)
            {
                _conformanceBadge.color = new Color(0.25f, 1.0f, 0.45f, 1f);
                _conformanceBadge.text = $"PIECE CONFORME ✓ ({ActiveTargetPartLabel})";
            }
            else
            {
                _conformanceBadge.color = new Color(1.0f, 0.78f, 0.25f, 1f);
                _conformanceBadge.text = $"TAILLER ZONE ROUGE -> {ActiveTargetPartLabel} ({Mathf.RoundToInt(score * 100f)}%)";
            }
        }

        private void EnsureVisualObjects()
        {
            if (s_greenMat == null)
            {
                Shader sh = Shader.Find("MenuiserieFPS/BlueprintHaloMobile") ?? Shader.Find("Universal Render Pipeline/Unlit");
                s_greenMat = new Material(sh) { name = "Mat_CarveTargetGreen", enableInstancing = true };
                s_greenMat.SetColor("_BaseColor", new Color(0.18f, 0.96f, 0.42f, 0.38f));

                s_validMat = new Material(sh) { name = "Mat_CarveTargetValid", enableInstancing = true };
                s_validMat.SetColor("_BaseColor", new Color(0.15f, 1.0f, 0.55f, 0.58f));

                s_redGoldMat = new Material(sh) { name = "Mat_CarveExcessRedGold", enableInstancing = true };
                s_redGoldMat.SetColor("_BaseColor", new Color(1.0f, 0.30f, 0.12f, 0.46f));
            }

            if (_greenTargetBox == null)
            {
                _greenTargetBox = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _greenTargetBox.name = "CarvingGuide_GreenTarget";
                Destroy(_greenTargetBox.GetComponent<Collider>());
                _greenTargetBox.transform.SetParent(transform, false);
            }

            if (_redExcessBox == null)
            {
                _redExcessBox = GameObject.CreatePrimitive(PrimitiveType.Cube);
                _redExcessBox.name = "CarvingGuide_RedExcess";
                Destroy(_redExcessBox.GetComponent<Collider>());
                _redExcessBox.transform.SetParent(transform, false);
            }

            if (_conformanceBadge == null)
            {
                GameObject badgeGo = new GameObject("CarvingGuide_Badge");
                badgeGo.transform.SetParent(transform, false);
                _conformanceBadge = badgeGo.AddComponent<TextMesh>();
                _conformanceBadge.fontSize = 36;
                _conformanceBadge.characterSize = 0.0048f;
                _conformanceBadge.anchor = TextAnchor.MiddleCenter;
                _conformanceBadge.alignment = TextAlignment.Center;
                _conformanceBadge.fontStyle = FontStyle.Bold;
            }
        }
    }
}

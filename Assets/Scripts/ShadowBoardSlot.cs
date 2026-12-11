using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Emplacement mural Shadow Board sur Panneaux_Muraux_Metal (XS, S, M, L, XL).
    /// - Affiche une silhouette fantome discrete de l'outil/consommable attendu quand l'emplacement est vide.
    /// - Oriente automatiquement l'outil selon les regles d'atelier (ex: visseuse tete vers le bas, marteau vertical).
    /// - Compatible PC clic, iPhone 16e tap contextuel et DualSense R2.
    /// </summary>
    public class ShadowBoardSlot : MonoBehaviour, IWorkshopMachineInteractable
    {
        [Header("Configuration Shadow Board")]
        public string slotDisplayName = "Outil";
        public WorkshopToolType expectedToolType = WorkshopToolType.None;
        public string expectedConsumableName = ""; // ex: "Boite_Vis", "Boite_Clous", "Pot_Vernis"
        public Transform mountPoint;

        public bool IsOccupied { get; private set; }
        public GameObject DockedObject { get; private set; }

        private GameObject _silhouetteVisual;
        private static Material _shadowMaterial;

        private void Awake()
        {
            if (mountPoint == null) mountPoint = transform;
            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
        }

        /// <summary>
        /// Genere la silhouette fantome a partir du maillage reel de l'objet attendu (sans collider ni ombre).
        /// </summary>
        public void BuildSilhouetteFromObject(GameObject sourceObj)
        {
            if (sourceObj == null || _silhouetteVisual != null) return;

            _silhouetteVisual = new GameObject($"Silhouette_{slotDisplayName}");
            _silhouetteVisual.transform.SetParent(mountPoint, false);
            _silhouetteVisual.transform.localPosition = Vector3.zero;
            _silhouetteVisual.transform.localRotation = Quaternion.identity;

            MeshFilter[] filters = sourceObj.GetComponentsInChildren<MeshFilter>(true);
            Matrix4x4 invRoot = sourceObj.transform.worldToLocalMatrix;

            for (int i = 0; i < filters.Length; i++)
            {
                MeshFilter mf = filters[i];
                if (mf == null || mf.sharedMesh == null) continue;

                GameObject part = new GameObject($"Part_{i}");
                part.transform.SetParent(_silhouetteVisual.transform, false);
                Matrix4x4 rel = invRoot * mf.transform.localToWorldMatrix;
                part.transform.localPosition = rel.GetColumn(3);
                part.transform.localRotation = rel.rotation;
                part.transform.localScale = rel.lossyScale;

                MeshFilter dstMf = part.AddComponent<MeshFilter>();
                dstMf.sharedMesh = mf.sharedMesh;

                MeshRenderer dstMr = part.AddComponent<MeshRenderer>();
                dstMr.sharedMaterial = GetShadowBoardMaterial();
                dstMr.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;
                dstMr.receiveShadows = false;
            }

            _silhouetteVisual.SetActive(!IsOccupied);
        }

        public void RegisterInitiallyDocked(GameObject obj)
        {
            DockedObject = obj;
            IsOccupied = obj != null;
            if (obj != null)
            {
                obj.transform.SetPositionAndRotation(mountPoint.position, mountPoint.rotation);
                Rigidbody rb = obj.GetComponent<Rigidbody>();
                if (rb != null)
                {
                    rb.isKinematic = true;
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                }
            }
            UpdateSilhouetteVisibility();
        }

        public void SetOccupied(bool occupied, GameObject obj = null)
        {
            IsOccupied = occupied;
            DockedObject = occupied ? obj : null;
            UpdateSilhouetteVisibility();
        }

        private void UpdateSilhouetteVisibility()
        {
            if (_silhouetteVisual != null)
                _silhouetteVisual.SetActive(!IsOccupied);
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (!IsOccupied)
                return $"RANGER {slotDisplayName.ToUpper()} (E / A)";
            return $"PRENDRE {slotDisplayName.ToUpper()} (E)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null) return false;

            // 1. Si l'emplacement attend un PowerDrillTool
            if (expectedToolType != WorkshopToolType.None)
            {
                if (!IsOccupied && player.EquippedTool != null && player.EquippedTool.toolType == expectedToolType)
                {
                    player.DockEquippedToolOnSlot(this);
                    return true;
                }
                if (IsOccupied && DockedObject != null)
                {
                    PowerDrillTool dockedTool = DockedObject.GetComponent<PowerDrillTool>();
                    if (dockedTool != null)
                        return player.TryPickUpTool(dockedTool);
                }
                return false;
            }

            // 2. Si l'emplacement attend un consommable (Boite_Vis, Boite_Clous, Pot_Vernis)
            if (!string.IsNullOrEmpty(expectedConsumableName))
            {
                if (!IsOccupied && player.HeldObject != null && player.HeldObject.name.Contains(expectedConsumableName))
                {
                    GameObject item = player.HeldObject;
                    player.ReleaseHeldObject();
                    RegisterInitiallyDocked(item);
                    AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, mountPoint.position, 0.65f);
                    return true;
                }
            }

            return false;
        }

        private static Material GetShadowBoardMaterial()
        {
            if (_shadowMaterial != null) return _shadowMaterial;
            Shader lit = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
            _shadowMaterial = new Material(lit)
            {
                name = "Mat_ShadowBoard_Silhouette",
                enableInstancing = true
            };
            // Silhouette opaque-sombre mate a tres faible cout GPU (zero transparence lourde sur iPhone 16e)
            _shadowMaterial.SetColor("_BaseColor", new Color(0.11f, 0.13f, 0.15f, 1f));
            _shadowMaterial.SetFloat("_Smoothness", 0.08f);
            _shadowMaterial.EnableKeyword("_EMISSION");
            _shadowMaterial.SetColor("_EmissionColor", new Color(0.06f, 0.09f, 0.11f, 1f));
            return _shadowMaterial;
        }
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    public enum FurnitureRecipeType
    {
        Tabouret = 0,
        TableBasseSculptee = 1,
        CommodeEtagereMassive = 2
    }

    /// <summary>
    /// Plan d'assemblage multi-recettes :
    /// 1) Tabouret simple : 2 Demi_Planche + 4 Demi_Poutre (120 EUR base)
    /// 2) Table Basse Sculptee : 1 Panneau_Large (CNC + ponce) + 4 Pied_Tourne_Rond (280 EUR base)
    /// 3) Commode / Etagere Massive : 3 Planche_Longue + 2 Poutre_Carree rabotees & percees (340 EUR base)
    ///
    /// Applique les multiplicateurs d'Essence (Pin x1 -> Noyer x2.5) et d'Etat (Brut -> Ponce)
    /// puis fusionne automatiquement tous les meshes via Mesh.CombineMeshes en 1 seul MeshRenderer.
    /// </summary>
    public class StoolAssembly : MonoBehaviour
    {
        public static readonly List<StoolAssembly> ActiveAssemblies = new List<StoolAssembly>();

        public struct SlotDefinition
        {
            public WoodPieceType RequiredType;
            public Vector3 LocalPos;
            public Quaternion LocalRot;
            public Vector3[] SocketLocalPositions;
        }

        // --- RECETTE 1 : TABOURET (6 pieces) ---
        public static readonly SlotDefinition[] TabouretSlots = new SlotDefinition[]
        {
            new SlotDefinition { RequiredType = WoodPieceType.DemiPlanche, LocalPos = new Vector3(0f, 0f, -0.076f), LocalRot = Quaternion.identity, SocketLocalPositions = new Vector3[0] },
            new SlotDefinition { RequiredType = WoodPieceType.DemiPlanche, LocalPos = new Vector3(0f, 0f,  0.076f), LocalRot = Quaternion.identity, SocketLocalPositions = new[] { new Vector3(-0.14f, 0.015f, 0f), new Vector3(0.14f, 0.015f, 0f) } },
            new SlotDefinition { RequiredType = WoodPieceType.DemiPoutre,  LocalPos = new Vector3(-0.22f, -0.315f, -0.09f), LocalRot = Quaternion.Euler(0f, 0f, 90f), SocketLocalPositions = new[] { new Vector3(-0.24f, 0.015f, -0.09f), new Vector3(-0.20f, 0.015f, -0.09f) } },
            new SlotDefinition { RequiredType = WoodPieceType.DemiPoutre,  LocalPos = new Vector3( 0.22f, -0.315f, -0.09f), LocalRot = Quaternion.Euler(0f, 0f, 90f), SocketLocalPositions = new[] { new Vector3( 0.20f, 0.015f, -0.09f), new Vector3( 0.24f, 0.015f, -0.09f) } },
            new SlotDefinition { RequiredType = WoodPieceType.DemiPoutre,  LocalPos = new Vector3(-0.22f, -0.315f,  0.09f), LocalRot = Quaternion.Euler(0f, 0f, 90f), SocketLocalPositions = new[] { new Vector3(-0.24f, 0.015f,  0.09f), new Vector3(-0.20f, 0.015f,  0.09f) } },
            new SlotDefinition { RequiredType = WoodPieceType.DemiPoutre,  LocalPos = new Vector3( 0.22f, -0.315f,  0.09f), LocalRot = Quaternion.Euler(0f, 0f, 90f), SocketLocalPositions = new[] { new Vector3( 0.20f, 0.015f,  0.09f), new Vector3( 0.24f, 0.015f,  0.09f) } }
        };

        // --- RECETTE 2 : TABLE BASSE SCULPTEE (1 Panneau_Large + 4 Pied_Tourne_Rond) ---
        public static readonly SlotDefinition[] TableBasseSlots = new SlotDefinition[]
        {
            new SlotDefinition { RequiredType = WoodPieceType.PanneauLarge,   LocalPos = Vector3.zero, LocalRot = Quaternion.identity, SocketLocalPositions = new Vector3[0] },
            new SlotDefinition { RequiredType = WoodPieceType.PiedTourneRond, LocalPos = new Vector3(-0.30f, -0.39f, -0.21f), LocalRot = Quaternion.identity, SocketLocalPositions = new[] { new Vector3(-0.32f, 0.015f, -0.21f), new Vector3(-0.28f, 0.015f, -0.21f) } },
            new SlotDefinition { RequiredType = WoodPieceType.PiedTourneRond, LocalPos = new Vector3( 0.30f, -0.39f, -0.21f), LocalRot = Quaternion.identity, SocketLocalPositions = new[] { new Vector3( 0.28f, 0.015f, -0.21f), new Vector3( 0.32f, 0.015f, -0.21f) } },
            new SlotDefinition { RequiredType = WoodPieceType.PiedTourneRond, LocalPos = new Vector3(-0.30f, -0.39f,  0.21f), LocalRot = Quaternion.identity, SocketLocalPositions = new[] { new Vector3(-0.32f, 0.015f,  0.21f), new Vector3(-0.28f, 0.015f,  0.21f) } },
            new SlotDefinition { RequiredType = WoodPieceType.PiedTourneRond, LocalPos = new Vector3( 0.30f, -0.39f,  0.21f), LocalRot = Quaternion.identity, SocketLocalPositions = new[] { new Vector3( 0.28f, 0.015f,  0.21f), new Vector3( 0.32f, 0.015f,  0.21f) } }
        };

        // --- RECETTE 3 : COMMODE / ETAGERE MASSIVE (3 Planche_Longue + 2 Poutre_Carree) ---
        public static readonly SlotDefinition[] CommodeSlots = new SlotDefinition[]
        {
            // Etagere inferieure (ancre)
            new SlotDefinition { RequiredType = WoodPieceType.PlancheLongue, LocalPos = Vector3.zero, LocalRot = Quaternion.identity, SocketLocalPositions = new Vector3[0] },
            // Montant gauche (Poutre_Carree verticale 1.20m)
            new SlotDefinition { RequiredType = WoodPieceType.PoutreCarree,  LocalPos = new Vector3(-0.52f, 0.615f, 0f), LocalRot = Quaternion.Euler(0f, 0f, 90f), SocketLocalPositions = new[] { new Vector3(-0.52f, 0.015f, -0.03f), new Vector3(-0.52f, 0.015f, 0.03f) } },
            // Montant droit (Poutre_Carree verticale 1.20m)
            new SlotDefinition { RequiredType = WoodPieceType.PoutreCarree,  LocalPos = new Vector3( 0.52f, 0.615f, 0f), LocalRot = Quaternion.Euler(0f, 0f, 90f), SocketLocalPositions = new[] { new Vector3( 0.52f, 0.015f, -0.03f), new Vector3( 0.52f, 0.015f, 0.03f) } },
            // Etagere centrale
            new SlotDefinition { RequiredType = WoodPieceType.PlancheLongue, LocalPos = new Vector3(0f, 0.60f, 0f), LocalRot = Quaternion.identity, SocketLocalPositions = new[] { new Vector3(-0.52f, 0.615f, 0f), new Vector3(0.52f, 0.615f, 0f) } },
            // Plateau superieur
            new SlotDefinition { RequiredType = WoodPieceType.PlancheLongue, LocalPos = new Vector3(0f, 1.23f, 0f), LocalRot = Quaternion.identity, SocketLocalPositions = new[] { new Vector3(-0.52f, 1.245f, 0f), new Vector3(0.52f, 1.245f, 0f) } }
        };

        public static SlotDefinition[] GetSlots(FurnitureRecipeType recipe)
        {
            switch (recipe)
            {
                case FurnitureRecipeType.TableBasseSculptee: return TableBasseSlots;
                case FurnitureRecipeType.CommodeEtagereMassive: return CommodeSlots;
                default: return TabouretSlots;
            }
        }

        public FurnitureRecipeType RecipeType { get; private set; } = FurnitureRecipeType.Tabouret;
        public bool IsCompleted { get; private set; }
        public bool IsMeshCombined { get; private set; }

        private WoodCraftPiece[] _placedPieces;
        private readonly List<ScrewSocket> _sockets = new List<ScrewSocket>();
        private GameObject _screwPrefab;
        private bool _liftedForLegs;

        public int PlacedPieceCount
        {
            get
            {
                if (_placedPieces == null) return 0;
                int count = 0;
                for (int i = 0; i < _placedPieces.Length; i++)
                    if (_placedPieces[i] != null) count++;
                return count;
            }
        }

        public int DrivenScrewCount
        {
            get
            {
                int count = 0;
                for (int i = 0; i < _sockets.Count; i++)
                    if (_sockets[i] != null && _sockets[i].IsDriven) count++;
                return count;
            }
        }

        public int TotalSocketCount => _sockets.Count;

        private void OnEnable()
        {
            if (!ActiveAssemblies.Contains(this))
                ActiveAssemblies.Add(this);
        }

        private void OnDisable()
        {
            ActiveAssemblies.Remove(this);
        }

        public static bool TryResolveRecipeFromPair(
            WoodCraftPiece anchor, WoodCraftPiece incoming,
            out FurnitureRecipeType recipe, out int targetSlot)
        {
            recipe = FurnitureRecipeType.Tabouret;
            targetSlot = -1;

            // 1. Tabouret : ancre = DemiPlanche, ajout = DemiPlanche (slot 1) ou DemiPoutre (slot 2)
            if (anchor.pieceType == WoodPieceType.DemiPlanche &&
                (incoming.pieceType == WoodPieceType.DemiPlanche || incoming.pieceType == WoodPieceType.DemiPoutre))
            {
                recipe = FurnitureRecipeType.Tabouret;
                targetSlot = incoming.pieceType == WoodPieceType.DemiPlanche ? 1 : 2;
                return true;
            }

            // 2. Table Basse Sculptee : ancre = PanneauLarge, ajout = PiedTourneRond (slot 1)
            if (anchor.pieceType == WoodPieceType.PanneauLarge && incoming.pieceType == WoodPieceType.PiedTourneRond)
            {
                recipe = FurnitureRecipeType.TableBasseSculptee;
                targetSlot = 1;
                return true;
            }

            // 3. Commode / Etagere Massive : ancre = PlancheLongue, ajout = PoutreCarree (slot 1) ou PlancheLongue (slot 3)
            if (anchor.pieceType == WoodPieceType.PlancheLongue &&
                (incoming.pieceType == WoodPieceType.PoutreCarree || incoming.pieceType == WoodPieceType.PlancheLongue))
            {
                if (!PassesMassiveWoodDrillCheck(anchor) || !PassesMassiveWoodDrillCheck(incoming))
                    return false;

                recipe = FurnitureRecipeType.CommodeEtagereMassive;
                targetSlot = incoming.pieceType == WoodPieceType.PoutreCarree ? 1 : 3;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Les pieces massives en bois dur (Chene, Erable, Noyer) pour la Commode doivent
        /// d'abord etre percees a la perceuse a colonne.
        /// </summary>
        public static bool PassesMassiveWoodDrillCheck(WoodCraftPiece piece)
        {
            if (piece == null) return false;
            WoodData d = piece.Data ?? piece.GetComponent<WoodData>();
            if (d == null) return true;
            if (d.RequiresDrillPress && !d.isDrilled) return false;
            return true;
        }

        public static void ComputeSlotTransformFromAnchor(
            FurnitureRecipeType recipe, Vector3 anchorPos, Quaternion anchorRot, int slotIndex,
            out Vector3 worldPos, out Quaternion worldRot)
        {
            SlotDefinition[] slots = GetSlots(recipe);
            Quaternion flatRot = Quaternion.Euler(0f, anchorRot.eulerAngles.y, 0f);
            Vector3 rootPos = anchorPos - flatRot * slots[0].LocalPos;
            worldPos = rootPos + flatRot * slots[slotIndex].LocalPos;
            worldRot = flatRot * slots[slotIndex].LocalRot;
        }

        public static StoolAssembly CreateFromAnchor(WoodCraftPiece anchorPiece, GameObject screwPrefab)
        {
            return CreateFromAnchor(anchorPiece, FurnitureRecipeType.Tabouret, screwPrefab);
        }

        public static StoolAssembly CreateFromAnchor(WoodCraftPiece anchorPiece, FurnitureRecipeType recipe, GameObject screwPrefab)
        {
            SlotDefinition[] slots = GetSlots(recipe);
            Quaternion flatRot = Quaternion.Euler(0f, anchorPiece.transform.eulerAngles.y, 0f);
            Vector3 rootPos = anchorPiece.transform.position - flatRot * slots[0].LocalPos;

            string rootName = recipe == FurnitureRecipeType.TableBasseSculptee
                ? "Assemblage_TableBasse"
                : (recipe == FurnitureRecipeType.CommodeEtagereMassive ? "Assemblage_Commode" : "Assemblage_Tabouret");

            GameObject root = new GameObject(rootName);
            root.transform.SetPositionAndRotation(rootPos, flatRot);

            StoolAssembly assembly = root.AddComponent<StoolAssembly>();
            assembly.RecipeType = recipe;
            assembly._placedPieces = new WoodCraftPiece[slots.Length];
            assembly._screwPrefab = screwPrefab;
            assembly.AttachPiece(anchorPiece, 0);
            return assembly;
        }

        public bool TryFindBestOpenSlot(
            WoodCraftPiece piece, Vector3 probePos, float maxDist,
            out int bestSlot, out Vector3 bestPos, out Quaternion bestRot, out float bestDistance)
        {
            bestSlot = -1;
            bestPos = Vector3.zero;
            bestRot = Quaternion.identity;
            bestDistance = maxDist;

            if (RecipeType == FurnitureRecipeType.CommodeEtagereMassive && !PassesMassiveWoodDrillCheck(piece))
                return false;

            SlotDefinition[] slots = GetSlots(RecipeType);
            for (int i = 0; i < slots.Length; i++)
            {
                if (_placedPieces[i] != null) continue;
                if (slots[i].RequiredType != piece.pieceType) continue;

                Vector3 slotWorldPos = transform.TransformPoint(slots[i].LocalPos);
                if (!_liftedForLegs && (piece.pieceType == WoodPieceType.DemiPoutre || piece.pieceType == WoodPieceType.PiedTourneRond))
                {
                    float lift = RecipeType == FurnitureRecipeType.TableBasseSculptee ? 0.75f : 0.60f;
                    slotWorldPos += Vector3.up * lift;
                }

                float d = Vector3.Distance(probePos, slotWorldPos);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    bestSlot = i;
                    bestPos = slotWorldPos;
                    bestRot = transform.rotation * slots[i].LocalRot;
                }
            }

            return bestSlot >= 0;
        }

        public bool AttachPiece(WoodCraftPiece piece, int slotIndex)
        {
            SlotDefinition[] slots = GetSlots(RecipeType);
            if (_placedPieces == null)
                _placedPieces = new WoodCraftPiece[slots.Length];

            if (IsCompleted || slotIndex < 0 || slotIndex >= slots.Length) return false;
            if (_placedPieces[slotIndex] != null) return false;
            if (piece.pieceType != slots[slotIndex].RequiredType) return false;

            if (!_liftedForLegs && (piece.pieceType == WoodPieceType.DemiPoutre || piece.pieceType == WoodPieceType.PiedTourneRond))
            {
                _liftedForLegs = true;
                float lift = RecipeType == FurnitureRecipeType.TableBasseSculptee ? 0.75f : 0.60f;
                transform.position += Vector3.up * lift;
            }

            _placedPieces[slotIndex] = piece;
            piece.CurrentAssembly = this;
            piece.AssignedSlotIndex = slotIndex;

            if (piece.Rb != null)
            {
                piece.Rb.isKinematic = true;
                piece.Rb.linearVelocity = Vector3.zero;
                piece.Rb.angularVelocity = Vector3.zero;
            }

            piece.transform.SetParent(transform, true);
            piece.transform.localPosition = slots[slotIndex].LocalPos;
            piece.transform.localRotation = slots[slotIndex].LocalRot;

            WoodData pieceData = piece.Data ?? piece.GetComponent<WoodData>();
            bool requiresPreDrill = pieceData != null && pieceData.IsHardwoodPiece;
            bool alreadyDrilled = pieceData != null && pieceData.isDrilled;

            Vector3[] socketPositions = slots[slotIndex].SocketLocalPositions;
            for (int i = 0; i < socketPositions.Length; i++)
            {
                GameObject sockObj = new GameObject($"ScrewSocket_{slotIndex}_{i}");
                sockObj.transform.SetParent(transform, false);
                sockObj.transform.localPosition = socketPositions[i];
                sockObj.transform.localRotation = Quaternion.identity;

                ScrewSocket socket = sockObj.AddComponent<ScrewSocket>();
                socket.Initialize(this, _screwPrefab, requiresPreDrill, alreadyDrilled);
                _sockets.Add(socket);
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, piece.transform.position, 0.75f);
            return true;
        }

        public void OnScrewDriven()
        {
            SlotDefinition[] slots = GetSlots(RecipeType);
            if (IsCompleted) return;
            if (PlacedPieceCount < slots.Length) return;
            if (_sockets.Count == 0 || DrivenScrewCount < _sockets.Count) return;

            CompleteFurniture();
        }

        private void CompleteFurniture()
        {
            IsCompleted = true;

            // Calcul dynamique du prix final selon la recette, les Essences (x1 -> x2.5) et les Etats (Brut -> Ponce)
            float basePrice = RecipeType == FurnitureRecipeType.TableBasseSculptee
                ? 280f
                : (RecipeType == FurnitureRecipeType.CommodeEtagereMassive ? 340f : 120f);

            float avgMult = 0f;
            int count = 0;
            int sandedCount = 0;
            for (int i = 0; i < _placedPieces.Length; i++)
            {
                if (_placedPieces[i] == null) continue;
                WoodData wd = _placedPieces[i].Data ?? _placedPieces[i].GetComponent<WoodData>();
                avgMult += wd != null ? wd.ComputeTotalMultiplier() : 1.0f;
                if (wd != null && (wd.isSanded || (int)wd.state >= (int)WoodState.Ponce))
                    sandedCount++;
                count++;
            }
            if (count > 0) avgMult /= count;
            else avgMult = 1f;
            bool properlySanded = count > 0 && sandedCount > 0;

            int finalSaleValue = Mathf.RoundToInt(basePrice * avgMult / 5f) * 5;

            string finishedName = RecipeType == FurnitureRecipeType.TableBasseSculptee
                ? "Table_Basse_Sculptee_Terminee"
                : (RecipeType == FurnitureRecipeType.CommodeEtagereMassive ? "Commode_Massive_Terminee" : "Tabouret_Termine");

            gameObject.name = finishedName;

            // 1. Fusion automatique de tous les meshes en 1 seul draw call par materiau (Mesh.CombineMeshes)
            CombineWoodMeshesIntoRoot();

            // 2. Nettoie les composants intermediaires
            for (int i = 0; i < _placedPieces.Length; i++)
            {
                WoodCraftPiece p = _placedPieces[i];
                if (p == null) continue;
                Rigidbody childRb = p.GetComponent<Rigidbody>();
                Destroy(p);
                if (childRb != null) Destroy(childRb);
            }

            for (int i = 0; i < _sockets.Count; i++)
            {
                if (_sockets[i] == null) continue;
                Collider col = _sockets[i].GetComponent<Collider>();
                if (col != null) Destroy(col);
            }

            Rigidbody rootRb = gameObject.AddComponent<Rigidbody>();
            rootRb.mass = RecipeType == FurnitureRecipeType.CommodeEtagereMassive ? 10f : 6f;
            rootRb.linearDamping = 0.4f;
            rootRb.angularDamping = 0.6f;
            rootRb.collisionDetectionMode = CollisionDetectionMode.Continuous;

            FinishedFurniture furniture = gameObject.AddComponent<FinishedFurniture>();
            furniture.furnitureName = finishedName;
            furniture.saleValue = finalSaleValue;
            furniture.qualityMultiplier = avgMult;
            furniture.wasSandedBeforeVarnish = properlySanded;
            furniture.finishState = properlySanded ? WoodState.Ponce : WoodState.Usine;

            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.85f);
            QuestProgressTracker.Instance?.NotifyStoolAssembled();
        }

        private void CombineWoodMeshesIntoRoot()
        {
            Matrix4x4 rootWorldToLocal = transform.worldToLocalMatrix;
            var byMaterial = new Dictionary<Material, List<CombineInstance>>();
            var combinedRenderers = new List<MeshRenderer>();

            MeshFilter[] filters = GetComponentsInChildren<MeshFilter>(false);
            foreach (MeshFilter mf in filters)
            {
                if (mf == null || mf.sharedMesh == null || !mf.sharedMesh.isReadable) continue;
                MeshRenderer mr = mf.GetComponent<MeshRenderer>();
                if (mr == null || !mr.enabled) continue;
                if (mf.gameObject.name == "SocketIndicator") continue;

                Mesh mesh = mf.sharedMesh;
                Material[] mats = mr.sharedMaterials;
                int subCount = Mathf.Min(mesh.subMeshCount, mats.Length);
                Matrix4x4 xform = rootWorldToLocal * mf.transform.localToWorldMatrix;

                for (int s = 0; s < subCount; s++)
                {
                    Material mat = mats[s];
                    if (mat == null) continue;
                    if (!byMaterial.TryGetValue(mat, out List<CombineInstance> list))
                    {
                        list = new List<CombineInstance>();
                        byMaterial[mat] = list;
                    }
                    list.Add(new CombineInstance { mesh = mesh, subMeshIndex = s, transform = xform });
                }

                combinedRenderers.Add(mr);
            }

            if (byMaterial.Count == 0) return;

            var finalMaterials = new List<Material>(byMaterial.Count);
            var subMeshCombines = new List<CombineInstance>(byMaterial.Count);
            var tempMeshes = new List<Mesh>(byMaterial.Count);

            foreach (var kvp in byMaterial)
            {
                Mesh matMesh = new Mesh();
                matMesh.CombineMeshes(kvp.Value.ToArray(), true, true);
                tempMeshes.Add(matMesh);

                finalMaterials.Add(kvp.Key);
                subMeshCombines.Add(new CombineInstance { mesh = matMesh, subMeshIndex = 0, transform = Matrix4x4.identity });
            }

            Mesh unifiedMesh = new Mesh { name = $"{gameObject.name}_CombinedMesh" };
            unifiedMesh.CombineMeshes(subMeshCombines.ToArray(), false, false);
            unifiedMesh.RecalculateBounds();
            unifiedMesh.UploadMeshData(true);

            for (int i = 0; i < tempMeshes.Count; i++)
                Destroy(tempMeshes[i]);

            MeshFilter rootFilter = gameObject.AddComponent<MeshFilter>();
            rootFilter.sharedMesh = unifiedMesh;

            MeshRenderer rootRenderer = gameObject.AddComponent<MeshRenderer>();
            rootRenderer.sharedMaterials = finalMaterials.ToArray();

            for (int i = 0; i < combinedRenderers.Count; i++)
            {
                if (combinedRenderers[i] != null)
                    combinedRenderers[i].enabled = false;
            }

            IsMeshCombined = true;
        }
    }
}

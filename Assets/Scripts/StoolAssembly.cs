using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Plan d'assemblage du Tabouret simple (2 Demi_Planche + 4 Demi_Poutre).
    /// Une fois toutes les vis enfoncees, fusionne automatiquement les meshes des pieces de bois
    /// via Mesh.CombineMeshes pour reduire les draw calls sur mobile WebGL.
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

        public static readonly SlotDefinition[] StoolSlots = new SlotDefinition[]
        {
            new SlotDefinition
            {
                RequiredType = WoodPieceType.DemiPlanche,
                LocalPos = new Vector3(0f, 0f, -0.076f),
                LocalRot = Quaternion.identity,
                SocketLocalPositions = new Vector3[0]
            },
            new SlotDefinition
            {
                RequiredType = WoodPieceType.DemiPlanche,
                LocalPos = new Vector3(0f, 0f, 0.076f),
                LocalRot = Quaternion.identity,
                SocketLocalPositions = new[]
                {
                    new Vector3(-0.14f, 0.015f, 0.000f),
                    new Vector3( 0.14f, 0.015f, 0.000f)
                }
            },
            new SlotDefinition
            {
                RequiredType = WoodPieceType.DemiPoutre,
                LocalPos = new Vector3(-0.22f, -0.315f, -0.09f),
                LocalRot = Quaternion.Euler(0f, 0f, 90f),
                SocketLocalPositions = new[]
                {
                    new Vector3(-0.24f, 0.015f, -0.09f),
                    new Vector3(-0.20f, 0.015f, -0.09f)
                }
            },
            new SlotDefinition
            {
                RequiredType = WoodPieceType.DemiPoutre,
                LocalPos = new Vector3(0.22f, -0.315f, -0.09f),
                LocalRot = Quaternion.Euler(0f, 0f, 90f),
                SocketLocalPositions = new[]
                {
                    new Vector3(0.20f, 0.015f, -0.09f),
                    new Vector3(0.24f, 0.015f, -0.09f)
                }
            },
            new SlotDefinition
            {
                RequiredType = WoodPieceType.DemiPoutre,
                LocalPos = new Vector3(-0.22f, -0.315f, 0.09f),
                LocalRot = Quaternion.Euler(0f, 0f, 90f),
                SocketLocalPositions = new[]
                {
                    new Vector3(-0.24f, 0.015f, 0.09f),
                    new Vector3(-0.20f, 0.015f, 0.09f)
                }
            },
            new SlotDefinition
            {
                RequiredType = WoodPieceType.DemiPoutre,
                LocalPos = new Vector3(0.22f, -0.315f, 0.09f),
                LocalRot = Quaternion.Euler(0f, 0f, 90f),
                SocketLocalPositions = new[]
                {
                    new Vector3(0.20f, 0.015f, 0.09f),
                    new Vector3(0.24f, 0.015f, 0.09f)
                }
            }
        };

        private readonly WoodCraftPiece[] _placedPieces = new WoodCraftPiece[StoolSlots.Length];
        private readonly List<ScrewSocket> _sockets = new List<ScrewSocket>();
        private GameObject _screwPrefab;
        private bool _liftedForLegs;

        public bool IsCompleted { get; private set; }
        public bool IsMeshCombined { get; private set; }

        public int PlacedPieceCount
        {
            get
            {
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

        public static void ComputeSlotTransformFromAnchor(
            Vector3 anchorPos, Quaternion anchorRot, int slotIndex,
            out Vector3 worldPos, out Quaternion worldRot)
        {
            Quaternion flatRot = Quaternion.Euler(0f, anchorRot.eulerAngles.y, 0f);
            Vector3 rootPos = anchorPos - flatRot * StoolSlots[0].LocalPos;
            worldPos = rootPos + flatRot * StoolSlots[slotIndex].LocalPos;
            worldRot = flatRot * StoolSlots[slotIndex].LocalRot;
        }

        public static StoolAssembly CreateFromAnchor(WoodCraftPiece anchorPiece, GameObject screwPrefab)
        {
            Quaternion flatRot = Quaternion.Euler(0f, anchorPiece.transform.eulerAngles.y, 0f);
            Vector3 rootPos = anchorPiece.transform.position - flatRot * StoolSlots[0].LocalPos;

            GameObject root = new GameObject("Assemblage_Tabouret");
            root.transform.SetPositionAndRotation(rootPos, flatRot);

            StoolAssembly assembly = root.AddComponent<StoolAssembly>();
            assembly._screwPrefab = screwPrefab;
            assembly.AttachPiece(anchorPiece, 0);
            return assembly;
        }

        public bool TryFindBestOpenSlot(
            WoodPieceType pieceType, Vector3 probePos, float maxDist,
            out int bestSlot, out Vector3 bestPos, out Quaternion bestRot, out float bestDistance)
        {
            bestSlot = -1;
            bestPos = Vector3.zero;
            bestRot = Quaternion.identity;
            bestDistance = maxDist;

            for (int i = 0; i < StoolSlots.Length; i++)
            {
                if (_placedPieces[i] != null) continue;
                if (StoolSlots[i].RequiredType != pieceType) continue;

                Vector3 slotWorldPos = transform.TransformPoint(StoolSlots[i].LocalPos);
                if (!_liftedForLegs && pieceType == WoodPieceType.DemiPoutre)
                    slotWorldPos += Vector3.up * 0.60f;

                float d = Vector3.Distance(probePos, slotWorldPos);
                if (d < bestDistance)
                {
                    bestDistance = d;
                    bestSlot = i;
                    bestPos = slotWorldPos;
                    bestRot = transform.rotation * StoolSlots[i].LocalRot;
                }
            }

            return bestSlot >= 0;
        }

        public bool AttachPiece(WoodCraftPiece piece, int slotIndex)
        {
            if (IsCompleted || slotIndex < 0 || slotIndex >= StoolSlots.Length) return false;
            if (_placedPieces[slotIndex] != null) return false;
            if (piece.pieceType != StoolSlots[slotIndex].RequiredType) return false;

            if (!_liftedForLegs && piece.pieceType == WoodPieceType.DemiPoutre)
            {
                _liftedForLegs = true;
                transform.position += Vector3.up * 0.60f;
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
            piece.transform.localPosition = StoolSlots[slotIndex].LocalPos;
            piece.transform.localRotation = StoolSlots[slotIndex].LocalRot;

            Vector3[] socketPositions = StoolSlots[slotIndex].SocketLocalPositions;
            for (int i = 0; i < socketPositions.Length; i++)
            {
                GameObject sockObj = new GameObject($"ScrewSocket_{slotIndex}_{i}");
                sockObj.transform.SetParent(transform, false);
                sockObj.transform.localPosition = socketPositions[i];
                sockObj.transform.localRotation = Quaternion.identity;

                ScrewSocket socket = sockObj.AddComponent<ScrewSocket>();
                socket.Initialize(this, _screwPrefab);
                _sockets.Add(socket);
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodSnapClip, piece.transform.position, 0.75f);
            return true;
        }

        public void OnScrewDriven()
        {
            if (IsCompleted) return;
            if (PlacedPieceCount < StoolSlots.Length) return;
            if (_sockets.Count == 0 || DrivenScrewCount < _sockets.Count) return;

            CompleteFurniture();
        }

        private void CompleteFurniture()
        {
            IsCompleted = true;
            gameObject.name = "Tabouret_Termine";

            // 1. Combine automatiquement les meshes des pieces de bois (et vis lisibles) via Mesh.CombineMeshes
            //    pour reduire fortement les draw calls sur mobile Safari iOS WebGL.
            CombineWoodMeshesIntoRoot();

            // 2. Nettoie les composants intermediaires tout en conservant les BoxColliders physiques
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
            rootRb.mass = 5.5f;
            rootRb.linearDamping = 0.4f;
            rootRb.angularDamping = 0.6f;
            rootRb.collisionDetectionMode = CollisionDetectionMode.Continuous;

            FinishedFurniture furniture = gameObject.AddComponent<FinishedFurniture>();
            furniture.furnitureName = "Tabouret en bois";
            furniture.saleValue = 120;

            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.85f);
        }

        /// <summary>
        /// Fusionne les meshes lisibles des pieces de bois et vis par materiau dans un seul MeshFilter/MeshRenderer
        /// sur l'objet racine Tabouret_Termine (un seul objet rendu au lieu de 6+ pieces separees).
        /// </summary>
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
                // Ignorer les anneaux d'indicateur caches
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
                    list.Add(new CombineInstance
                    {
                        mesh = mesh,
                        subMeshIndex = s,
                        transform = xform
                    });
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
                subMeshCombines.Add(new CombineInstance
                {
                    mesh = matMesh,
                    subMeshIndex = 0,
                    transform = Matrix4x4.identity
                });
            }

            Mesh unifiedMesh = new Mesh { name = "Tabouret_Termine_CombinedMesh" };
            unifiedMesh.CombineMeshes(subMeshCombines.ToArray(), false, false);
            unifiedMesh.RecalculateBounds();
            unifiedMesh.UploadMeshData(true); // Libere la copie CPU (optimisation RAM WebGL Safari iOS)

            for (int i = 0; i < tempMeshes.Count; i++)
                Destroy(tempMeshes[i]);

            MeshFilter rootFilter = gameObject.AddComponent<MeshFilter>();
            rootFilter.sharedMesh = unifiedMesh;

            MeshRenderer rootRenderer = gameObject.AddComponent<MeshRenderer>();
            rootRenderer.sharedMaterials = finalMaterials.ToArray();

            // Desactive les anciens MeshRenderers individuels pour reduire les draw calls
            for (int i = 0; i < combinedRenderers.Count; i++)
            {
                if (combinedRenderers[i] != null)
                    combinedRenderers[i].enabled = false;
            }

            IsMeshCombined = true;
        }
    }
}

using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Securite anti-chute sous la map (60 FPS iPhone 16e : verification espacee toutes les 0,5 s, ZERO GC) :
    /// Si un outil (PowerDrillTool) ou un objet manipulable (bois, meuble, plan, carte, produit)
    /// tombe accidentellement sous Y = -5 m (ou obtient des coordonnees NaN), il est automatiquement
    /// teleporte sur son ratelier/etabli d'origine ou devant l'entree de l'atelier!
    /// </summary>
    public class OutOfBoundsSafety : MonoBehaviour
    {
        public static OutOfBoundsSafety Instance { get; private set; }

        [Header("Seuils & Points de Secours")]
        public float minSafeY = -5.0f;
        public float checkIntervalSeconds = 0.5f;
        public Vector3 workshopFallbackDropPos = new Vector3(-1.2f, 0.45f, 1.8f);

        public int TotalRecoveriesCount { get; private set; }

        private float _timer;
        private readonly List<PowerDrillTool> _trackedTools = new List<PowerDrillTool>(16);

        private void Awake()
        {
            Instance = this;
            RefreshTrackedTools();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public void RefreshTrackedTools()
        {
            _trackedTools.Clear();
            PowerDrillTool[] all = FindObjectsByType<PowerDrillTool>(FindObjectsInactive.Include);
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] != null) _trackedTools.Add(all[i]);
            }
        }

        private void Update()
        {
            _timer += Time.unscaledDeltaTime;
            if (_timer < checkIntervalSeconds) return;
            _timer = 0f;
            ScanAndRecoverAll();
        }

        /// <summary>
        /// Inspecte immediatement tous les outils et objets actifs et rapatrie ceux tombes sous Y = -5 m.
        /// </summary>
        public int ScanAndRecoverAll()
        {
            int recoveredNow = 0;

            if (_trackedTools.Count == 0) RefreshTrackedTools();

            // 1. Outils d'atelier (scie, rabot, ciseau, marteau, colle, visseuse, perceuse, pinceau, etc.)
            for (int i = 0; i < _trackedTools.Count; i++)
            {
                PowerDrillTool tool = _trackedTools[i];
                if (tool == null || tool.IsEquipped) continue;

                Vector3 p = tool.transform.position;
                if (IsOutOfBounds(p))
                {
                    tool.ReturnToBench();
                    tool.EnsureVisibleAndInteractable();
                    recoveredNow++;
                }
            }

            // 2. Pieces de bois & micro-voxels actives
            for (int i = 0; i < WoodCraftPiece.ActivePieces.Count; i++)
            {
                WoodCraftPiece w = WoodCraftPiece.ActivePieces[i];
                if (w == null || w.isHeld || w.IsSnapped) continue;
                if (IsOutOfBounds(w.transform.position))
                {
                    RecoverObjectToWorkshop(w.gameObject, w.Rb, recoveredNow);
                    recoveredNow++;
                }
            }

            // 3. Meubles finis non livres
            FinishedFurniture[] furns = FindObjectsByType<FinishedFurniture>(FindObjectsInactive.Exclude);
            for (int i = 0; i < furns.Length; i++)
            {
                FinishedFurniture f = furns[i];
                if (f == null || f.isDelivered) continue;
                if (IsOutOfBounds(f.transform.position))
                {
                    RecoverObjectToWorkshop(f.gameObject, f.GetComponent<Rigidbody>(), recoveredNow);
                    recoveredNow++;
                }
            }

            // 4. Carte de demarrage du Renault Trafic
            TraficKeyCardItem keyCard = FindAnyObjectByType<TraficKeyCardItem>();
            if (keyCard != null && !keyCard.IsHeldInHand && !keyCard.IsInsertedInVehicle && IsOutOfBounds(keyCard.transform.position))
            {
                keyCard.PlaceInWorld(ComputeSafeWorkshopSpot(recoveredNow), Quaternion.identity);
                recoveredNow++;
            }

            TotalRecoveriesCount += recoveredNow;
            return recoveredNow;
        }

        private bool IsOutOfBounds(Vector3 pos)
        {
            return float.IsNaN(pos.x) || float.IsNaN(pos.y) || float.IsNaN(pos.z) || pos.y < minSafeY;
        }

        private void RecoverObjectToWorkshop(GameObject go, Rigidbody rb, int slotOffset)
        {
            go.SetActive(true);
            go.transform.SetParent(null, true);
            Vector3 safePos = ComputeSafeWorkshopSpot(slotOffset);
            go.transform.SetPositionAndRotation(safePos, Quaternion.identity);

            Renderer[] rends = go.GetComponentsInChildren<Renderer>(true);
            for (int i = 0; i < rends.Length; i++)
                if (rends[i] != null) rends[i].enabled = true;

            Collider[] cols = go.GetComponentsInChildren<Collider>(true);
            for (int i = 0; i < cols.Length; i++)
                if (cols[i] != null) cols[i].enabled = true;

            if (rb != null)
            {
                if (!rb.isKinematic)
                {
                    rb.linearVelocity = Vector3.zero;
                    rb.angularVelocity = Vector3.zero;
                    rb.collisionDetectionMode = CollisionDetectionMode.ContinuousDynamic;
                }
                rb.useGravity = true;
            }
        }

        private Vector3 ComputeSafeWorkshopSpot(int idx)
        {
            Vector3 basePos = workshopFallbackDropPos + new Vector3((idx % 4) * 0.28f - 0.42f, 0.35f, (idx / 4) * 0.25f);
            if (Physics.Raycast(basePos + Vector3.up * 1.5f, Vector3.down, out RaycastHit hit, 5.0f, ~0, QueryTriggerInteraction.Ignore))
                return hit.point + Vector3.up * 0.14f;
            return basePos;
        }
    }
}

using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Recepteur d'entrees Raycast 3D / tactile plaque sur la dalle integree Trafic_Ecran_OS du Renault Trafic 2026.
    /// Relie les clics souris PC, la touche E (viseur cockpit ou depuis la portiere ouverte) et les taps tactiles
    /// directs sur iPhone 16e aux boutons virtuels du World Space Canvas de TraficEmbeddedOS.
    /// </summary>
    [RequireComponent(typeof(BoxCollider))]
    public class TraficScreenRaycastInput : MonoBehaviour, IWorkshopMachineInteractable
    {
        public TraficEmbeddedOS embeddedOS;
        public BoxCollider screenCollider;

        private void Awake()
        {
            if (screenCollider == null)
                screenCollider = GetComponent<BoxCollider>();
            if (embeddedOS == null)
                embeddedOS = GetComponentInParent<TraficEmbeddedOS>();
        }

        public bool MatchesCollider(Collider col)
        {
            if (col == null) return false;
            return col == screenCollider || col.transform == transform || col.transform.IsChildOf(transform);
        }

        public bool TryClickRay(Ray ray, float maxDistance = 2.6f)
        {
            if (embeddedOS == null || screenCollider == null) return false;
            if (!screenCollider.Raycast(ray, out RaycastHit hit, maxDistance))
                return false;

            return embeddedOS.HandleScreenHitClick(hit.point);
        }

        public string GetHoveredLabel(Ray ray, float maxDistance = 2.6f)
        {
            if (embeddedOS == null || screenCollider == null) return null;
            if (!screenCollider.Raycast(ray, out RaycastHit hit, maxDistance))
                return null;

            if (!embeddedOS.IsPoweredOn)
                return "ECRAN ETEINT (INSERER CARTE DEMARRAGE)";

            string btn = embeddedOS.GetHoveredButtonLabelAtWorldPoint(hit.point);
            return !string.IsNullOrEmpty(btn)
                ? $"ECRAN OS : {btn} [CLIC / E]"
                : "ECRAN OS RENAULT TRAFIC";
        }

        // Permet aussi d'interagir a pied par la fenetre/portiere ouverte avec la touche E ou le bouton mobile
        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            FPSInteractionController player = Object.FindAnyObjectByType<FPSInteractionController>();
            if (player != null && player.playerCamera != null)
            {
                Ray ray = new Ray(player.playerCamera.transform.position, player.playerCamera.transform.forward);
                string lbl = GetHoveredLabel(ray, 3.2f);
                if (!string.IsNullOrEmpty(lbl)) return lbl;
            }
            return embeddedOS != null && embeddedOS.IsPoweredOn
                ? "UTILISER ECRAN OS TRAFIC [E]"
                : "ECRAN TRAFIC ETEINT (INSERER CARTE)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null || player.playerCamera == null) return false;
            Ray ray = new Ray(player.playerCamera.transform.position, player.playerCamera.transform.forward);
            return TryClickRay(ray, 3.2f);
        }
    }
}

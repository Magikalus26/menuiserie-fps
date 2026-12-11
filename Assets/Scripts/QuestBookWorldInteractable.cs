using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Exemplaire physique du QuestBook_Physique pose sur l'etabli ou le bureau.
    /// Appuyer sur E (ou clic gauche / tap iPhone) ouvre le Quest Book en main
    /// tout en masquant cet exemplaire pose jusqu'a la fermeture.
    /// </summary>
    public class QuestBookWorldInteractable : MonoBehaviour, IWorkshopMachineInteractable
    {
        private void Awake()
        {
            if (GetComponent<DiegeticHighlight>() == null)
                gameObject.AddComponent<DiegeticHighlight>();
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            return "OUVRIR LIVRE DE QUETES (E)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (DiegeticQuestBook.Instance == null) return false;
            DiegeticQuestBook.Instance.OpenFromWorldBook(gameObject);
            return true;
        }
    }
}

namespace MenuiserieFPS
{
    /// <summary>
    /// Interface commune pour toutes les machines d'atelier interactives
    /// (PC clic gauche, iPhone 16e tap contextuel, Manette PS5 DualSense R2).
    /// </summary>
    public interface IWorkshopMachineInteractable
    {
        string GetActionLabel(WoodCraftPiece heldWood, string actionTag);
        bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag);
    }
}

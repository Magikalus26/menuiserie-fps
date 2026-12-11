using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Liasse physique de billets en euros sortant de ATM_Trappe_Billets apres un retrait.
    /// Recuperable avec E (ou tap tactile iPhone 16e) pour crediter le portefeuille liquide du joueur.
    /// </summary>
    public class BankCashBundleItem : MonoBehaviour, IWorkshopMachineInteractable
    {
        public int amountEur = 50;
        public bool isCollected;

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            return $"PRENDRE BILLETS ({amountEur} EUR) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (isCollected) return false;
            isCollected = true;

            CareerProgressionManager career = CareerProgressionManager.Instance;
            if (career != null)
            {
                career.AddCash(amountEur, countAsFurnitureSale: false);
                SaveGameManager.Instance?.SaveGame();
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, transform.position, 0.85f);
            BankAutomatesOS.Instance?.OnCashBundleCollected(this);
            Destroy(gameObject);
            return true;
        }

        public static BankCashBundleItem SpawnCashBundle(Vector3 startPos, Quaternion rot, int amount)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = $"Liasse_Billets_{amount}EUR";
            go.transform.SetPositionAndRotation(startPos, rot);
            go.transform.localScale = new Vector3(0.16f, 0.018f, 0.085f);

            BoxCollider bc = go.GetComponent<BoxCollider>();
            if (bc != null)
                bc.size = new Vector3(1.5f, 4.5f, 1.8f); // Hitbox genereuse PC + iPhone 16e

            Renderer r = go.GetComponent<Renderer>();
            if (r != null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                Material m = new Material(sh);
                m.enableInstancing = true;
                Color billCol = amount >= 500
                    ? new Color(0.68f, 0.34f, 0.72f) // Violet 500 EUR
                    : (amount >= 100 ? new Color(0.24f, 0.70f, 0.36f) : new Color(0.84f, 0.52f, 0.22f)); // Vert 100 / Orange 50
                m.color = billCol;
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", billCol);
                r.sharedMaterial = m;
            }

            // Bandeau papier blanc autour de la liasse
            GameObject band = GameObject.CreatePrimitive(PrimitiveType.Cube);
            band.name = "Bandeau_Liasse";
            Collider c = band.GetComponent<Collider>();
            if (c != null) Destroy(c);
            band.transform.SetParent(go.transform, false);
            band.transform.localScale = new Vector3(0.22f, 1.06f, 1.04f);
            Renderer br = band.GetComponent<Renderer>();
            if (br != null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                Material bm = new Material(sh);
                bm.enableInstancing = true;
                bm.color = Color.white;
                if (bm.HasProperty("_BaseColor")) bm.SetColor("_BaseColor", Color.white);
                br.sharedMaterial = bm;
            }

            BankCashBundleItem item = go.AddComponent<BankCashBundleItem>();
            item.amountEur = amount;
            return item;
        }
    }
}

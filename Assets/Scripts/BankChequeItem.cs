using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Cheque bancaire physique (subvention Mairie ou prime commande villageois).
    /// Respecte la regle stricte d'un seul objet tenu en main a la fois :
    /// se ramasse avec E, se pose avec A, et s'insere physiquement dans BorneCheque_Fente (E / tap).
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class BankChequeItem : MonoBehaviour, IWorkshopMachineInteractable
    {
        public string chequeTitle = "Subvention Mairie";
        public string issuerName = "Mairie du Village";
        public int amountEur = 250;
        public bool isCashed;

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (isCashed) return "CHEQUE ENCAISSE";
            return $"PRENDRE CHEQUE {amountEur} EUR ({chequeTitle}) [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (isCashed || player == null || player.HasAnythingInHand) return false;
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb == null) return false;
            transform.SetParent(null, true);
            rb.isKinematic = false;
            player.PublicGrabRigidbody(rb, null);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.55f);
            return true;
        }

        public static BankChequeItem SpawnPhysicalCheque(
            Transform parent, Vector3 worldPos, Quaternion worldRot,
            string title, string issuer, int amount, bool startKinematic = false)
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = $"Cheque_Physique_{amount}EUR";
            go.transform.SetPositionAndRotation(worldPos, worldRot);
            go.transform.localScale = new Vector3(0.22f, 0.008f, 0.11f);
            if (parent != null) go.transform.SetParent(parent, true);

            Renderer r = go.GetComponent<Renderer>();
            if (r != null)
            {
                Shader s = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                Material m = new Material(s);
                m.enableInstancing = true;
                m.color = new Color(0.92f, 0.96f, 0.88f);
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", new Color(0.92f, 0.96f, 0.88f));
                r.sharedMaterial = m;
            }

            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.mass = 0.08f;
            rb.linearDamping = 2.0f;
            rb.angularDamping = 2.0f;
            rb.isKinematic = startKinematic;

            // Bandeau imprime diegetique lisible sur le cheque
            GameObject lblHolder = new GameObject("ChequeTextHolder");
            lblHolder.transform.SetParent(go.transform, false);
            lblHolder.transform.localPosition = new Vector3(0f, 0.58f, 0f);
            lblHolder.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            lblHolder.transform.localScale = new Vector3(1f / 0.22f, 1f / 0.11f, 1f);
            TextMesh tm = lblHolder.AddComponent<TextMesh>();
            tm.text = $"BANQUE DU VILLAGE\n{title}\n*** {amount} EUR ***";
            tm.fontSize = 36;
            tm.characterSize = 0.0042f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontStyle = FontStyle.Bold;
            tm.color = new Color(0.08f, 0.22f, 0.42f);

            BankChequeItem item = go.AddComponent<BankChequeItem>();
            item.chequeTitle = title;
            item.issuerName = issuer;
            item.amountEur = amount;
            return item;
        }
    }
}

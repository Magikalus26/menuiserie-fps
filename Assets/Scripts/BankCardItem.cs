using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Carte bancaire physique du joueur (Carte_Bancaire_Joueur).
    /// Respecte la regle stricte d'un seul objet tenu en main a la fois :
    /// E pour prendre, A pour poser, et E devant ATM_Lecteur_Carte pour l'inserer dans l'ATM.
    /// </summary>
    [RequireComponent(typeof(Rigidbody))]
    public class BankCardItem : MonoBehaviour, IWorkshopMachineInteractable
    {
        public string cardHolderName = "ARTISAN MENUISIER";
        public string cardNumberMasked = "4974 •••• •••• 2026";
        public bool isInsertedInAtm;

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (isInsertedInAtm) return "RECUPERER CARTE BANCAIRE [E]";
            return "PRENDRE CARTE BANCAIRE [E]";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (player == null || player.HasAnythingInHand) return false;
            Rigidbody rb = GetComponent<Rigidbody>();
            if (rb == null) return false;

            if (isInsertedInAtm)
            {
                BankAutomatesOS os = BankAutomatesOS.Instance;
                if (os != null && !os.CanRetrieveEjectedCard(this))
                    return false;
                os?.OnCardRetrievedByPlayer(this);
            }

            isInsertedInAtm = false;
            transform.SetParent(null, true);
            rb.isKinematic = false;
            Collider col = GetComponent<Collider>();
            if (col != null) col.enabled = true;
            player.PublicGrabRigidbody(rb, null);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.6f);
            return true;
        }

        public static BankCardItem SpawnPhysicalCard(
            Transform parent, Vector3 worldPos, Quaternion worldRot,
            bool startKinematic = true, string objectName = "Carte_Bancaire_Joueur")
        {
            GameObject go = GameObject.CreatePrimitive(PrimitiveType.Cube);
            go.name = objectName;
            go.transform.SetPositionAndRotation(worldPos, worldRot);
            go.transform.localScale = new Vector3(0.11f, 0.005f, 0.072f);
            if (parent != null) go.transform.SetParent(parent, true);

            // Elargit le BoxCollider pour faciliter la prise tactile sur iPhone 16e
            BoxCollider bc = go.GetComponent<BoxCollider>();
            if (bc != null)
                bc.size = new Vector3(1.45f, 7.5f, 1.45f);

            Renderer r = go.GetComponent<Renderer>();
            if (r != null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                Material m = new Material(sh);
                m.enableInstancing = true;
                Color navy = new Color(0.08f, 0.22f, 0.52f);
                m.color = navy;
                if (m.HasProperty("_BaseColor")) m.SetColor("_BaseColor", navy);
                if (m.HasProperty("_Metallic")) m.SetFloat("_Metallic", 0.35f);
                if (m.HasProperty("_Smoothness")) m.SetFloat("_Smoothness", 0.72f);
                r.sharedMaterial = m;
            }

            // Puce doree diegetique sur la face superieure
            GameObject chip = GameObject.CreatePrimitive(PrimitiveType.Cube);
            chip.name = "Puce_EMV";
            Collider cc = chip.GetComponent<Collider>();
            if (cc != null) Destroy(cc);
            chip.transform.SetParent(go.transform, false);
            chip.transform.localPosition = new Vector3(-0.24f, 0.60f, 0.08f);
            chip.transform.localScale = new Vector3(0.16f, 0.35f, 0.20f);
            Renderer cr = chip.GetComponent<Renderer>();
            if (cr != null)
            {
                Shader sh = Shader.Find("Universal Render Pipeline/Lit") ?? Shader.Find("Standard");
                Material gm = new Material(sh);
                gm.enableInstancing = true;
                Color gold = new Color(0.92f, 0.76f, 0.26f);
                gm.color = gold;
                if (gm.HasProperty("_BaseColor")) gm.SetColor("_BaseColor", gold);
                if (gm.HasProperty("_Metallic")) gm.SetFloat("_Metallic", 0.88f);
                cr.sharedMaterial = gm;
            }

            // Mention imprimee sur la carte
            GameObject lblHolder = new GameObject("CardText");
            lblHolder.transform.SetParent(go.transform, false);
            lblHolder.transform.localPosition = new Vector3(0.04f, 0.65f, -0.04f);
            lblHolder.transform.localRotation = Quaternion.Euler(90f, 0f, 0f);
            lblHolder.transform.localScale = new Vector3(1f / 0.11f, 1f / 0.072f, 1f);
            TextMesh tm = lblHolder.AddComponent<TextMesh>();
            tm.text = "BANQUE VILLAGE\nCARTE PRO\n4974 •••• 2026";
            tm.fontSize = 30;
            tm.characterSize = 0.0024f;
            tm.anchor = TextAnchor.MiddleCenter;
            tm.alignment = TextAlignment.Center;
            tm.fontStyle = FontStyle.Bold;
            tm.color = new Color(0.98f, 0.88f, 0.45f);

            Rigidbody rb = go.AddComponent<Rigidbody>();
            rb.mass = 0.04f;
            rb.linearDamping = 2.5f;
            rb.angularDamping = 2.5f;
            rb.isKinematic = startKinematic;

            return go.AddComponent<BankCardItem>();
        }
    }
}

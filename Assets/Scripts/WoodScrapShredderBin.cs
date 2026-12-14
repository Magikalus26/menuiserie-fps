using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Bac a Chutes & Broyeur de Bois de l'Atelier (Bac_A_Chutes_Broyeur) :
    /// - Permet au joueur de recycler n'importe quelle chute de bois physique (isWoodScrap == true)
    ///   ou morceau de bois en trop issu d'une decoupe guidee/libre.
    /// - Broyage avec projection de copeaux + bruit de coupe + gain de 5 a 15 EUR en especes
    ///   selon l'essence de bois (Pin = 5 EUR, Bouleau/Hetre = 8 EUR, Chene = 11 EUR, Noyer/Exotique = 15 EUR).
    /// - 100 % diegetique, zero GC par frame, compatible PC [E] & iPhone 16e tactile.
    /// </summary>
    public class WoodScrapShredderBin : MonoBehaviour, IWorkshopMachineInteractable
    {
        public static WoodScrapShredderBin Instance { get; private set; }

        [Header("References Diegetiques")]
        public TextMesh binStatusText;
        public Transform shredderMouthPoint;

        public int TotalScrapsRecycled { get; private set; }
        public int TotalCashEarned { get; private set; }
        public int LastPayoutEur { get; private set; }

        private ParticleSystem _shredChipsVfx;

        private void Awake()
        {
            Instance = this;
            BuildShredderVfx();
            RefreshBinLabel();
        }

        private void OnDestroy()
        {
            if (Instance == this) Instance = null;
        }

        public static int ComputeScrapPayout(WoodCraftPiece piece)
        {
            if (piece == null) return 0;
            WoodData wd = piece.Data != null ? piece.Data : piece.GetComponent<WoodData>();
            WoodSpecies sp = wd != null ? wd.species : WoodSpecies.Pin;
            switch (sp)
            {
                case WoodSpecies.Pin:          return 5;
                case WoodSpecies.Bouleau:      return 7;
                case WoodSpecies.Hetre:        return 9;
                case WoodSpecies.Chene:        return 11;
                case WoodSpecies.Noyer:        return 14;
                case WoodSpecies.BoisExotique: return 15;
                case WoodSpecies.Contreplaque: return 6;
                default:                       return 6;
            }
        }

        public string GetActionLabel(WoodCraftPiece heldWood, string actionTag)
        {
            if (heldWood != null && !heldWood.IsSnapped)
            {
                if (heldWood.Data != null && heldWood.Data.species == WoodSpecies.Verre)
                    return "BAC A CHUTES BOIS (LE VERRE NE VA PAS AU BROYEUR)";

                int payout = ComputeScrapPayout(heldWood);
                string tag = heldWood.isWoodScrap ? "CHUTE DE BOIS" : "MORCEAU DE BOIS";
                return $"BROYER {tag} (+{payout} EUR) [E]";
            }
            return $"BAC A CHUTES & BROYEUR (RECYCLER CHUTES -> +5 A +15 EUR)";
        }

        public bool Interact(FPSInteractionController player, WoodCraftPiece heldWood, string actionTag)
        {
            if (heldWood == null || heldWood.IsSnapped)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.SwitchClickClip, transform.position, 0.45f);
                return true;
            }

            if (heldWood.Data != null && heldWood.Data.species == WoodSpecies.Verre)
            {
                AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCrackWarningClip, transform.position, 0.65f);
                return true;
            }

            RecycleWoodScrap(heldWood, player);
            return true;
        }

        /// <summary>
        /// Broie la chute de bois et credite immediatement le joueur (+5 a +15 EUR).
        /// </summary>
        public int RecycleWoodScrap(WoodCraftPiece piece, FPSInteractionController player = null)
        {
            if (piece == null) return 0;
            int payout = ComputeScrapPayout(piece);

            if (player != null)
            {
                FPSHandGripController grip = player.GetComponent<FPSHandGripController>();
                if (grip != null) grip.DetachForPlacement(piece.gameObject);
                player.ClearHeldReferenceOnly(piece.gameObject);
            }

            Vector3 fxPos = shredderMouthPoint != null
                ? shredderMouthPoint.position
                : transform.position + Vector3.up * 0.72f;

            if (_shredChipsVfx != null)
            {
                _shredChipsVfx.transform.position = fxPos;
                _shredChipsVfx.Emit(18);
            }

            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.WoodCutClip, fxPos, 0.72f);
            AudioSource.PlayClipAtPoint(WorkshopAudioSynthesizer.DeliveryChimeClip, fxPos, 0.55f);

            CareerProgressionManager.Instance?.AddCash(payout);

            TotalScrapsRecycled++;
            TotalCashEarned += payout;
            LastPayoutEur = payout;

            Destroy(piece.gameObject);
            RefreshBinLabel();
            return payout;
        }

        private void BuildShredderVfx()
        {
            GameObject vfxGo = new GameObject("Shredder_WoodChips_VFX");
            vfxGo.transform.SetParent(transform, false);
            vfxGo.transform.localPosition = new Vector3(0f, 0.72f, 0f);
            _shredChipsVfx = vfxGo.AddComponent<ParticleSystem>();
            var main = _shredChipsVfx.main;
            main.playOnAwake = false;
            main.loop = false;
            main.startLifetime = 0.65f;
            main.startSpeed = 2.4f;
            main.startSize = 0.032f;
            main.gravityModifier = 1.6f;
            main.startColor = new Color(0.84f, 0.66f, 0.40f, 1f);
            main.maxParticles = 32;

            var emission = _shredChipsVfx.emission;
            emission.enabled = false;

            var shape = _shredChipsVfx.shape;
            shape.shapeType = ParticleSystemShapeType.Cone;
            shape.angle = 32f;
            shape.radius = 0.14f;

            var psr = vfxGo.GetComponent<ParticleSystemRenderer>();
            Shader sh = Shader.Find("Universal Render Pipeline/Particles/Unlit") ?? Shader.Find("Universal Render Pipeline/Unlit");
            if (sh != null)
            {
                Material m = new Material(sh) { name = "Mat_ShredderChips", enableInstancing = true };
                m.SetColor("_BaseColor", new Color(0.86f, 0.68f, 0.42f, 1f));
                psr.sharedMaterial = m;
            }
        }

        private void RefreshBinLabel()
        {
            if (binStatusText == null) return;
            binStatusText.text = TotalScrapsRecycled > 0
                ? $"BROYEUR A CHUTES\n{TotalScrapsRecycled} CHUTES | +{TotalCashEarned} EUR\n[E] RECYCLER CHUTE"
                : "BROYEUR A CHUTES\n[E] RECYCLER CHUTE\n+5 A +15 EUR / CHUTE";
        }
    }
}

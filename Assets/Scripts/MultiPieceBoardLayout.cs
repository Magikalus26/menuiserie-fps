using System;
using System.Collections.Generic;
using UnityEngine;

namespace MenuiserieFPS
{
    /// <summary>
    /// Decrit une piece utile planifiee (en VERT, strictement protegee contre la sur-decoupe)
    /// dans le calepinage multi-pieces d'une meme planche/poutre micro-voxels.
    /// </summary>
    public struct PlannedBoardPiece
    {
        public byte PieceSlotId;           // 1..16 (identifiant local dans _voxelPieceIdMask)
        public int BlueprintStepIndex;     // Index exact de l'etape dans ActiveBlueprint.Parts
        public string PartId;              // Ex. "Blueprint_Chaise_Simple_step_0"
        public string Label;               // Ex. "Pied Arriere Gauche"
        public WoodSpecies Species;
        public int MinX, MaxX;             // Bornes inclusives en micro-voxels
        public int MinY, MaxY;
        public int MinZ, MaxZ;
        public Vector3 TargetPhysicalSize; // Cotes metriques reelles de la piece
        public bool TurnedCylinder;
        public bool IsExtracted;
    }

    /// <summary>
    /// Plan de coupe / trait de scie rouge (1 voxel) calcule par le calepinage :
    /// soit une coupe de bordure pour detacher une chute rouge, soit un trait de separation
    /// de 1 voxel entre deux pieces vertes adjacentes.
    /// </summary>
    public struct BoardCutLine
    {
        public int Axis;                   // 0 = X (tronconnage), 1 = Y (rabotage epaisseur), 2 = Z (delignage)
        public int SliceCoord;             // Coordonnee voxel de la tranche a retirer / frontiere
        public bool IsKerfBetweenPieces;   // True = trait de scie 1 voxel separant deux pieces vertes
        public Vector3 LocalPoint;
        public Vector3 LocalNormal;
    }

    /// <summary>
    /// Calepinage automatique multi-pieces sur une seule planche micro-voxels (60 FPS iPhone 16e, ZERO GC) :
    /// - Calcule automatiquement combien de pieces identiques ou complementaires du meuble actif
    ///   (ex. les 2 pieds arriere + les 2 pieds avant, ou plusieurs traverses/tablettes) tiennent
    ///   cote a cote et/ou bout a bout dans la planche posee.
    /// - Classe chaque micro-voxel solide :
    ///     * RoleProtectedTarget (1, VERT)  : piece utile strictement protegee contre toute sur-decoupe!
    ///     * RoleKerfSeparator   (2, ROUGE) : fin trait de scie de 1 voxel separant deux pieces vertes.
    ///     * RoleRemovableWaste  (3, ROUGE) : chutes inutilisables (bouts/bords/sur-epaisseur) a jeter/broyer.
    /// </summary>
    public static class MultiPieceBoardLayout
    {
        public const byte RoleNone            = 0;
        public const byte RoleProtectedTarget = 1; // VERT : strictement protege
        public const byte RoleKerfSeparator   = 2; // ROUGE : trait de scie 1 voxel entre 2 pieces vertes
        public const byte RoleRemovableWaste  = 3; // ROUGE : chute a jeter ([CHUTE])

        public const int MaxPackedPieces = 8;
        public const int KerfVoxels = 1;

        // Buffers statiques pre-alloues pour la liste de candidats (ZERO GC)
        private static readonly List<int> s_candidateSteps = new List<int>(12);
        private static readonly bool[] s_occGrid = new bool[64 * 64];

        /// <summary>
        /// Calcule le calepinage multi-pieces complet sur les bornes solides de la planche micro-voxels.
        /// Retourne le nombre de pieces vertes planifiees (>= 1 si plan actif valide).
        /// </summary>
        public static int ComputeLayout(
            VoxelWoodBlock vwb,
            FurnitureBlueprintDef blueprint,
            int activeStepIndex,
            Func<int, bool> isStepCompleted,
            List<PlannedBoardPiece> outPieces,
            byte[] outRoleMask,
            byte[] outPieceIdMask,
            List<BoardCutLine> outCutLines)
        {
            outPieces.Clear();
            outCutLines.Clear();

            if (vwb == null || !vwb.IsInitialized || blueprint == null || blueprint.Parts == null || blueprint.Parts.Length == 0)
                return 0;

            int total = vwb.SizeX * vwb.SizeY * vwb.SizeZ;
            if (outRoleMask == null || outRoleMask.Length < total || outPieceIdMask == null || outPieceIdMask.Length < total)
                return 0;

            Array.Clear(outRoleMask, 0, total);
            Array.Clear(outPieceIdMask, 0, total);

            if (!vwb.GetSolidBounds(out int minX, out int maxX, out int minY, out int maxY, out int minZ, out int maxZ))
                return 0;

            if (activeStepIndex < 0 || activeStepIndex >= blueprint.Parts.Length)
                return 0;

            FurniturePartRequirement activeStep = blueprint.Parts[activeStepIndex];
            if (activeStep.Category == CraftPartCategory.PlaqueDeVerre)
                return 0;

            float vs = vwb.VoxelSize;
            int spanX = maxX - minX + 1;
            int spanY = maxY - minY + 1;
            int spanZ = maxZ - minZ + 1;
            if (spanX < 2 || spanZ < 2 || spanY < 1) return 0;

            // 1. Collecte l'etape active en priorite, puis les etapes non terminees de la meme essence
            //    (ex. les 4 pieds de la chaise en Hetre, ou pieds + traverses du tabouret en Pin)
            s_candidateSteps.Clear();
            s_candidateSteps.Add(activeStepIndex);

            for (int i = 0; i < blueprint.Parts.Length; i++)
            {
                if (i == activeStepIndex) continue;
                if (isStepCompleted != null && isStepCompleted(i)) continue;
                FurniturePartRequirement p = blueprint.Parts[i];
                if (p.Category == CraftPartCategory.PlaqueDeVerre) continue;
                if (p.RequiredSpecies == activeStep.RequiredSpecies)
                    s_candidateSteps.Add(i);
            }

            // 2. Calepinage 2D (X x Z) en rangees avec trait de scie obligatoire de 1 voxel entre pieces vertes!
            int occTotal = spanX * spanZ;
            if (occTotal > s_occGrid.Length) return 0;
            Array.Clear(s_occGrid, 0, occTotal);

            byte nextSlotId = 1;

            for (int c = 0; c < s_candidateSteps.Count && outPieces.Count < MaxPackedPieces; c++)
            {
                int stepIdx = s_candidateSteps[c];
                FurniturePartRequirement step = blueprint.Parts[stepIdx];
                Vector3 targetSz = UnifiedWoodworkingPipeline.ComputeTargetVoxelBoxForStep(step, out bool turnedCyl);

                int reqX = Mathf.Max(2, Mathf.RoundToInt(targetSz.x / vs));
                int reqY = Mathf.Clamp(Mathf.RoundToInt(targetSz.y / vs), 1, spanY);
                int reqZ = Mathf.Max(2, Mathf.RoundToInt(targetSz.z / vs));

                bool isFirstMandatory = (outPieces.Count == 0);
                if (isFirstMandatory)
                {
                    // La 1ere piece (etape active) rentre TOUJOURS dans la planche posee!
                    reqX = Mathf.Clamp(reqX, 2, spanX);
                    reqZ = Mathf.Clamp(reqZ, 2, spanZ);

                    // Si la planche brute est deja presque a la cote exacte sur les 3 axes, laisse au moins
                    // une coupe concrete visible sur X pour que le joueur ait une vraie action de decoupe!
                    if (reqX >= spanX && reqZ >= spanZ && reqY >= spanY && spanX >= 5)
                        reqX = Mathf.Max(2, Mathf.RoundToInt(spanX * 0.74f));
                }
                else
                {
                    // Pour les pieces supplementaires, on ne les ajoute que si elles tiennent vraiment
                    // (tolerance douce 88 % pour gerer les arrondis de taille de micro-voxels sans chevauchement)
                    int minFitX = Mathf.Max(2, Mathf.FloorToInt(reqX * 0.88f));
                    int minFitZ = Mathf.Max(2, Mathf.FloorToInt(reqZ * 0.88f));
                    if (minFitX > spanX || minFitZ > spanZ)
                        continue;
                    reqX = Mathf.Min(reqX, spanX);
                    reqZ = Mathf.Min(reqZ, spanZ);
                }

                // Essaie de placer la piece (orientation normale XxZ, puis pivote 90° ZxX si besoin)
                // en gardant les pieces bien alignees cote avant (+Z face au joueur) ou cote gauche (-X)
                bool placed = TryFindFreeRect(spanX, spanZ, reqX, reqZ, out int px, out int pz, out int placedW, out int placedD);
                if (!placed && !isFirstMandatory && reqX != reqZ)
                {
                    placed = TryFindFreeRect(spanX, spanZ, reqZ, reqX, out px, out pz, out placedW, out placedD);
                }
                if (!placed && !isFirstMandatory)
                {
                    // Dernier essai a 88 % (arrondi voxel sur les bords)
                    int adjX = Mathf.Max(2, Mathf.FloorToInt(reqX * 0.88f));
                    int adjZ = Mathf.Max(2, Mathf.FloorToInt(reqZ * 0.88f));
                    placed = TryFindFreeRect(spanX, spanZ, adjX, adjZ, out px, out pz, out placedW, out placedD);
                }
                if (!placed) continue;

                // Marque le rectangle occupe dans la grille 2D + la marge de 1 voxel (trait de scie) autour
                MarkRectOccupied(spanX, spanZ, px, pz, placedW, placedD);

                int gMinX = minX + px;
                int gMaxX = gMinX + placedW - 1;
                int gMinY = minY;
                int gMaxY = Mathf.Min(maxY, minY + reqY - 1);
                // Place cote avant (+Z -> vers le joueur) pour une lecture optimale sur l'etabli mural!
                int gMaxZ = maxZ - pz;
                int gMinZ = gMaxZ - placedD + 1;

                string partId = $"{blueprint.Id}_step_{stepIdx}";
                outPieces.Add(new PlannedBoardPiece
                {
                    PieceSlotId = nextSlotId++,
                    BlueprintStepIndex = stepIdx,
                    PartId = partId,
                    Label = step.Label,
                    Species = step.RequiredSpecies,
                    MinX = gMinX,
                    MaxX = gMaxX,
                    MinY = gMinY,
                    MaxY = gMaxY,
                    MinZ = gMinZ,
                    MaxZ = gMaxZ,
                    TargetPhysicalSize = targetSz,
                    TurnedCylinder = turnedCyl,
                    IsExtracted = false
                });
            }

            if (outPieces.Count == 0) return 0;

            // 3. Remplit le masque de roles micro-voxels :
            //    - Par defaut, tout voxel solide hors pieces vertes = RoleRemovableWaste (ROUGE)
            //    - Chaque piece planifiee = RoleProtectedTarget (VERT) + PieceSlotId
            //    - Tout canal de 1 voxel separant deux pieces vertes = RoleKerfSeparator (ROUGE trait de scie)
            PopulateRoleAndKerfMasks(vwb, outPieces, outRoleMask, outPieceIdMask);

            // 4. Calcule les plans de coupe ordonnes (chutes rouges -> traits de separation 1 voxel -> epaisseur Y)
            RebuildCutLinesFromMask(vwb, outPieces, outRoleMask, outCutLines);

            return outPieces.Count;
        }

        /// <summary>
        /// Remplit les tableaux outRoleMask (VERT / TRAIT ROUGE / CHUTE ROUGE) et outPieceIdMask
        /// a partir de la liste des pieces planifiees sur la grille actuelle.
        /// </summary>
        public static void PopulateRoleAndKerfMasks(
            VoxelWoodBlock vwb,
            List<PlannedBoardPiece> pieces,
            byte[] outRoleMask,
            byte[] outPieceIdMask)
        {
            int sx = vwb.SizeX, sy = vwb.SizeY, sz = vwb.SizeZ;
            int total = sx * sy * sz;
            Array.Clear(outRoleMask, 0, total);
            Array.Clear(outPieceIdMask, 0, total);

            // 1. Marque tous les voxels solides comme chute rouge par defaut
            for (int i = 0; i < total; i++)
            {
                if (vwb.IsVoxelSolidAtIndex(i))
                    outRoleMask[i] = RoleRemovableWaste;
            }

            // 2. Marque chaque piece utile en VERT (RoleProtectedTarget)
            for (int p = 0; p < pieces.Count; p++)
            {
                PlannedBoardPiece piece = pieces[p];
                if (piece.IsExtracted) continue;
                int x0 = Mathf.Clamp(piece.MinX, 0, sx - 1);
                int x1 = Mathf.Clamp(piece.MaxX, 0, sx - 1);
                int y0 = Mathf.Clamp(piece.MinY, 0, sy - 1);
                int y1 = Mathf.Clamp(piece.MaxY, 0, sy - 1);
                int z0 = Mathf.Clamp(piece.MinZ, 0, sz - 1);
                int z1 = Mathf.Clamp(piece.MaxZ, 0, sz - 1);

                for (int z = z0; z <= z1; z++)
                for (int y = y0; y <= y1; y++)
                {
                    int row = (z * sy + y) * sx;
                    for (int x = x0; x <= x1; x++)
                    {
                        int idx = row + x;
                        if (!vwb.IsVoxelSolidAtIndex(idx)) continue;
                        outRoleMask[idx] = RoleProtectedTarget;
                        outPieceIdMask[idx] = piece.PieceSlotId;
                    }
                }
            }

            // 3. Identifie chaque canal de 1 voxel entre deux pieces vertes comme RoleKerfSeparator (trait rouge fin)
            if (pieces.Count >= 2)
            {
                for (int z = 0; z < sz; z++)
                for (int y = 0; y < sy; y++)
                {
                    int row = (z * sy + y) * sx;
                    for (int x = 0; x < sx; x++)
                    {
                        int idx = row + x;
                        if (outRoleMask[idx] != RoleRemovableWaste) continue;

                        bool sepX = (x > 0 && x < sx - 1)
                            && outRoleMask[row + (x - 1)] == RoleProtectedTarget
                            && outRoleMask[row + (x + 1)] == RoleProtectedTarget
                            && outPieceIdMask[row + (x - 1)] != outPieceIdMask[row + (x + 1)];

                        bool sepZ = (z > 0 && z < sz - 1)
                            && outRoleMask[((z - 1) * sy + y) * sx + x] == RoleProtectedTarget
                            && outRoleMask[((z + 1) * sy + y) * sx + x] == RoleProtectedTarget
                            && outPieceIdMask[((z - 1) * sy + y) * sx + x] != outPieceIdMask[((z + 1) * sy + y) * sx + x];

                        if (sepX || sepZ)
                            outRoleMask[idx] = RoleKerfSeparator;
                    }
                }
            }
        }

        /// <summary>
        /// Calcule la sequence exacte des plans de coupe restants :
        /// 1) Coupes de bouts rouges sur X (chutes en longueur)
        /// 2) Coupes de bandes rouges sur Z (chutes en largeur)
        /// 3) Traits de scie rouges (1 voxel) separant les pieces vertes entre elles (X puis Z)
        /// 4) Affinage epaisseur rouge sur Y (rabotage du dessus)
        /// </summary>
        public static void RebuildCutLinesFromMask(
            VoxelWoodBlock vwb,
            List<PlannedBoardPiece> pieces,
            byte[] roleMask,
            List<BoardCutLine> outCutLines)
        {
            outCutLines.Clear();
            if (vwb == null || pieces == null || pieces.Count == 0 || roleMask == null) return;
            if (!vwb.GetSolidBounds(out int aMinX, out int aMaxX, out int aMinY, out int aMaxY, out int aMinZ, out int aMaxZ))
                return;

            int sx = vwb.SizeX, sy = vwb.SizeY, sz = vwb.SizeZ;
            float vs = vwb.VoxelSize;
            Vector3 origin = vwb.GridOriginLocal;

            // Bornes globales de TOUTES les pieces vertes encore presentes
            int gMinX = sx, gMaxX = -1, gMinY = sy, gMaxY = -1, gMinZ = sz, gMaxZ = -1;
            int activeGreenPieces = 0;
            for (int i = 0; i < pieces.Count; i++)
            {
                if (pieces[i].IsExtracted) continue;
                activeGreenPieces++;
                if (pieces[i].MinX < gMinX) gMinX = pieces[i].MinX;
                if (pieces[i].MaxX > gMaxX) gMaxX = pieces[i].MaxX;
                if (pieces[i].MinY < gMinY) gMinY = pieces[i].MinY;
                if (pieces[i].MaxY > gMaxY) gMaxY = pieces[i].MaxY;
                if (pieces[i].MinZ < gMinZ) gMinZ = pieces[i].MinZ;
                if (pieces[i].MaxZ > gMaxZ) gMaxZ = pieces[i].MaxZ;
            }
            if (activeGreenPieces == 0 || gMaxX < gMinX) return;

            float midX = origin.x + (aMinX + aMaxX + 1) * 0.5f * vs;
            float midY = origin.y + (aMinY + aMaxY + 1) * 0.5f * vs;
            float midZ = origin.z + (aMinZ + aMaxZ + 1) * 0.5f * vs;

            // 1. Chutes rouges aux extremites X (coupes nettes sur le 1er voxel rouge hors bornes vertes!)
            if (aMaxX > gMaxX)
            {
                int sliceX = gMaxX + 1;
                if (HasRemovableVoxelOnSlice(vwb, roleMask, 0, sliceX))
                {
                    outCutLines.Add(new BoardCutLine
                    {
                        Axis = 0,
                        SliceCoord = sliceX,
                        IsKerfBetweenPieces = false,
                        LocalPoint = new Vector3(origin.x + (sliceX + 0.5f) * vs, midY, midZ),
                        LocalNormal = Vector3.right
                    });
                }
            }
            if (aMinX < gMinX)
            {
                int sliceX = gMinX - 1;
                if (HasRemovableVoxelOnSlice(vwb, roleMask, 0, sliceX))
                {
                    outCutLines.Add(new BoardCutLine
                    {
                        Axis = 0,
                        SliceCoord = sliceX,
                        IsKerfBetweenPieces = false,
                        LocalPoint = new Vector3(origin.x + (sliceX + 0.5f) * vs, midY, midZ),
                        LocalNormal = Vector3.right
                    });
                }
            }

            // 2. Chutes rouges sur les bords Z (bande laterale inutilisable)
            if (aMinZ < gMinZ)
            {
                int sliceZ = gMinZ - 1;
                if (HasRemovableVoxelOnSlice(vwb, roleMask, 2, sliceZ))
                {
                    outCutLines.Add(new BoardCutLine
                    {
                        Axis = 2,
                        SliceCoord = sliceZ,
                        IsKerfBetweenPieces = false,
                        LocalPoint = new Vector3(midX, midY, origin.z + (sliceZ + 0.5f) * vs),
                        LocalNormal = Vector3.forward
                    });
                }
            }
            if (aMaxZ > gMaxZ)
            {
                int sliceZ = gMaxZ + 1;
                if (HasRemovableVoxelOnSlice(vwb, roleMask, 2, sliceZ))
                {
                    outCutLines.Add(new BoardCutLine
                    {
                        Axis = 2,
                        SliceCoord = sliceZ,
                        IsKerfBetweenPieces = false,
                        LocalPoint = new Vector3(midX, midY, origin.z + (sliceZ + 0.5f) * vs),
                        LocalNormal = Vector3.forward
                    });
                }
            }

            // 3. Traits de separation rouges (1 voxel) ENTRE pieces vertes (permet de les detacher une a une!)
            if (activeGreenPieces >= 2)
            {
                // 3a. Separations sur Z (entre rangees de pieces vertes)
                for (int z = gMinZ + 1; z < gMaxZ; z++)
                {
                    if (IsCleanSeparatorSlice(vwb, roleMask, 2, z))
                    {
                        outCutLines.Add(new BoardCutLine
                        {
                            Axis = 2,
                            SliceCoord = z,
                            IsKerfBetweenPieces = true,
                            LocalPoint = new Vector3(midX, midY, origin.z + (z + 0.5f) * vs),
                            LocalNormal = Vector3.forward
                        });
                    }
                }

                // 3b. Separations sur X (entre pieces vertes alignees bout a bout)
                for (int x = gMinX + 1; x < gMaxX; x++)
                {
                    if (IsCleanSeparatorSlice(vwb, roleMask, 0, x))
                    {
                        outCutLines.Add(new BoardCutLine
                        {
                            Axis = 0,
                            SliceCoord = x,
                            IsKerfBetweenPieces = true,
                            LocalPoint = new Vector3(origin.x + (x + 0.5f) * vs, midY, midZ),
                            LocalNormal = Vector3.right
                        });
                    }
                }

                // 3c. Si des pieces de longueurs differentes forment des kerfs partiels (non traversants),
                //     ajoute la frontiere du 1er bloc vert encore colle a des voxels rouges ou a une autre piece!
                if (outCutLines.Count == 0)
                {
                    for (int i = 0; i < pieces.Count; i++)
                    {
                        PlannedBoardPiece p = pieces[i];
                        if (p.IsExtracted) continue;
                        if (p.MaxX + 1 <= aMaxX && HasRemovableVoxelNearPieceEdge(vwb, roleMask, p, 0, p.MaxX + 1))
                        {
                            outCutLines.Add(new BoardCutLine
                            {
                                Axis = 0,
                                SliceCoord = p.MaxX + 1,
                                IsKerfBetweenPieces = true,
                                LocalPoint = new Vector3(origin.x + (p.MaxX + 1.5f) * vs, midY, origin.z + (p.MinZ + p.MaxZ + 1) * 0.5f * vs),
                                LocalNormal = Vector3.right
                            });
                            break;
                        }
                        if (p.MinZ - 1 >= aMinZ && HasRemovableVoxelNearPieceEdge(vwb, roleMask, p, 2, p.MinZ - 1))
                        {
                            outCutLines.Add(new BoardCutLine
                            {
                                Axis = 2,
                                SliceCoord = p.MinZ - 1,
                                IsKerfBetweenPieces = true,
                                LocalPoint = new Vector3(origin.x + (p.MinX + p.MaxX + 1) * 0.5f * vs, midY, origin.z + (p.MinZ - 0.5f) * vs),
                                LocalNormal = Vector3.forward
                            });
                            break;
                        }
                    }
                }
            }

            // 4. Sur-epaisseur rouge sur la face superieure (+Y) a retirer au rabot / ponceuse
            if (aMaxY > gMaxY)
            {
                int sliceY = gMaxY + 1;
                if (HasRemovableVoxelOnSlice(vwb, roleMask, 1, sliceY))
                {
                    outCutLines.Add(new BoardCutLine
                    {
                        Axis = 1,
                        SliceCoord = sliceY,
                        IsKerfBetweenPieces = false,
                        LocalPoint = new Vector3(midX, origin.y + (sliceY + 0.5f) * vs, midZ),
                        LocalNormal = Vector3.up
                    });
                }
            }
        }

        private static bool HasRemovableVoxelOnSlice(VoxelWoodBlock vwb, byte[] roleMask, int axis, int coord)
        {
            int sx = vwb.SizeX, sy = vwb.SizeY, sz = vwb.SizeZ;
            if (axis == 0)
            {
                if (coord < 0 || coord >= sx) return false;
                for (int z = 0; z < sz; z++)
                for (int y = 0; y < sy; y++)
                {
                    int idx = (z * sy + y) * sx + coord;
                    if (vwb.IsVoxelSolidAtIndex(idx) && roleMask[idx] >= RoleKerfSeparator) return true;
                }
            }
            else if (axis == 2)
            {
                if (coord < 0 || coord >= sz) return false;
                for (int y = 0; y < sy; y++)
                {
                    int row = (coord * sy + y) * sx;
                    for (int x = 0; x < sx; x++)
                    {
                        int idx = row + x;
                        if (vwb.IsVoxelSolidAtIndex(idx) && roleMask[idx] >= RoleKerfSeparator) return true;
                    }
                }
            }
            else if (axis == 1)
            {
                if (coord < 0 || coord >= sy) return false;
                for (int z = 0; z < sz; z++)
                {
                    int row = (z * sy + coord) * sx;
                    for (int x = 0; x < sx; x++)
                    {
                        int idx = row + x;
                        if (vwb.IsVoxelSolidAtIndex(idx) && roleMask[idx] >= RoleKerfSeparator) return true;
                    }
                }
            }
            return false;
        }

        private static bool IsCleanSeparatorSlice(VoxelWoodBlock vwb, byte[] roleMask, int axis, int coord)
        {
            int sx = vwb.SizeX, sy = vwb.SizeY, sz = vwb.SizeZ;
            bool hasKerfOrWaste = false;

            if (axis == 0)
            {
                if (coord <= 0 || coord >= sx - 1) return false;
                for (int z = 0; z < sz; z++)
                for (int y = 0; y < sy; y++)
                {
                    int idx = (z * sy + y) * sx + coord;
                    if (!vwb.IsVoxelSolidAtIndex(idx)) continue;
                    if (roleMask[idx] == RoleProtectedTarget) return false; // Ne coupe jamais a travers un bloc vert
                    if (roleMask[idx] == RoleKerfSeparator) hasKerfOrWaste = true;
                }
            }
            else if (axis == 2)
            {
                if (coord <= 0 || coord >= sz - 1) return false;
                for (int y = 0; y < sy; y++)
                {
                    int row = (coord * sy + y) * sx;
                    for (int x = 0; x < sx; x++)
                    {
                        int idx = row + x;
                        if (!vwb.IsVoxelSolidAtIndex(idx)) continue;
                        if (roleMask[idx] == RoleProtectedTarget) return false;
                        if (roleMask[idx] == RoleKerfSeparator) hasKerfOrWaste = true;
                    }
                }
            }
            return hasKerfOrWaste;
        }

        private static bool HasRemovableVoxelNearPieceEdge(VoxelWoodBlock vwb, byte[] roleMask, PlannedBoardPiece p, int axis, int coord)
        {
            int sx = vwb.SizeX, sy = vwb.SizeY, sz = vwb.SizeZ;
            if (axis == 0 && coord >= 0 && coord < sx)
            {
                for (int z = p.MinZ; z <= p.MaxZ; z++)
                for (int y = p.MinY; y <= p.MaxY; y++)
                {
                    int idx = (z * sy + y) * sx + coord;
                    if (vwb.IsVoxelSolidAtIndex(idx) && roleMask[idx] >= RoleKerfSeparator) return true;
                }
            }
            else if (axis == 2 && coord >= 0 && coord < sz)
            {
                for (int x = p.MinX; x <= p.MaxX; x++)
                for (int y = p.MinY; y <= p.MaxY; y++)
                {
                    int idx = (coord * sy + y) * sx + x;
                    if (vwb.IsVoxelSolidAtIndex(idx) && roleMask[idx] >= RoleKerfSeparator) return true;
                }
            }
            return false;
        }

        private static bool TryFindFreeRect(int spanX, int spanZ, int w, int d, out int bestX, out int bestZ, out int outW, out int outD)
        {
            bestX = 0; bestZ = 0; outW = w; outD = d;
            if (w > spanX || d > spanZ) return false;

            // Parcours en rangees (z d'abord puis x) -> empile proprement cote a cote et bout a bout
            for (int z = 0; z <= spanZ - d; z++)
            {
                for (int x = 0; x <= spanX - w; x++)
                {
                    if (IsRectFreeWithKerf(spanX, spanZ, x, z, w, d))
                    {
                        bestX = x;
                        bestZ = z;
                        return true;
                    }
                }
            }
            return false;
        }

        private static bool IsRectFreeWithKerf(int spanX, int spanZ, int x0, int z0, int w, int d)
        {
            // Verifie le rectangle + 1 voxel de kerf autour vis-a-vis des pieces deja posees!
            int checkX0 = Mathf.Max(0, x0 - KerfVoxels);
            int checkX1 = Mathf.Min(spanX - 1, x0 + w - 1 + KerfVoxels);
            int checkZ0 = Mathf.Max(0, z0 - KerfVoxels);
            int checkZ1 = Mathf.Min(spanZ - 1, z0 + d - 1 + KerfVoxels);

            for (int z = checkZ0; z <= checkZ1; z++)
            {
                int row = z * spanX;
                for (int x = checkX0; x <= checkX1; x++)
                {
                    if (s_occGrid[row + x]) return false;
                }
            }
            return true;
        }

        private static void MarkRectOccupied(int spanX, int spanZ, int x0, int z0, int w, int d)
        {
            for (int z = z0; z < z0 + d && z < spanZ; z++)
            {
                int row = z * spanX;
                for (int x = x0; x < x0 + w && x < spanX; x++)
                    s_occGrid[row + x] = true;
            }
        }
    }
}

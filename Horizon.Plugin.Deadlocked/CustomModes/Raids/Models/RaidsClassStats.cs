using System;
using System.IO;

namespace Horizon.Plugin.Deadlocked.CustomModes.Raids.Models
{
    public class RaidsClassStats
    {
        public const int GRID_CELL_COUNT = 21 * 21;
        public const int PURCHASED_CELLS_MASK_BYTES = (GRID_CELL_COUNT + 7) / 8;
        public const int SERIALIZED_SIZE = sizeof(int) + PURCHASED_CELLS_MASK_BYTES;

        public ulong Experience { get; set; }
        public byte[] PurchasedCellsMask { get; set; } = new byte[PURCHASED_CELLS_MASK_BYTES];

        public bool SetCellPurchased(int cellIndex, bool purchased)
        {
            // bound the storage write; the client owns purchase eligibility
            if (cellIndex < 0 || cellIndex >= GRID_CELL_COUNT) return false;
            if (PurchasedCellsMask == null || PurchasedCellsMask.Length != PURCHASED_CELLS_MASK_BYTES)
            {
                var mask = new byte[PURCHASED_CELLS_MASK_BYTES];
                if (PurchasedCellsMask != null)
                    Array.Copy(PurchasedCellsMask, mask, Math.Min(PurchasedCellsMask.Length, mask.Length));
                PurchasedCellsMask = mask;
            }

            var cellMask = (byte)(1 << (cellIndex % 8));
            if (purchased)
                PurchasedCellsMask[cellIndex / 8] |= cellMask;
            else
                PurchasedCellsMask[cellIndex / 8] &= (byte)~cellMask;
            return true;
        }

        public static void Serialize(BinaryWriter writer, RaidsClassType classType, RaidsClassStats stats)
        {
            writer.Write((int)classType);
            var mask = new byte[PURCHASED_CELLS_MASK_BYTES];
            if (stats?.PurchasedCellsMask != null)
                Array.Copy(stats.PurchasedCellsMask, mask, Math.Min(stats.PurchasedCellsMask.Length, mask.Length));
            
            writer.Write(mask);
        }
    }
}

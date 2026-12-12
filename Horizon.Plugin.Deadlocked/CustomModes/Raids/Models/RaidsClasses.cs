using System.Collections.Generic;

namespace Horizon.Plugin.Deadlocked.CustomModes.Raids.Models
{
    public static class RaidsClasses
    {
        // Keep class ids, order and displayed hero requirements in sync with classes.c.
        // Skill grids and purchase eligibility belong to the client.
        public static readonly List<RaidsClassProgression> Definitions =
        [
            new(RaidsClassType.Sharpshooter),
            new(RaidsClassType.Demolitionist),
            new(RaidsClassType.Juggernaut),
            new(RaidsClassType.Infiltrator, 80),
            new(RaidsClassType.FieldMedic, 40),
        ];

        private const int LevelsPerDisplayTier = 10;

        // Indexed by class id, matching the display titles in classes.c.
        private static readonly string[][] DisplayNames =
        [
            ["Gunner", "Marksman", "Sharpshooter"],
            ["Bomber", "Grenadier", "Demolitionist"],
            ["Brawler", "Berserker", "Juggernaut"],
            ["Scout", "Ranger", "Infiltrator"],
            ["Support", "Combat Medic", "Field Medic"],
        ];

        // Level zero has no Roman numeral; earned levels repeat I-X for each title.
        private static readonly string[] ClassLevelSuffixes = ["", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X"];

        public static string GetName(RaidsClassType classType, int level)
        {
            int index = (int)classType;
            if (index < 0 || index >= DisplayNames.Length || level < 0 || level > RaidsCustomMode.MAX_CLASS_LEVEL)
                return "Unknown";
            int tier = level > 0 ? (level - 1) / LevelsPerDisplayTier : 0;
            return DisplayNames[index][tier];
        }

        public static string GetLevelSuffix(int level)
        {
            if (level == 0) return string.Empty;
            if (level < 0 || level > RaidsCustomMode.MAX_CLASS_LEVEL) return "--";
            return ClassLevelSuffixes[(level - 1) % LevelsPerDisplayTier + 1];
        }
    }
}

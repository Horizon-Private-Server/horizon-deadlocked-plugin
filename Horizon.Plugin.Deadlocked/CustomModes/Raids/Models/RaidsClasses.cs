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

        // Match the in-game class suffixes: level zero has no Roman numeral.
        private static readonly string[] ClassLevelSuffixes = ["", "I", "II", "III", "IV", "V", "VI", "VII", "VIII", "IX", "X"];

        public static string GetName(RaidsClassType classType)
        {
            return classType switch
            {
                RaidsClassType.FieldMedic => "Field Medic",
                _ => classType.ToString()
            };
        }

        public static string GetLevelSuffix(int level)
        {
            return level >= 0 && level < ClassLevelSuffixes.Length ? ClassLevelSuffixes[level] : string.Empty;
        }
    }
}

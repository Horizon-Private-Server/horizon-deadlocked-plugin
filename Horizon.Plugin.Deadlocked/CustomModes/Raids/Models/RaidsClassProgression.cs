using System;
using System.Collections.Generic;
using System.Linq;

namespace Horizon.Plugin.Deadlocked.CustomModes.Raids.Models
{
    public class RaidsClassProgression
    {
        public RaidsClassType ClassType { get; set; }
        public int RequiredHeroLevel { get; set; }

        public RaidsClassProgression(RaidsClassType classType, int requiredHeroLevel = 0)
        {
            ClassType = classType;
            RequiredHeroLevel = requiredHeroLevel;
        }

        public bool IsUnlocked(RaidsAccount account)
        {
            return RaidsAccount.GetAccountLevelFromXp(account.Experience) + 1 >= RequiredHeroLevel;
        }

        public int GetClassLevelFromXp(ulong xp)
        {
            int level = 0;
            while (level < RaidsCustomMode.MAX_CLASS_LEVEL && GetClassXpFromLevel(level + 1) <= xp)
                ++level;
            return level;
        }

        public ulong GetClassXpFromLevel(int level)
        {
            if (level <= 0) return 0;
            if (level > RaidsCustomMode.MAX_CLASS_LEVEL) level = RaidsCustomMode.MAX_CLASS_LEVEL;
            return (ulong)(40 * level * level * level + 250 * level);
        }
    }
}

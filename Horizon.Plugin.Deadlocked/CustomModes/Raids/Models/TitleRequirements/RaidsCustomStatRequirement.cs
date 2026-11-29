using System;

namespace Horizon.Plugin.Deadlocked.CustomModes.Raids.Models.TitleRequirements
{
    public sealed record RaidsCustomStatRequirement(string MapFilename, string StorageKey, uint Count, string Label)
        : RaidsTitleRequirement(Count)
    {
        public override uint GetProgress(RaidsBank bank) =>
            bank.MapStats.TryGetValue(MapFilename, out var map) ? (uint)Math.Max(0, map.GetCustomStat(StorageKey)) : 0;

        public override string GetDescription(RaidsBank bank) => $"{Label} on {GetMapName(bank, MapFilename)}";
    }
}

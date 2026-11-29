using Horizon.Plugin.Deadlocked.CustomModes.Raids.Messages;
using Horizon.Plugin.Deadlocked.CustomModes.Raids.Models;
using Server.Medius.Models;
using System.Collections.Generic;
using System.IO;

namespace Horizon.Plugin.Deadlocked.CustomModes.Raids
{
    public partial class RaidsCustomMode
    {
        public void OnClientSyncStats(RaidsSyncStatsRequest request, ClientObject client)
        {
            if (client.CurrentGame == null || string.IsNullOrWhiteSpace(request.MapFilename)
                || request.MapFilename.Length >= 64 || request.Count != request.Stats.Count) return;

            var bank = GetBank(client);
            if (bank == null) return;

            lock (_contractLock)
            {
                var map = bank.MapStats.GetValueOrDefault(request.MapFilename);
                if (request.Write != 0)
                {
                    bool changed = false;
                    foreach (var stat in request.Stats)
                    {
                        if (stat.Value == (map?.GetCustomStat(stat.StorageKey) ?? 0)) continue;
                        if (map == null)
                            bank.MapStats[request.MapFilename] = map = new RaidsMapStats();
                        map.CustomStats[stat.StorageKey] = stat.Value;
                        changed = true;
                    }
                    if (changed) Player.SavePlayerMetadata(client);
                    return;
                }

                if (request.ReplyAddress == 0) return;

                using var stream = new MemoryStream();
                using var writer = new BinaryWriter(stream);
                writer.Write(request.RequestId);
                writer.Write(request.Offset);
                writer.Write(request.Count);
                foreach (var stat in request.Stats)
                    writer.Write(map?.GetCustomStat(stat.StorageKey) ?? 0);

                client.Queue(RT.Models.RT_MSG_SERVER_MEMORY_POKE.FromPayload(request.ReplyAddress, stream.ToArray()));
            }
        }
    }
}

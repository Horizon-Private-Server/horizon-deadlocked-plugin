using Horizon.Plugin.Deadlocked.CustomModes.Raids.Models;
using Horizon.Plugin.Deadlocked.CustomModes.Raids.Messages;
using Server.Medius.Models;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Horizon.Plugin.Deadlocked.CustomModes.Raids
{
    public partial class RaidsCustomMode
    {
        public void OnClientRequestEquippedClassProgress(RaidsGetEquippedClassProgressRequest request, ClientObject client)
        {
            var bank = GetBank(client);
            if (bank == null) return;

            // send to client
            using (var ms = new MemoryStream(2048))
            {
                using (var writer = new BinaryWriter(ms))
                {
                    var raidsClass = bank.Account.GetEquippedClass();
                    var stats = bank.Account.GetEquippedClassStats();
                    RaidsClassStats.Serialize(writer, raidsClass?.ClassType ?? (RaidsClassType)(-1), stats);
                    client.Queue(RT.Models.RT_MSG_SERVER_MEMORY_POKE.FromPayload(request.DestAddress, ms.GetBuffer().AsSpan(0, (int)ms.Length).ToArray()));
                    client.Queue(RT.Models.RT_MSG_SERVER_MEMORY_POKE.FromPayload(request.DestHasFlagAddress, BitConverter.GetBytes(1)));
                    client.Queue(RT.Models.RT_MSG_SERVER_MEMORY_POKE.FromPayload(request.DestTimeFlagAddress, new byte[8]));
                }
            }

            // save
            Player.SavePlayerMetadata(client);
        }

        public void OnClientRequestAllClassProgress(RaidsGetAllClassProgressRequest request, ClientObject client)
        {
            if (request.Offset < 0 || request.Count < 0 || request.Offset > MAX_CLASSES || request.Count > MAX_CLASSES - request.Offset) return;

            var bank = GetBank(client);
            if (bank == null) return;

            using var ms = new MemoryStream();
            using var writer = new BinaryWriter(ms);
            for (int i = request.Offset; i < request.Offset + request.Count; ++i)
            {
                var raidsClass = RaidsClasses.Definitions.ElementAtOrDefault(i);
                var classType = raidsClass?.ClassType ?? (RaidsClassType)(-1);
                var stats = bank.Account.ClassStats.GetValueOrDefault(classType);
                RaidsClassStats.Serialize(writer, classType, stats);
            }
            client.Queue(RT.Models.RT_MSG_SERVER_MEMORY_POKE.FromPayload(request.DestAddress, ms.ToArray()));
            client.Queue(RT.Models.RT_MSG_SERVER_MEMORY_POKE.FromPayload(request.DestHasFlagAddress, BitConverter.GetBytes(1)));
            client.Queue(RT.Models.RT_MSG_SERVER_MEMORY_POKE.FromPayload(request.DestTimeFlagAddress, new byte[8]));

            // save
            Player.SavePlayerMetadata(client);
        }

        public void OnClientSpendClassSkillPoint(RaidsClassSkillRequest request, ClientObject client)
        {
            var bank = GetBank(client, initialize: false);
            if (bank == null) return;
            var stats = bank.Account.GetClassStats(request.ClassType);
            if (!stats.SetCellPurchased(request.CellIndex, request.Purchased)) return;

            Player.SavePlayerMetadata(client);
        }

        public void OnClientResetClassSkills(RaidsResetClassSkillsRequest request, ClientObject client)
        {
            var bank = GetBank(client, initialize: false);
            if (bank == null) return;
            var stats = bank.Account.GetClassStats(request.ClassType);
            stats.PurchasedCellsMask = new byte[RaidsClassStats.PURCHASED_CELLS_MASK_BYTES];
            Player.SavePlayerMetadata(client);
        }
    }
}

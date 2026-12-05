using Horizon.Plugin.Deadlocked.Messages;
using Server.Common.Stream;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace Horizon.Plugin.Deadlocked.CustomModes.Raids.Messages
{
    public class RaidsSyncStatsRequest : BasePluginMessage
    {
        public const int MaxStats = 16;
        public const int PageSize = 10;
        public const int StorageKeySize = 32;

        public override byte CustomMsgId => 81;
        public override bool SkipEncryption { get => true; set { } }

        public uint ReplyAddress { get; set; }
        public uint RequestId { get; set; }
        public uint Write { get; set; }
        public ushort Offset { get; set; }
        public ushort Count { get; set; }
        public string MapFilename { get; set; }
        public List<(string StorageKey, int Value)> Stats { get; } = new();

        public static bool IsValidStorageKey(string key) =>
            !string.IsNullOrEmpty(key) && key.Length < StorageKeySize
            && key.All(c => c is >= 'a' and <= 'z' or >= 'A' and <= 'Z' or >= '0' and <= '9' or '_');

        public override void Deserialize(MessageReader reader)
        {
            base.Deserialize(reader);

            ReplyAddress = reader.ReadUInt32();
            RequestId = reader.ReadUInt32();
            Write = reader.ReadUInt32();
            Offset = reader.ReadUInt16();
            Count = reader.ReadUInt16();
            MapFilename = reader.ReadString(64);
            if (Write > 1 || Count == 0 || Count > PageSize || Offset >= MaxStats || Count > MaxStats - Offset)
                throw new InvalidDataException("Invalid custom stat page.");
            if (reader.BaseStream.Length - reader.BaseStream.Position < Count * (sizeof(int) + StorageKeySize))
                throw new InvalidDataException("Truncated custom stat page.");

            for (var i = 0; i < Count; ++i)
            {
                var value = reader.ReadInt32();
                var key = reader.ReadString(StorageKeySize);
                if (!IsValidStorageKey(key) || Stats.Any(x => x.StorageKey == key))
                    throw new InvalidDataException("Invalid or duplicate custom stat storage key.");
                Stats.Add((key, value));
            }
        }

        protected override void SerializePayload(MessageWriter writer)
        {
            throw new NotImplementedException();
        }
    }
}

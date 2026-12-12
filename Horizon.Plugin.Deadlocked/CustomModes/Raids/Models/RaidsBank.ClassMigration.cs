using Newtonsoft.Json;
using Newtonsoft.Json.Linq;
using System;
using System.Collections.Generic;
using System.Linq;

namespace Horizon.Plugin.Deadlocked.CustomModes.Raids.Models
{
    public partial class RaidsBank
    {
        private const int UnifiedClassesVersion = 11;

        // Only used to read accounts saved before unified class progression.
        private enum LegacyClassType
        {
            Gunner = 0,
            Melee = 1,
            Grenadier = 2,
            Support = 3,
            Scout = 4,
            Marksman = 5,
            Bomber = 6,
            Juggernaut = 7,
            Demolitionist = 8,
            FieldMedic = 9,
            Infiltrator = 10,
            Sharpshooter = 11,
            Brawler = 12,
        }

        private sealed class LegacyAccount : RaidsAccount
        {
            public new LegacyClassType EquippedClass { get; set; }
            public new Dictionary<LegacyClassType, RaidsClassStats> ClassStats { get; set; } = new();

            public void PrepareForMigration()
            {
                // Earlier migrations still read these through the base account model.
                base.EquippedClass = (RaidsClassType)(int)EquippedClass;
                base.ClassStats = ClassStats.ToDictionary(p => (RaidsClassType)(int)p.Key, p => p.Value ?? new RaidsClassStats());
            }
        }

        private static bool IsUnusedLegacyClass(LegacyClassType type, RaidsClassStats stats)
        {
            // The old client had 16 slots but only 13 defined classes.
            return (int)type >= 13 && (int)type < 16 && (stats?.Experience ?? 0) == 0;
        }

        private static RaidsClassType GetUnifiedClass(LegacyClassType type)
        {
            return type switch
            {
                LegacyClassType.Gunner or LegacyClassType.Marksman or LegacyClassType.Sharpshooter => RaidsClassType.Sharpshooter,
                LegacyClassType.Bomber or LegacyClassType.Grenadier or LegacyClassType.Demolitionist => RaidsClassType.Demolitionist,
                LegacyClassType.Brawler or LegacyClassType.Melee or LegacyClassType.Juggernaut => RaidsClassType.Juggernaut,
                LegacyClassType.Scout or LegacyClassType.Infiltrator => RaidsClassType.Infiltrator,
                LegacyClassType.Support or LegacyClassType.FieldMedic => RaidsClassType.FieldMedic,
                _ => throw new JsonSerializationException($"Unknown saved Raids class: {type}."),
            };
        }

        // Class consolidation test builds also saved version 10 with current ids.
        private static bool HasUnifiedClasses(JObject account)
        {
            if (account?["EquippedClass"]?.Type != JTokenType.Integer) return false;
            var equipped = account["EquippedClass"].ToObject<RaidsClassType>();
            if (!Enum.IsDefined(equipped)) return false;
            if (account["ClassStats"] is not JObject classes || classes.Property(equipped.ToString()) == null) return false;
            
            return classes.Properties().All(p => Enum.TryParse<RaidsClassType>(p.Name, out var type)
                && Enum.IsDefined(type) && p.Name == type.ToString()
                && p.Value is JObject stats && stats["PurchasedCellsMask"] != null);
        }

        public sealed class ClassMigrationConverter : JsonConverter<RaidsBank>
        {
            public override bool CanWrite => false;

            public override RaidsBank ReadJson(JsonReader reader, Type objectType, RaidsBank existingValue,
                bool hasExistingValue, JsonSerializer serializer)
            {
                if (reader.TokenType == JsonToken.Null) return null;
                var json = JObject.Load(reader);
                var account = json["Account"];
                json.Remove("Account");

                var bank = new RaidsBank();
                using (var bankReader = json.CreateReader())
                    serializer.Populate(bankReader, bank);

                if (bank.Initialized && bank.Version < UnifiedClassesVersion && !HasUnifiedClasses(account as JObject))
                {
                    var legacy = account?.ToObject<LegacyAccount>(serializer)
                        ?? throw new JsonSerializationException("Saved Raids account is missing.");
                    
                    legacy.ClassStats ??= new();
                    if (account["ClassStats"] is JObject saved && saved.Count != legacy.ClassStats.Count)
                        throw new JsonSerializationException("Duplicate saved Raids class keys.");
                    
                    GetUnifiedClass(legacy.EquippedClass);
                    foreach (var stats in legacy.ClassStats)
                        if (!IsUnusedLegacyClass(stats.Key, stats.Value)) GetUnifiedClass(stats.Key);
                    
                    if (bank.ContractStore != null)
                        foreach (var receipt in bank.ContractStore.Receipts.Values.Where(r => r != null && r.ClassType >= 0))
                            GetUnifiedClass((LegacyClassType)receipt.ClassType);
                    
                    legacy.PrepareForMigration();
                    bank.Account = legacy;
                }
                else if (account != null)
                {
                    bank.Account = account.ToObject<RaidsAccount>(serializer);
                }
                return bank;
            }

            public override void WriteJson(JsonWriter writer, RaidsBank value, JsonSerializer serializer)
                => throw new NotSupportedException();
        }

        private void MigrateClassProgression()
        {
            var experience = new Dictionary<RaidsClassType, ulong>();
            bool legacyClasses = Account is LegacyAccount;
            foreach (var stats in Account.ClassStats)
            {
                if (legacyClasses && IsUnusedLegacyClass((LegacyClassType)(int)stats.Key, stats.Value)) continue;
                var type = legacyClasses ? GetUnifiedClass((LegacyClassType)(int)stats.Key) : stats.Key;
                var total = experience.GetValueOrDefault(type);
                experience[type] = total + Math.Min(stats.Value?.Experience ?? 0, ulong.MaxValue - total);
            }

            if (Account is LegacyAccount legacy)
            {
                // Copy shared account fields without duplicating their definitions in the legacy model.
                var shared = JObject.Parse(JsonConvert.SerializeObject(legacy));
                shared.Remove("ClassStats");
                shared.Remove("EquippedClass");
                Account = shared.ToObject<RaidsAccount>();
                Account.EquippedClass = GetUnifiedClass(legacy.EquippedClass);
                
                if (ContractStore != null)
                    foreach (var receipt in ContractStore.Receipts.Values.Where(r => r != null && r.ClassType >= 0))
                        receipt.ClassType = (int)GetUnifiedClass((LegacyClassType)receipt.ClassType);
            }

            Account.ClassStats = new Dictionary<RaidsClassType, RaidsClassStats>();
            foreach (var definition in RaidsClasses.Definitions)
            {
                Account.ClassStats[definition.ClassType] = new RaidsClassStats
                {
                    Experience = Math.Min(experience.GetValueOrDefault(definition.ClassType),
                        definition.GetClassXpFromLevel(RaidsCustomMode.MAX_CLASS_LEVEL)),
                };
            }

            var equipped = Account.GetEquippedClass();
            if (equipped == null || !equipped.IsUnlocked(Account))
                Account.EquippedClass = RaidsClassType.Sharpshooter;
        }
    }
}

using DotNetty.Common.Internal.Logging;
using Horizon.Plugin.Deadlocked.CustomModes;
using Horizon.Plugin.Deadlocked.CustomModes.Raids;
using Horizon.Plugin.Deadlocked.Messages;
using Horizon.Plugin.Deadlocked.CustomModes.Raids.Messages;
using RT.Common;
using RT.Models;
using Server.Common;
using Server.Common.Stream;
using Server.Medius;
using Server.Plugins.Interface;
using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.RegularExpressions;
using System.Threading.Tasks;

namespace Horizon.Plugin.Deadlocked
{
    public class Plugin : IPlugin
    {
        public static string WorkingDirectory = null;
        public static IPluginHost Host = null;
        public static readonly int[] SupportedAppIds = { 11184 };
        public static PluginDatabase Database = null;

        private static bool hasQueriedAppSettings = false;
        private static DateTime timeLastQueriedAppSettings = DateTime.MinValue;
        private static readonly AppSettings defaultAppSettings = new AppSettings(0);
        private static Dictionary<int, AppSettings> appSettingsByAppId = new Dictionary<int, AppSettings>();

        public static AppSettings GetAppSettingsOrDefault(int appId)
        {
            if (appSettingsByAppId.TryGetValue(appId, out var settings))
                return settings;

            return defaultAppSettings;
        }

        public Task Start(string workingDirectory, IPluginHost host)
        {
            WorkingDirectory = workingDirectory;
            Host = host;
            Database = new PluginDatabase(workingDirectory);

            //
            host.RegisterAction(PluginEvent.TICK, OnTick);
            host.RegisterAction(PluginEvent.MEDIUS_PLAYER_ON_GET_POLICY, OnPlayerLoggedIn);
            host.RegisterAction(PluginEvent.MEDIUS_PLAYER_ON_LOGGED_OUT, OnPlayerLoggedOut);
            host.RegisterAction(PluginEvent.MEDIUS_GAME_ON_CREATED, OnGameCreated);
            host.RegisterAction(PluginEvent.MEDIUS_GAME_ON_DESTROYED, OnGameDestroyed);
            host.RegisterAction(PluginEvent.MEDIUS_GAME_ON_STARTED, OnGameStarted);
            host.RegisterAction(PluginEvent.MEDIUS_GAME_ON_ENDED, OnGameEnded);
            host.RegisterAction(PluginEvent.MEDIUS_GAME_ON_HOST_LEFT, OnHostLeftGame);
            host.RegisterAction(PluginEvent.MEDIUS_GAME_ON_PLAYER_JOIN_RESPONSE, OnGamePlayerJoinResponse);
            host.RegisterAction(PluginEvent.MEDIUS_PLAYER_ON_JOINED_GAME, OnPlayerJoinedGame);
            host.RegisterAction(PluginEvent.MEDIUS_PLAYER_ON_LEFT_GAME, OnPlayerLeftGame);
            host.RegisterAction(PluginEvent.MEDIUS_PLAYER_ON_CHAT_MESSAGE, OnPlayerChatMessage);
            host.RegisterAction(PluginEvent.MEDIUS_PLAYER_POST_WIDE_STATS, OnPlayerPostWideStats);
            host.RegisterMediusMessageAction(NetMessageTypes.MessageClassDME, 7, OnRecvCustomMessage);
            host.RegisterMediusMessageAction(NetMessageTypes.MessageClassLobby, (byte)MediusLobbyMessageIds.UpdateClanStats, OnRecvUpdateClanStats);
            host.RegisterMediusMessageAction(NetMessageTypes.MessageClassLobbyExt, (byte)MediusLobbyExtMessageIds.DnasSignaturePost, OnRecvDnasSignaturePost);
            host.RegisterMediusMessageAction(NetMessageTypes.MessageClassLobbyExt, (byte)MediusLobbyExtMessageIds.GameList_ExtraInfo, OnRecvGameListExtraInfo);
            host.RegisterMessageAction(RT_MSG_TYPE.RT_MSG_SERVER_CHEAT_QUERY, OnRecvCheatQuery);

            return Task.CompletedTask;
        }

        async Task OnTick(PluginEvent eventId, object data)
        {
            // try and get app settings
            if (!hasQueriedAppSettings && await Server.Medius.Program.Database.AmIAuthenticated() && !String.IsNullOrEmpty(Server.Medius.Program.Database.GetUsername()))
            {
                foreach (var supportedAppId in SupportedAppIds)
                {
                    var appSettings = await Server.Medius.Program.Database.GetServerSettings(supportedAppId);
                    if (!appSettingsByAppId.TryGetValue(supportedAppId, out var settings))
                        appSettingsByAppId.Add(supportedAppId, settings = new AppSettings(supportedAppId));

                    settings.SetSettings(appSettings);
                    
                    // send fully parsed settings to server
                    await Server.Medius.Program.Database.SetServerSettings(supportedAppId, settings.GetSettings());
                }

                Host.Log(InternalLogLevel.WARN, $"ADDED APPSETTINGS FOR {Server.Medius.Program.Database.GetUsername()}");
                hasQueriedAppSettings = true;
                timeLastQueriedAppSettings = DateTime.UtcNow;
            }
            else if (hasQueriedAppSettings && (DateTime.UtcNow - timeLastQueriedAppSettings).TotalMinutes > 1)
            {
                timeLastQueriedAppSettings = DateTime.UtcNow;

                foreach (var supportedAppId in SupportedAppIds)
                {
                    var appSettings = await Server.Medius.Program.Database.GetServerSettings(supportedAppId);
                    if (!appSettingsByAppId.TryGetValue(supportedAppId, out var settings))
                        appSettingsByAppId.Add(supportedAppId, settings = new AppSettings(supportedAppId));

                    settings.SetSettings(appSettings);
                }
            }

            await Database.Tick();
            await Player.Tick();
            //await Queue.Tick();
        }

        Task OnPlayerLoggedIn(PluginEvent eventId, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnPlayerRequestArgs)data;
            if (msg.Player == null)
                return Task.CompletedTask;
            if (!SupportedAppIds.Contains(msg.Player.ApplicationId))
                return Task.CompletedTask;

            _ = Task.Run(async () =>
            {
                await Downloader.OnPlayerLoggedIn(msg.Player);
                await Patch.QueryForPatch(msg.Player);
                //await Queue.OnPlayerLoggedIn(msg.Player);
            });

            return Task.CompletedTask;
        }

        Task OnPlayerLoggedOut(PluginEvent eventId, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnPlayerArgs)data;
            if (msg.Player == null)
                return Task.CompletedTask;
            if (!SupportedAppIds.Contains(msg.Player.ApplicationId))
                return Task.CompletedTask;

            _ = Task.Run(async () =>
            {
                await Downloader.OnPlayerLoggedOut(msg.Player);
                await Player.OnPlayerLoggedOut(msg.Player);
                //await Queue.OnPlayerLoggedOut(msg.Player);
            });

            return Task.CompletedTask;
        }

        Task OnPlayerChatMessage(PluginEvent eventId, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnPlayerChatMessageArgs)data;
            if (msg.Player == null || msg.Player.CurrentChannel == null)
                return Task.CompletedTask;
            if (!SupportedAppIds.Contains(msg.Player.ApplicationId))
                return Task.CompletedTask;

            return Chat.OnChatMessage(msg.Player, msg.Message);
        }

        Task OnGameStarted(PluginEvent eventId, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnGameArgs)data;
            if (msg.Game == null)
                return Task.CompletedTask;
            if (!SupportedAppIds.Contains(msg.Game.ApplicationId))
                return Task.CompletedTask;

            _ = Game.OnGameStarted(msg.Game);
            return Task.CompletedTask;
        }

        Task OnGameEnded(PluginEvent eventId, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnGameArgs)data;
            if (msg.Game == null)
            {
                Plugin.Host.Log(DotNetty.Common.Internal.Logging.InternalLogLevel.ERROR, $"OnGameEnd with no game");
                return Task.CompletedTask;
            }
            if (!SupportedAppIds.Contains(msg.Game.ApplicationId))
                return Task.CompletedTask;

            return Game.OnGameEnded(msg.Game);
        }

        Task OnGameDestroyed(PluginEvent eventId, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnGameArgs)data;
            if (msg.Game == null)
                return Task.CompletedTask;
            if (!SupportedAppIds.Contains(msg.Game.ApplicationId))
                return Task.CompletedTask;

            return Game.OnGameDestroyed(msg.Game);
        }

        Task OnGameCreated(PluginEvent eventId, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnPlayerGameArgs)data;
            if (msg.Player == null || msg.Game == null)
                return Task.CompletedTask;
            if (!SupportedAppIds.Contains(msg.Player.ApplicationId))
                return Task.CompletedTask;

            var client = msg.Player;
            var game = msg.Game;
            var playerExtraInfo = Player.GetPlayerExtraInfo(client.AccountId);

            // reset map version
            playerExtraInfo.CurrentMapVersion = 0;

            return Task.CompletedTask;
        }

        Task OnHostLeftGame(PluginEvent eventId, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnPlayerGameArgs)data;
            if (msg.Player == null || msg.Game == null)
                return Task.CompletedTask;
            if (!SupportedAppIds.Contains(msg.Player.ApplicationId))
                return Task.CompletedTask;

            // close world if host left staging
            //if (msg.Game.WorldStatus == MediusWorldStatus.WorldStaging)
            //    return msg.Game.SetWorldStatus(MediusWorldStatus.WorldClosed);

            return Task.CompletedTask;
        }

        Task OnGamePlayerJoinResponse(PluginEvent eventId, object data)
        {
            // deadlocked clients will lag out if joining too fast
            // dumb fix for that
            //return Task.Delay(500);
            return Task.CompletedTask;
        }
        
        Task OnPlayerJoinedGame(PluginEvent eventId, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnPlayerGameArgs)data;
            if (msg.Player == null || msg.Game == null)
                return Task.CompletedTask;
            if (!SupportedAppIds.Contains(msg.Player.ApplicationId))
                return Task.CompletedTask;

            var client = msg.Player;
            var game = msg.Game;
            var playerExtraInfo = Player.GetPlayerExtraInfo(client.AccountId);

            // reset map version
            playerExtraInfo.CurrentMapVersion = 0;

            // pass to game
            _ = Game.PlayerJoined(client, game);
            return Task.CompletedTask;
        }

        Task OnPlayerLeftGame(PluginEvent eventId, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnPlayerGameArgs)data;
            if (msg.Player == null || msg.Game == null)
                return Task.CompletedTask;
            if (!SupportedAppIds.Contains(msg.Player.ApplicationId))
                return Task.CompletedTask;

            var client = msg.Player;
            var game = msg.Game;
            var playerExtraInfo = Player.GetPlayerExtraInfo(client.AccountId);

            // reset map version
            playerExtraInfo.CurrentMapVersion = 0;

            // pass to game
            _ = Game.PlayerLeft(client, game);
            return Task.CompletedTask;
        }

        Task OnPlayerPostWideStats(PluginEvent eventId, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnPlayerWideStatsArgs)data;
            if (msg.Player == null || msg.Game == null)
                return Task.CompletedTask;
            if (!SupportedAppIds.Contains(msg.Player.ApplicationId))
                return Task.CompletedTask;

            // pass to game
            return Game.OnPlayerPostWideStats(msg);
        }

        async Task OnRecvCheatQuery(RT_MSG_TYPE msgId, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnMessageArgs)data;
            if (msg.Ignore || !msg.IsIncoming || msg.Player == null)
                return;

            if (!SupportedAppIds.Contains(msg.Player.ApplicationId))
                return;

            var cheatQuery = msg.Message as RT_MSG_SERVER_CHEAT_QUERY;
            if (cheatQuery == null)
                return;

            switch (cheatQuery.SequenceId)
            {
                case 101:
                    {
                        msg.Ignore = true;
                        await Patch.QueryForPatchResponse(msg.Player, cheatQuery);
                        break;
                    }
                default:
                    {
                        Host.Log(InternalLogLevel.WARN, $"Unhandled cheat query sequence id {cheatQuery.SequenceId}: {msg}");
                        break;
                    }
            }
        }

        async Task OnRecvCustomMessage(NetMessageTypes msgClass, byte msgType, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnMediusMessageArgs)data;
            if (msg.Ignore || !msg.IsIncoming || msg.Player == null)
                return;
            if (!SupportedAppIds.Contains(msg.Player.ApplicationId))
                return;

            var contents = (msg.Message as RawMediusMessage).Contents;
            var customMsgId = contents[0];
            msg.Ignore = true;

            using (var ms = new MemoryStream(contents, false))
            {
                using (var reader = new MessageReader(ms))
                {
                    // cgm custom messages begin at 100
                    if (customMsgId >= 100)
                    {
                        reader.ReadInt32(); // skip custom msg id
                        var game = msg.Player.CurrentGame;
                        if (game != null)
                        {
                            var metadata = await Game.GetGameMetadata(game);
                            if (metadata != null)
                            {
                                var mode = Modes.FindCustomModeById(metadata.GetRealCustomModeId());
                                if (mode != null)
                                    await mode.OnRecvCustomMessage(msg.Player, customMsgId, reader);
                            }
                        }
                    }
                    else
                    {
                        switch (customMsgId)
                        {
                            case 2: // request IRX modules
                                {
                                    var irxModulesRequest = new MapModulesRequestMessage();
                                    irxModulesRequest.Deserialize(reader);
                                    await Maps.SendMapModules(msg.Player, irxModulesRequest.Module1Start, irxModulesRequest.Module2Start);
                                    break;
                                }
                            case 4: // player responds with map override version
                                {
                                    var request = new SetMapOverrideResponseMessage();
                                    request.Deserialize(reader);

                                    await Player.SetPlayerMapVersion(msg.Player, request.MapFilename, request.ClientMapVersion);
                                    break;
                                }
                            case 5: // game started
                                {
                                    var game = msg.Player.CurrentGame;
                                    if (game != null && game.Host == msg.Player && game.WorldStatus == MediusWorldStatus.WorldStaging)
                                        await game.SetWorldStatus(MediusWorldStatus.WorldActive);
                                    break;
                                }
                            case 6: // set player patch config
                                {
                                    var request = new SetPlayerPatchConfigRequestMessage();
                                    request.Deserialize(reader);
                                    await Player.SetPatchConfig(msg.Player, request.Config);
                                    break;
                                }
                            case 7: // request patch
                                {
                                    await Patch.SendPatch(msg.Player);
                                    break;
                                }
                            case 9: // set player patch config
                                {
                                    if (msg.Player.CurrentGame != null && msg.Player.CurrentGame.Host == msg.Player) // && msg.Player.CurrentGame.WorldStatus <= MediusWorldStatus.WorldStaging)
                                    {
                                        var request = new SetGameConfigRequestMessage();
                                        request.Deserialize(reader);

                                        // try to update game config
                                        var changes = new Dictionary<string, string>();
                                        if (await Game.SetGameConfig(msg.Player.CurrentGame, request.Config, request.CustomMapConfig, changes))
                                        {
                                            // send new game config to other players in lobby
                                            await Game.BroadcastGameConfig(msg.Player.CurrentGame, changes: changes);
                                        }
                                    }
                                    break;
                                }
                            case 11: // 
                                {
                                    if (msg.Player.CurrentGame != null)
                                    {
                                        var request = new SetGameStateRequestMessage();
                                        request.Deserialize(reader);
                                        await Game.SetGameState(msg.Player.CurrentGame, request.State);
                                    }
                                    break;
                                }
                            case 12: // request for current custom map override
                                {
                                    var requestMessage = new GetMapOverrideRequestMessage();
                                    requestMessage.Deserialize(reader);
                                    await Game.SendMapOverride(msg.Player);
                                    break;
                                }
                            case 14: // download data response
                                {
                                    var downloadDataResponse = new DataDownloadResponseMessage();
                                    downloadDataResponse.Deserialize(reader);
                                    await Downloader.OnDataDownloadResponse(msg.Player, downloadDataResponse);
                                    break;
                                }
                            case 15: // update game data
                                {
                                    var request = new SetGameDataRequestMessage();
                                    request.Deserialize(reader);
                                    await Game.UpdateGameData(msg.Player, msg.Player.CurrentGame, request);
                                    break;
                                }
                            case 21: // game reached end scoreboard
                                {
                                    var game = msg.Player.CurrentGame;
                                    if (game != null && game.WorldStatus == MediusWorldStatus.WorldActive)
                                    {
                                        await game.SetWorldStatus(MediusWorldStatus.WorldClosed);
                                        await Game.OnGameComplete(game);
                                        await Program.Database.UpdateGame(game.ToGameDTO());
                                    }
                                    break;
                                }
                            case 22: // player request enter queue
                                {
                                    //var request = new QueueBeginRequestMessage();
                                    //request.Deserialize(reader);
                                    //await Queue.OnQueueRequest(msg.Player, request.QueueId);
                                    break;
                                }
                            case 24: // player request queue information
                                {
                                    //await Queue.OnGetMyQueue(msg.Player);
                                    break;
                                }
                            case 29: // player cast vote
                                {
                                    var request = new VoteRequestMessage();
                                    request.Deserialize(reader);
                                    var game = msg.Player.CurrentGame;
                                    //if (game is CompGame compGame)
                                    //    await compGame.Vote(msg.Player, request);
                                    break;
                                }
                            case 36: // client wants custom mode payload
                                {
                                    var request = new CustomModePayloadRequest();
                                    request.Deserialize(reader);
                                    var game = msg.Player.CurrentGame;
                                    if (game != null)
                                    {
                                        await Game.SendGameMode(game, msg.Player);
                                        msg.Player.Queue(new CustomModePayloadResponse());
                                    }
                                    break;
                                }
                            case 39: // request boot elf
                                {
                                    var request = new BootElfRequestMessage();
                                    request.Deserialize(reader);
                                    
                                    switch (request.BootElfId)
                                    {
                                        case 0: // elf loader
                                            {
                                                var elfloaderPatch = Patch.PatchSetups.FirstOrDefault(x => x.AppId == -1);
                                                _ = Patch.Apply(msg.Player, elfloaderPatch).ContinueWith(async (_) =>
                                                {
                                                    await Task.Delay(1000);

                                                    var bytes = File.ReadAllBytes(Path.Combine(Plugin.WorkingDirectory, "bin/mapdownloader.packed.elf"));
                                                    var payload = new Payload(0x00085000, bytes);
                                                    await Downloader.InitiateDataDownload(client: msg.Player, 401, new Payload[] { payload }, (client, id) =>
                                                    {
                                                        client.Queue(new BootElfResponseMessage()
                                                        {
                                                            BootElfId = request.BootElfId,
                                                            Address = payload.Address,
                                                            Size = (uint)payload.Data.Length
                                                        });

                                                        return Task.CompletedTask;
                                                    });
                                                });
                                                break;
                                            }
                                        case 1: // map downloader
                                            {
                                                var mapdownloaderPatch = Patch.PatchSetups.FirstOrDefault(x => x.AppId == -2);
                                                _ = Patch.Apply(msg.Player, mapdownloaderPatch);
                                                break;
                                            }
                                    }


                                    break;
                                }
                            case 41: // set client type
                                {
                                    var request = new SetClientTypeRequestMessage();
                                    request.Deserialize(reader);

                                    // send to db
                                    await Program.Database.PostMachineId(msg.Player.AccountId, BitConverter.ToString(request.MachineId));

                                    // set client type
                                    await Player.SetClientType(msg.Player, request.ClientType);
                                    break;
                                }
                            case 42: // player picked up horizon bolt
                                {
                                    var request = new PlayerPickedUpHorizonBoltMessage();
                                    request.Deserialize(reader);

                                    // make sure the scavenger hunt is live
                                    var appSettings = GetAppSettingsOrDefault(msg.Player.ApplicationId);
                                    if (DateTime.UtcNow >= appSettings.ScavengerHuntBeginDate && DateTime.UtcNow < appSettings.ScavengerHuntEndDate)
                                    {
                                        await Player.OnPickedUpHorizonBolt(msg.Player);
                                    }
                                    break;
                                }
                            case 43: // request scavenger hunt settings
                                {
                                    var request = new GetScavengerHuntSettingsRequestMessage();
                                    request.Deserialize(reader);

                                    var appSettings = GetAppSettingsOrDefault(msg.Player.ApplicationId);
                                    var response = new GetScavengerHuntSettingsResponseMessage();
                                    response.Enabled = DateTimeOffset.UtcNow >= appSettings.ScavengerHuntBeginDate && DateTimeOffset.UtcNow <= appSettings.ScavengerHuntEndDate;
                                    response.SpawnFactor = appSettings.ScavengerHuntSpawnRateFactor;

                                    msg.Player.Queue(response);
                                    break;
                                }
                            case 46: // request server datetime
                                {
                                    msg.Player.Queue(new GetServerDateTimeResponseMessage());
                                    break;
                                }
                            case 48: // request name change
                                {
                                    var request = new NameChangeRequestMessage();
                                    request.Deserialize(reader);
                                    //var success = await Queue.ChangePlayerName(msg.Player, request.Name);
                                    var success = false;
                                    msg.Player.Queue(new NameChangeResponseMessage() { Success = success });
                                    break;
                                }
                            case 50:
                                {
                                    var request = new GetAnnouncementImageRequestMessage();
                                    request.Deserialize(reader);

                                    var settings = GetAppSettingsOrDefault(msg.Player.ApplicationId);
                                    if (settings == null || string.IsNullOrEmpty(settings.BannerImageBase64))
                                        break;

                                    if (TextureHelper.GetPIFData(settings.BannerImageBase64, out var paletteBytes, out var pixelBytes))
                                    {
                                        var payloads = new Payload[]
                                        {
                                            new Payload(request.DestAddress, BitConverter.GetBytes(0x00060008)),
                                            new Payload(request.DestAddress + 0x10, paletteBytes),
                                            new Payload(request.DestAddress + 0x410, pixelBytes),
                                        };

                                        _ = Downloader.InitiateDataDownload(msg.Player, 501, payloads);
                                    }
                                    break;
                                }
                            case 51: // raids get bank inventory
                                {
                                    var request = new RaidsGetBankInventoryRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientRequestBankInventory(request, msg.Player);
                                    break;
                                }
                            case 52: // raids update bank inventory
                                {
                                    var request = new RaidsUpdateBankInventoryItemRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientRequestBankInventoryItemUpdate(request, msg.Player);
                                    break;
                                }
                            case 53: // raids get bank account
                                {
                                    var request = new RaidsGetBankAccountRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientRequestBankAccount(request, msg.Player);
                                    break;
                                }
                            case 54: // raids update bank account
                                {
                                    var request = new RaidsUpdateBankAccountRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientRequestBankAccountUpdate(request, msg.Player);
                                    break;
                                }
                            case 55: // raids generate loot drop
                                {
                                    var request = new RaidsGenerateLootDropRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    await mode.OnClientRequestGenerateLootDrop(request, msg.Player);
                                    break;
                                }
                            case 57: // raids request store items
                                {
                                    var request = new RaidsGetStoreItemsRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientRequestStoreItems(request, msg.Player);
                                    break;
                                }
                            case 58: // raids buy store item
                                {
                                    var request = new RaidsBuyStoreItemRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientBuyStoreItem(request, msg.Player);
                                    break;
                                }
                            case 59: // raids get map stats
                                {
                                    var request = new RaidsGetMapStatsRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientGetMapStats(request, msg.Player);
                                    break;
                                }
                            case 60: // raids set map stats
                                {
                                    var request = new RaidsSetMapStatsRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientSetMapStats(request, msg.Player);
                                    break;
                                }
                            case 61: // raids mission complete
                                {
                                    var request = new RaidsSetMissionCompletedRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientSetMissionCompleted(request, msg.Player);
                                    break;
                                }
                            case 62: // raids get bank equipped inventory
                                {
                                    var request = new RaidsGetBankEquippedInventoryRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientRequestBankEquippedInventory(request, msg.Player);
                                    break;
                                }
                            case 63: // raids reset account request
                                {
                                    var request = new RaidsResetAccountRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientRequestAccountReset(request, msg.Player);
                                    break;
                                }
                            case 64: // raids request contracts
                                {
                                    var request = new RaidsGetContractsRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientRequestContracts(request, msg.Player, metadata);
                                    break;
                                }
                            case 65: // raids complete/reroll contract
                                {
                                    var request = new RaidsActionContractRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientActionContract(request, msg.Player, metadata);
                                    break;
                                }
                            case 66: // raids update contract stats
                                {
                                    var request = new RaidsUpdateContractStatsRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientUpdateContractStats(request, msg.Player, metadata);
                                    break;
                                }
                            case 68: // raids update map contract rules
                                {
                                    var request = new RaidsUpdateMapContractRulesRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientUpdateMapContractRules(request, msg.Player, metadata);
                                    break;
                                }
                            case 69: // request dynamic page content
                                {
                                    var request = new GetDynamicPageContentRequestMessage();
                                    request.Deserialize(reader);

                                    await Player.OnPlayerRequestDynamicPageContentAsync(msg.Player, request);
                                    break;
                                }
                            case 71: // update survival gambit completed request
                                {
                                    var request = new UpdateSurvivalGambitCompletedRequestMessage();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_SURVIVAL) as SurvivalCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GameConfig.HasDevRule()) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_SURVIVAL) break;

                                    mode.OnUpdateSurvivalGambitCompleted(request, msg.Player);
                                    break;
                                }
                            case 72: // update custom map ex data request
                                {
                                    var request = new UpdateCustomMapExDataRequestMessage();
                                    request.Deserialize(reader);

                                    var mode = Modes.FindCustomModeById(request.CustomModeId);
                                    if (mode == null) break;

                                    await mode.UpdateCustomMapExData(msg.Player, request);
                                    break;
                                }
                            case 73: // raids get equipped class progress
                                {
                                    var request = new RaidsGetEquippedClassProgressRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientRequestEquippedClassProgress(request, msg.Player);
                                    break;
                                }
                            case 74: // raids get all class progress
                                {
                                    var request = new RaidsGetAllClassProgressRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientRequestAllClassProgress(request, msg.Player);
                                    break;
                                }
                            case 75: // raids spend class skill point
                                {
                                    var request = new RaidsClassSkillRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientSpendClassSkillPoint(request, msg.Player);
                                    break;
                                }
                            case 76: // raids reset class skills
                                {
                                    var request = new RaidsResetClassSkillsRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientResetClassSkills(request, msg.Player);
                                    break;
                                }
                            case 77: // raids get user settings
                                {
                                    var request = new RaidsGetSettingsRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientRequestSettings(request, msg.Player);
                                    break;
                                }
                            case 78: // raids save user settings
                                {
                                    var request = new RaidsSaveSettingsRequest();
                                    request.Deserialize(reader);

                                    if (msg.Player.CurrentGame == null) break;

                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null) break;
                                    if (metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;

                                    mode.OnClientSaveSettings(request, msg.Player);
                                    break;
                                }
                            case 79: // raids title action
                                {
                                    var request = new RaidsTitleActionRequest();
                                    request.Deserialize(reader);
                                    if (msg.Player.CurrentGame == null) break;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null || metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;
                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    mode.OnClientTitleAction(request, msg.Player, metadata);
                                    break;
                                }
                            case 80: // raids consumable action
                                {
                                    var request = new RaidsConsumableActionRequest();
                                    request.Deserialize(reader);
                                    if (msg.Player.CurrentGame == null) break;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null || metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;
                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    mode.OnClientConsumableAction(request, msg.Player, metadata);
                                    break;
                                }
                            case 81: // raids sync custom stats
                                {
                                    var request = new RaidsSyncStatsRequest();
                                    request.Deserialize(reader);
                                    if (msg.Player.CurrentGame == null) break;
                                    var metadata = await Game.GetGameMetadata(msg.Player.CurrentGame);
                                    if (metadata == null || metadata.GetRealCustomModeId() != CustomModeId.CMODE_ID_RAIDS) break;
                                    var mode = Modes.FindCustomModeById(CustomModeId.CMODE_ID_RAIDS) as RaidsCustomMode;
                                    mode.OnClientSyncStats(request, msg.Player);
                                    break;
                                }
                            default:
                                {
                                    Host.Log(InternalLogLevel.WARN, $"Unhandled custom msg id {customMsgId}: {msg}");
                                    break;
                                }
                        }
                    }
                }
            }
        }

        Task OnRecvDnasSignaturePost(NetMessageTypes msgClass, byte msgType, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnMediusMessageArgs)data;
            if (msg.Ignore || !msg.IsIncoming || msg.Player == null)
                return Task.CompletedTask;
            if (!SupportedAppIds.Contains(msg.Player.ApplicationId))
                return Task.CompletedTask;

            msg.Ignore = true;
            return Task.CompletedTask;
        }
        
        Task OnRecvUpdateClanStats(NetMessageTypes msgClass, byte msgType, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnMediusMessageArgs)data;
            if (msg.Ignore || !msg.IsIncoming || msg.Player == null)
                return Task.CompletedTask;
            if (!SupportedAppIds.Contains(msg.Player.ApplicationId))
                return Task.CompletedTask;

            var request = (msg.Message as MediusUpdateClanStatsRequest);
            var stats = request.Stats;
            var oldCtag = Encoding.UTF8.GetString(stats, 0xB4, 4);
            var ctag = Encoding.UTF8.GetString(Enumerable.ToArray(Enumerable.Reverse(Utils.FromString(Encoding.UTF8.GetString(stats, 0, 0x18))))).Replace("\x00", "");

            // filter out invalid characters
            var re = new Regex(@"[\x01-\x07]|[\x10-\x1F]|[\x80-\xFF]");
            if (re.IsMatch(ctag))
            {
                var response = new MediusUpdateClanStatsResponse();
                response.MessageID = request.MessageID;
                response.StatusCode = MediusCallbackStatus.MediusClanNotFound;
                msg.Player.Queue(response);
                msg.Ignore = true;
                return Task.CompletedTask;
            }

            // color codes
            if (oldCtag == "!col")
            {
                ctag = ctag
                    .Replace("1", "\x08")
                    .Replace("2", "\x09")
                    .Replace("3", "\x0A")
                    .Replace("4", "\x0B")
                    .Replace("5", "\x0C")
                    .Replace("7", "\x0D")
                    .Replace("8", "\x0E")
                    .Replace("9", "\x0F")
                    ;
            }

            // convert to hex string
            ctag = BitConverter.ToString(Enumerable.ToArray(Enumerable.Reverse(Encoding.UTF8.GetBytes(ctag)))).Replace("-", "");

            using (var ms = new MemoryStream(stats, true))
            {
                using (var writer = new MessageWriter(ms))
                {
                    foreach (var i in Enumerable.Range(0, 0x18 - ctag.Length))
                    {
                        writer.Write((byte)0x30);
                    }

                    writer.WriteStr(ctag, ctag.Length + 1);
                }
            }

            return Task.CompletedTask;
        }

        Task OnRecvGameListExtraInfo(NetMessageTypes msgClass, byte msgType, object data)
        {
            var msg = (Server.Medius.PluginArgs.OnMediusMessageArgs)data;
            if (msg.Ignore || !msg.IsIncoming || msg.Player == null)
                return Task.CompletedTask;
            if (!SupportedAppIds.Contains(msg.Player.ApplicationId))
                return Task.CompletedTask;

            var clientObject = msg.Player;
            var request = (msg.Message as MediusGameList_ExtraInfoRequest);
            var gameList = Program.Manager.GetGameList(
                               clientObject.ApplicationId,
                               request.PageID,
                               request.PageSize,
                               clientObject.GameListFilters)
                               .Select(x => new MediusGameList_ExtraInfoResponse()
                               {
                                   MessageID = request.MessageID,
                                   StatusCode = MediusCallbackStatus.MediusSuccess,
                                   GameHostType = x.GameHostType,
                                   GameLevel = x.GameLevel,
                                   GameName = ConstructGameNameWithModeAndMap(x),
                                   GameStats = x.GameStats,
                                   GenericField1 = x.GenericField1,
                                   GenericField2 = x.GenericField2,
                                   GenericField3 = x.GenericField3,
                                   GenericField4 = x.GenericField4,
                                   GenericField5 = x.GenericField5,
                                   GenericField6 = x.GenericField6,
                                   GenericField7 = x.GenericField7,
                                   GenericField8 = x.GenericField8,
                                   MaxPlayers = (ushort)x.MaxPlayers,
                                   MediusWorldID = x.Id,
                                   MinPlayers = (ushort)x.MinPlayers,
                                   PlayerCount = (ushort)x.PlayerCount,
                                   PlayerSkillLevel = x.PlayerSkillLevel,
                                   RulesSet = x.RulesSet,
                                   SecurityLevel = (String.IsNullOrEmpty(x.GamePassword) ? MediusWorldSecurityLevelType.WORLD_SECURITY_NONE : MediusWorldSecurityLevelType.WORLD_SECURITY_PLAYER_PASSWORD),
                                   WorldStatus = x.WorldStatus,
                                   EndOfList = false
                               }).ToArray();

            // Make last end of list
            if (gameList.Length > 0)
            {
                gameList[gameList.Length - 1].EndOfList = true;

                // Add to responses
                clientObject.Queue(gameList);
            }
            else
            {
                clientObject.Queue(new MediusGameList_ExtraInfoResponse()
                {
                    MessageID = request.MessageID,
                    StatusCode = MediusCallbackStatus.MediusNoResult,
                    EndOfList = true
                });
            }

            msg.Ignore = true;
            return Task.CompletedTask;
        }

        string ConstructGameNameWithModeAndMap(Server.Medius.Models.Game game)
        {
            var metadata = Game.GetGameMetadata(game).Result;
            if (metadata == null || metadata.GameConfig == null) return game.GameName;

            // add gamename
            var name = game.GameName;
            if (name.Length > 15)
                name = name.Substring(0, 15);
            name += '\0';

            // add mode
            name += (char)((byte)metadata.GameConfig.GamemodeOverride >> 4);
            name += (char)((byte)metadata.GameConfig.GamemodeOverride & 0xf);

            // add map name
            name += metadata.CustomMap;

            // clamp
            if (name.Length > RT.Common.Constants.GAMENAME_MAXLEN)
                name = name.Substring(0, RT.Common.Constants.GAMENAME_MAXLEN);

            return name;
        }
    }
}

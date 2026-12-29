using HarmonyLib;
using MegaCrit.Sts2.Core.Context;
using MegaCrit.Sts2.Core.Entities.Multiplayer;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.Map;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Characters;
using MegaCrit.Sts2.Core.Multiplayer;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Messages.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using MegaCrit.Sts2.Core.Platform;
using MegaCrit.Sts2.Core.Rooms;
using MegaCrit.Sts2.Core.Runs;
using MegaCrit.Sts2.Core.TestSupport;
using MegaCrit.Sts2.Core.Unlocks;
using SpireShuffle;
using static Program;

// Use native game services with memory-only transports. No sockets or Steam.
internal static class MultiplayerChecks
{
    private sealed class Client(NetClientGameService service) : NetClient(service)
    {
        public override ulong HostNetId => 1;
        public override ulong NetId => 2;
        public override bool IsConnected => true;
        public override void DisconnectFromHost(NetError reason, bool now = false) { }
        public override string? GetRawLobbyIdentifier() => null;
        public override void Update() { }
        public override void SendMessageToHost(byte[] bytes, int length, NetTransferMode mode, int channel = 0)
            => throw new InvalidOperationException("unexpected client packet");
    }

    private sealed class Host(NetHostGameService host, NetClientGameService client) : AbstractTestNetHost(host)
    {
        public readonly List<int> Packets = new();
        public override IEnumerable<ulong> ConnectedPeerIds => [2UL];
        public override bool IsConnected => true;
        public override ulong NetId => 1;
        public override Task<NetErrorInfo?> StartHost(int maxClients) => Task.FromResult<NetErrorInfo?>(null);
        public override void Update() { }
        public override void SetHostIsClosed(bool isClosed) { }
        public override void SendMessageToClient(ulong peerId, byte[] bytes, int length, NetTransferMode mode, int channel = 0)
        {
            Check(peerId == 2 && mode == NetTransferMode.Reliable, "invalid destination or channel");
            Packets.Add(bytes[0]);
            client.OnPacketReceived(NetId, bytes[..length], mode, channel);
        }
        public override void SendMessageToAll(byte[] bytes, int length, NetTransferMode mode, int channel = 0)
            => SendMessageToClient(2, bytes, length, mode, channel);
        public override void DisconnectClient(ulong peerId, NetError reason, bool now = false, string? debugReason = null) { }
        public override void StopHost(NetError reason, bool now = false) { }
        public override string? GetRawLobbyIdentifier() => null;
    }

    private sealed class Listener : IStartRunLobbyListener, ILoadRunLobbyListener
    {
        public string Seed = "";
        public List<ActModel> Acts = [];
        public void BeginRun(string seed, List<ActModel> acts, IReadOnlyList<ModifierModel> modifiers)
        {
            Seed = seed;
            Acts = acts;
        }
        public void PlayerConnected(LoadRunLobbyPlayer player) { }
        public void RemotePlayerDisconnected(ulong id) { }
        public Task<bool> ShouldAllowRunToBegin() => Task.FromResult(true);
        public void BeginRun() { }
        public void PlayerReadyChanged(ulong id) { }
        public void PlayerConnected(StartRunLobbyPlayer player) { }
        public void PlayerChanged(StartRunLobbyPlayer player) { }
        public void RemotePlayerDisconnected(StartRunLobbyPlayer player) { }
        public void LocalPlayerDisconnected(NetErrorInfo info) { }
        public void AscensionChanged() { }
        public void SeedChanged() { }
        public void ModifiersChanged() { }
        public void GameModeChanged() { }
        public void MaxAscensionChanged() { }
    }

    private static bool Skip() => false;

    private static async Task<(long Start, string Decks, string Room)> Play(StartRunLobby lobby, Listener listener)
    {
        var mgr = RunManager.Instance;
        LocalContext.NetId = lobby.NetService.NetId;
        var players = lobby.Players.Select(p => Player.CreateForNewRun(p.character, UnlockState.all, p.id)).ToArray();
        var run = RunState.CreateForNewRun(players, listener.Acts.Select(a => a.ToMutable()).ToArray(),
            [], GameMode.Standard, true, 0, listener.Seed);
        lobby.CleanUp(false);
        mgr.SetUpNewMultiplayer(run, lobby, false);
        mgr.Launch();
        await mgr.GenerateMap();
        var point = run.Map.GetPointsInRow(1).First();
        run.AddVisitedMapCoord(run.Map.StartingMapPoint.coord);
        run.AppendToMapPointHistory(MapPointType.Ancient, RoomType.Event, run.Act.Ancient.Id);
        run.AddVisitedMapCoord(point.coord);
        var save = mgr.ToSave(null);
        Check(RunHealth.Vary(run, "proof") == "proof/run/" + save.StartTime, "mp session not saved");
        string Decks(RunState state) => string.Join("|", state.Players.Select(p => string.Join(",", p.Deck.Cards.Select(QualityChecks.Fingerprint))));
        string Fight(RunState state)
        {
            var room = BattleChecks.CreateRoom(RoomType.Monster, point.PointType);
            return room.Encounter.Id.Entry + "/" + string.Join("+", BattleChecks.Spawn(room, state).Select(c => c.CurrentHp));
        }
        var writer = new PacketWriter();
        save.Serialize(writer);
        var reader = new PacketReader();
        reader.Reset(writer.Buffer);
        var received = new MegaCrit.Sts2.Core.Saves.SerializableRun();
        received.Deserialize(reader);
        Check(reader.BitPosition == writer.BitPosition && received.StartTime == save.StartTime, "mp save packet");
        var decks = Decks(run);
        var encounter = Fight(run);
        mgr.CleanUp();

        var restoredClient = new NetClientGameService(PeerVersionInfo.LocalDefault());
        restoredClient.Initialize(new Client(restoredClient), PlatformType.None);
        var load = new LoadRunLobby(restoredClient, new Listener(), received);
        load.Players.AddRange(players.Select(p => new LoadRunLobbyPlayer { id = p.NetId, isModded = true, isReady = true }));
        load.CleanUp(false);
        LocalContext.NetId = restoredClient.NetId;
        var restored = RunState.FromSerializable(received);
        await mgr.SetUpSavedMultiplayer(restored, load);
        mgr.Launch();
        await mgr.GenerateMap();
        Check(Decks(restored) == decks && RunHealth.Vary(restored, "proof") == "proof/run/" + save.StartTime &&
            Fight(restored) == encounter, "mp restore mismatch");
        mgr.CleanUp();
        return (save.StartTime, decks, encounter);
    }

    internal static async Task Run(Harmony shim)
    {
        var store = SessionChecks.UseMemoryStore();
        MessageTypes.Initialize();
        int stamp = MessageTypes.TypeToId<SpireShuffleStartMessage>();
        Check(stamp <= 255 && stamp >= 0, "unknown message");
        shim.Patch(AccessTools.Method(typeof(StartRunLobby), "UpdatePreferredAscension"),
            prefix: new HarmonyMethod(typeof(MultiplayerChecks), nameof(Skip)));
        var versions = PeerVersionInfo.LocalDefault();
        var seenDecks = new HashSet<string>();
        var seenFights = new HashSet<string>();
        for (int i = 0; i < 5; ++i)
        {
            var host = new NetHostGameService(versions);
            var client = new NetClientGameService(versions);
            var bridge = new Host(host, client);
            await host.StartTestHost(bridge, 1);
            ((List<NetClientData>)host.ConnectedPeers).Add(new NetClientData
                { peerId = 2, versionInfo = versions, readyForBroadcasting = true });
            client.Initialize(new Client(client), PlatformType.None);
            var owner = new Listener();
            var remote = new Listener();
            var a = new StartRunLobby(GameMode.Standard, true, host, owner, 2);
            var b = new StartRunLobby(GameMode.Standard, true, client, remote, 2);
            var unlocks = UnlockState.all.ToSerializable();
            a.Players.Add(new StartRunLobbyPlayer { id = 1, slotId = 0, character = ModelDb.Character<Ironclad>(), unlockState = unlocks, isReady = true, isModded = true });
            a.Players.Add(new StartRunLobbyPlayer { id = 2, slotId = 1, character = ModelDb.Character<Silent>(), unlockState = unlocks, isReady = true, isModded = true });
            // One launch through the real lobby hook, then four distinct
            // artificial start times, without waiting for any real clocks.
            long fakeStart = 1740000000L + i;
            if (i == 0)
            {
                AccessTools.Method(typeof(StartRunLobby), "BeginRunForAllPlayers").Invoke(a, ["ALLB0SS", new List<ModifierModel>()]);
                Check(bridge.Packets.SequenceEqual([stamp, MessageTypes.TypeToId<LobbyBeginRunMessage>()]), "wrong packet order");
                Check(owner.Seed == "ALLB0SS" && remote.Seed == owner.Seed, "lobby seed changed");
            }
            else
            {
                SharedStart.Publish(a, fakeStart);
                Check(bridge.Packets.SequenceEqual([stamp]), "missing start");
                owner.Seed = remote.Seed = "ALLB0SS";
                owner.Acts = remote.Acts = ActModel.GetDefaultList().ToList();
                b.Players.AddRange(a.Players);
            }
            var first = await Play(a, owner);
            var second = await Play(b, remote);
            Check(first == second && (i == 0 || first.Start == fakeStart), "mp desync: " + first + " vs " + second);
            seenDecks.Add(first.Decks);
            seenFights.Add(first.Room);
        }
        Check(!store.Calls.Any(c => c.Method == "WriteFile"), "unexpected write");
        Check(seenDecks.Count == 5 && seenFights.Count > 1, "mp never rerolled");
        Console.WriteLine($"COOP PASS pairs=5 players=2 decks={seenDecks.Count} fights={seenFights.Count} restores=10 sockets=0");
    }
}

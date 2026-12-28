using System.Runtime.CompilerServices;
using HarmonyLib;
using MegaCrit.Sts2.Core.Logging;
using MegaCrit.Sts2.Core.Multiplayer.Game;
using MegaCrit.Sts2.Core.Multiplayer.Game.Lobby;
using MegaCrit.Sts2.Core.Multiplayer.Serialization;
using MegaCrit.Sts2.Core.Multiplayer.Transport;
using MegaCrit.Sts2.Core.Runs;

namespace SpireShuffle;

// The game's type registry includes INetMessage implementations from
// gameplay mods. Send one start time over the existing reliable lobby
// channel before LobbyBeginRunMessage. The seed and packet formats stay
// unchanged. Only the current host supplies a value, never a client.
public struct SpireShuffleStartMessage : INetMessage
{
    internal long Start;
    public bool ShouldBroadcast => false;
    public NetTransferMode Mode => NetTransferMode.Reliable;
    public LogLevel LogLevel => LogLevel.VeryDebug;
    public bool ShouldBuffer => true;
    public void Serialize(PacketWriter writer) => writer.WriteLong(Start);
    public void Deserialize(PacketReader reader) => Start = reader.ReadLong();
}

internal sealed class SharedStart(INetGameService service)
{
    private static readonly ConditionalWeakTable<StartRunLobby, SharedStart> pending = new();
    private long start;

    internal static bool Needed => (ModEntry.Config.RandomHp && ModEntry.Config.FreshHpEachRun) ||
        (ModEntry.Config.ShuffleStartingDeck && ModEntry.Config.FreshDeckEachRun) ||
        ModEntry.Config.RandomEnergy || ModEntry.Config.RandomEnemyAttack ||
        ModEntry.Config.RandomCardValues || ModEntry.Config.CardQuality;

    internal static void Join(StartRunLobby lobby)
    {
        if (!Needed || lobby.NetService.Type is not (NetGameType.Host or NetGameType.Client)) return;
        var shared = pending.GetValue(lobby, l => new SharedStart(l.NetService));
        if (lobby.NetService.Type == NetGameType.Client)
            lobby.NetService.RegisterMessageHandler<SpireShuffleStartMessage>(shared.Receive);
    }

    internal static void Leave(StartRunLobby lobby)
    {
        if (lobby.NetService.Type == NetGameType.Client && pending.TryGetValue(lobby, out var shared))
            lobby.NetService.UnregisterMessageHandler<SpireShuffleStartMessage>(shared.Receive);
        // The lobby UI can close before the game has constructed RunState.
        // Keep the weak entry until that run is set up.
    }

    private void Receive(SpireShuffleStartMessage message, ulong sender)
    {
        if (service is INetClientGameService c && c.NetClient?.HostNetId == sender &&
            message.Start > 0 && message.Start <= DateTimeOffset.MaxValue.ToUnixTimeSeconds())
            start = message.Start;
    }

    internal static void Publish(StartRunLobby lobby, long utc)
    {
        if (lobby.NetService.Type != NetGameType.Host || !pending.TryGetValue(lobby, out var shared)) return;
        shared.start = utc;
        lobby.NetService.SendMessage(new SpireShuffleStartMessage { Start = utc });
    }

    internal static void Apply(RunState state, StartRunLobby lobby)
    {
        if (!pending.TryGetValue(lobby, out var shared) || shared.start <= 0) return;
        RunHealth.Remember(state, shared.start, shared: true);
    }
}

[HarmonyPatch]
internal static class JoinSession
{
    [HarmonyTargetMethod]
    internal static System.Reflection.MethodBase? Target() =>
        typeof(StartRunLobby).GetConstructor([typeof(GameMode), typeof(bool), typeof(INetGameService), typeof(IStartRunLobbyListener), typeof(int)]) ??
        typeof(StartRunLobby).GetConstructor([typeof(GameMode), typeof(INetGameService), typeof(IStartRunLobbyListener), typeof(int)]);

    [HarmonyPostfix]
    private static void After(StartRunLobby __instance) => SharedStart.Join(__instance);
}

[HarmonyPatch(typeof(StartRunLobby), nameof(StartRunLobby.CleanUp))]
internal static class ExitSession
{
    [HarmonyPrefix]
    private static void Before(StartRunLobby __instance) => SharedStart.Leave(__instance);
}

[HarmonyPatch(typeof(StartRunLobby), "BeginRunForAllPlayers")]
internal static class SendStart
{
    [HarmonyPrefix]
    private static void Before(StartRunLobby __instance, bool ____isBeginningRun)
    {
        if (!____isBeginningRun) SharedStart.Publish(__instance, DateTimeOffset.UtcNow.ToUnixTimeSeconds());
    }
}

[HarmonyPatch(typeof(RunManager), nameof(RunManager.SetUpNewMultiplayer))]
internal static class EnterTogether
{
    [HarmonyPrefix]
    private static void Before(RunState __0, StartRunLobby __1) => SharedStart.Apply(__0, __1);
}

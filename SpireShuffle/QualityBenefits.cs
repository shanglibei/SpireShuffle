using HarmonyLib;
using System.Reflection;
using MegaCrit.Sts2.Core.Combat;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.ValueProps;
using RuntimeBridge;

namespace SpireShuffle;

internal enum BenefitWhen { None, Played, FirstHand, Chosen }

// Text and actual combat always use the same immutable instruction. Never
// parse localized descriptions, infer missing numbers from markup, or edit
// the base mechanics of a curse, enemy choice or scripted card.
internal readonly record struct Benefit(
    BenefitWhen When, int Block = 0, int Draw = 0, int Energy = 0, int Vigor = 0,
    int NextBlock = 0, int NextDraw = 0, int NextEnergy = 0, int Poison = 0)
{
    internal string Describe() => Describe(ModLanguage.English);

    internal string Describe(bool inEnglish)
    {
        if (When == BenefitWhen.None) return "";
        if (inEnglish) return EnglishText();
        var parts = new List<string>();
        if (Block > 0) parts.Add($"获得{Block}格挡");
        if (Draw > 0) parts.Add($"额外抽{Draw}张牌");
        if (Energy > 0) parts.Add($"获得{Energy}能量");
        if (Vigor > 0) parts.Add($"下次攻击+{Vigor}伤害");
        if (Poison > 0) parts.Add($"敌方全体中毒{Poison}");
        if (NextBlock > 0) parts.Add($"下回合+{NextBlock}格挡");
        if (NextDraw > 0) parts.Add($"下回合多抽{NextDraw}张");
        if (NextEnergy > 0) parts.Add($"下回合+{NextEnergy}能量");
        string trigger = When switch
        {
            BenefitWhen.FirstHand => "每战首次入手",
            BenefitWhen.Played => "打出后",
            _ => "选中后"
        };
        return trigger + "·" + string.Join("，", parts);
    }

    private string EnglishText()
    {
        string when = When switch
        {
            BenefitWhen.FirstHand => "First time in hand",
            BenefitWhen.Played => "On play",
            _ => "When chosen"
        };
        var now = new List<string>();
        var next = new List<string>();
        if (Block > 0) now.Add($"+{Block} Block");
        if (Draw > 0) now.Add(Draw == 1 ? "Draw 1 card" : $"Draw {Draw} cards");
        if (Energy > 0) now.Add($"+{Energy} Energy");
        if (Vigor > 0) now.Add($"+{Vigor} Vigor");
        if (Poison > 0) now.Add($"Apply {Poison} Poison to ALL enemies");
        if (NextBlock > 0) next.Add($"+{NextBlock} Block");
        if (NextDraw > 0) next.Add(NextDraw == 1 ? "Draw 1 more card" : $"Draw {NextDraw} more cards");
        if (NextEnergy > 0) next.Add($"+{NextEnergy} Energy");
        if (Energy > 0 && Energy == NextEnergy && now.Count == 1 && next.Count == 1)
            return $"{when} · +{Energy} Energy now and next turn.";
        string result = string.Join(", ", now);
        if (next.Count > 0)
        {
            if (result.Length > 0) result += ". ";
            result += string.Join(" and ", next) + " next turn";
        }
        return when + " · " + result + ".";
    }
}

internal static class QualityBenefits
{
    private static readonly int[] shields = [1, 2, 4, 6, 8, 10];
    internal static bool Active(Player player) => ModEntry.QualityActive && player.PlayerCombatState != null;

    internal static Benefit For(CardModel card)
    {
        if (CardQuality.Of(card) is not { ValueSeed: > 0 } roll) return default;
        int rank = roll.Rank;
        if (card.Type == CardType.Status)
            return ModEntry.Config.StatusEffects ? Status(card, rank) : default;
        if (CardStats.HasEffect(card)) return default;
        bool passive = card.Keywords.Contains(CardKeyword.Unplayable) ||
            (card.EnergyCost.Canonical < 0 && !card.EnergyCost.CostsX);
        return Plain(passive ? BenefitWhen.FirstHand : BenefitWhen.Played, rank);
    }

    private static Benefit Plain(BenefitWhen when, int rank) =>
        rank >= 4 ? new(when, Draw: rank - 3) : new(when, Block: shields[rank]);

    private static Benefit Status(CardModel card, int rank)
    {
        const BenefitWhen hand = BenefitWhen.FirstHand;
        const BenefitWhen play = BenefitWhen.Played;
        const BenefitWhen pick = BenefitWhen.Chosen;
        int shield = shields[rank];
        int strength = rank + 1;
        // These are explicitly different triggers. Only hand effects use
        // the once-per-combat-instance marker. Original drawbacks still run.
        return card.GetType().Name switch
        {
            "Wound" => Plain(hand, rank),
            "Dazed" => rank >= 4 ? new(hand, NextDraw:rank-3) : new(hand, NextBlock:shield),
            "Soot" => Plain(hand, rank) with { Vigor = 1 },
            "Sadness" => Plain(hand, rank) with { NextBlock = 1 + rank/2 },
            "Burn" => new(hand, Block:Math.Max(1, card.DynamicVars.Damage.IntValue + rank - 2)),
            "Infection" => new(hand, Block:strength, NextBlock:1 + rank/2),
            "Wither" => new(hand, Vigor:strength + card.DynamicVars.Damage.IntValue),
            "Void" => new(hand, Block:rank < 2 ? shield : 0, Energy:rank >= 2 ? 1 : 0,
                NextEnergy:rank >= 4 ? 1 : 0, NextBlock:rank is 3 or 5 ? 2 : 0),
            "Debris" => Plain(play, rank) with { Vigor = 1 + rank/2 },
            "Slimed" => new(play, Block:shield, Energy:rank >= 4 ? 1 : 0),
            "Toxic" => new(play, Poison:strength),
            "Beckon" => new(play, NextBlock:shield, NextEnergy:rank >= 3 ? 1 : 0),
            "FranticEscape" => Plain(play, rank) with { NextBlock = strength },
            "Amnesia" => new(pick, NextDraw:1 + rank/3, NextBlock:strength),
            "Disintegration" => new(pick, NextBlock:2 * strength),
            "MindRot" => new(pick, NextDraw:1 + rank/2, Vigor:rank%2),
            "Sloth" => new(pick, Vigor:strength * 2),
            "WasteAway" => new(pick, NextEnergy:1 + rank/4, NextBlock:strength),
            _ => default
        };
    }

    internal static bool WantsHand(CardModel card) => For(card).When == BenefitWhen.FirstHand;

    internal static Task OnHand(CardModel card, PlayerChoiceContext choice) =>
        Apply(card, card.Owner, choice, BenefitWhen.FirstHand);

    internal static Task OnPlay(CardPlay play, PlayerChoiceContext choice) =>
        Apply(play.Card, play.Player, choice, BenefitWhen.Played);

    internal static async Task Apply(CardModel card, Player player, PlayerChoiceContext choice, BenefitWhen cause)
    {
        var p = For(card);
        if (p.When != cause || QualityTriggers.Capture(player.Creature.CombatState, player) is not { } fight) return;
        var self = player.Creature;
        if (p.Block > 0) await CreatureCmd.GainBlock(self, p.Block, ValueProp.Unpowered, null, fast:true);
        if (p.Energy > 0 && fight.IsLive(player)) await PlayerCmd.GainEnergy(p.Energy, player);
        if (p.Vigor > 0 && fight.IsLive(player))
            await PowerCmd.Apply<VigorPower>(choice, self, p.Vigor, self, card);
        if (p.NextBlock > 0 && fight.IsLive(player))
            await PowerCmd.Apply<BlockNextTurnPower>(choice, self, p.NextBlock, self, card);
        if (p.NextDraw > 0 && fight.IsLive(player))
            await PowerCmd.Apply<DrawCardsNextTurnPower>(choice, self, p.NextDraw, self, card);
        if (p.NextEnergy > 0 && fight.IsLive(player))
            await PowerCmd.Apply<EnergyNextTurnPower>(choice, self, p.NextEnergy, self, card);
        if (p.Poison > 0 && fight.IsLive(player))
            await PowerCmd.Apply<PoisonPower>(choice, fight.State.HittableEnemies.ToArray(), p.Poison, self, card);
        if (p.Draw > 0 && fight.IsLive(player))
            await CardPileCmd.Draw(choice, p.Draw, player);
    }
}

// Knowledge Demon choices resolve without ever entering a pile. Bind only
// actual OnChosen callbacks available in this game build. Never roll UI items.
[HarmonyPatch]
internal static class ChosenStatus
{
    [HarmonyTargetMethods]
    private static IEnumerable<MethodBase> Targets()
    {
        foreach (string type in new[] { "Amnesia", "Disintegration", "MindRot", "Sloth", "WasteAway" })
        {
            var model = GameApi.Find("Models.Cards." + type);
            if (model?.GetMethod("OnChosen", Type.EmptyTypes) is { ReturnType: var t } target && t == typeof(Task))
                yield return target;
        }
    }

    [HarmonyPrefix]
    private static void Before(CardModel __instance)
    {
        PickupQuality.Generated(__instance);
    }

    [HarmonyPostfix]
    private static void After(CardModel __instance, ref Task __result)
    {
        if (QualityBenefits.For(__instance).When == BenefitWhen.Chosen)
            __result = Finish(__result, __instance);
    }

    private static async Task Finish(Task original, CardModel card)
    {
        await original;
        if (card.Owner is { } owner)
            await QualityBenefits.Apply(card, owner, new BlockingPlayerChoiceContext(), BenefitWhen.Chosen);
    }
}

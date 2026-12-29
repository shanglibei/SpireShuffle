using HarmonyLib;
using MegaCrit.Sts2.Core.Commands;
using MegaCrit.Sts2.Core.Entities.Cards;
using MegaCrit.Sts2.Core.Entities.Players;
using MegaCrit.Sts2.Core.GameActions.Multiplayer;
using MegaCrit.Sts2.Core.Models;
using MegaCrit.Sts2.Core.Models.Cards;
using MegaCrit.Sts2.Core.Models.Monsters;
using MegaCrit.Sts2.Core.Models.Powers;
using MegaCrit.Sts2.Core.Rooms;
using SpireShuffle;
using static Program;

internal static class StatusChecks
{
    private static CardModel[] All => ModelDb.AllCards.DistinctBy(c=>c.Id)
        .Where(c => c.Type == CardType.Status && c.GetType().Name != "DeprecatedCard").ToArray();

    internal static void Catalog()
    {
        int count = 0;
        int[] tickets = [1,11,56,81,96,100];
        var all = All;
        Check(all.Length == 18, "inspect new status ids");
        foreach (var canonical in all)
        {
            foreach (int ticket in tickets)
            {
                var c = canonical.ToMutable();
                CardQuality.Restore(c,0,424242);
                Check(QualityBenefits.For(c) == default, "status preview benefit " + c.Id);
                CardQuality.Restore(c,ticket,424242);
                var gift = QualityBenefits.For(c);
                Check(gift.When != BenefitWhen.None && gift.Describe(false).Length > 4, "status missing " + c.Id);
                string en = gift.Describe(true);
                Check(en.Length > 10 && en.Contains(" · ") && en.EndsWith('.') &&
                    !en.Any(ch=>ch>='\u3400' && ch<='\u9fff') &&
                    en.StartsWith(gift.When switch { BenefitWhen.Played => "On play",
                        BenefitWhen.FirstHand => "First time in hand", _ => "When chosen" }),
                    "English status text " + c.Id + " " + en);
                Check(QualityBenefits.For(QualityChecks.Wire(c)) == gift &&
                    QualityBenefits.For((CardModel)c.MutableClone()) == gift, "status copy " + c.Id);
                ++count;
            }
        }
        Check(QualityBenefits.For(ModelDb.Card<Wound>()) == default, "library polluted");
        foreach (var model in new CardModel[]{ModelDb.Card<Barricade>(),ModelDb.Card<Apotheosis>(),
                     ModelDb.Card<Entrench>(), ModelDb.Card<CalculatedGamble>(),ModelDb.Card<Enlightenment>()})
        {
            for(int i=0;i<6;i++)
            {
                var c=model.ToMutable();
                CardQuality.Restore(c,tickets[i],123456);
                var effect=QualityBenefits.For(c);
                Check(effect.When==BenefitWhen.Played &&
                    effect.Draw==new int[]{0,0,0,0,1,2}[i] &&
                    effect.Block==new int[]{1,2,4,6,0,0}[i], "no-number tier " + c.Id + " " + i);
            }
        }
        var normal=ModelDb.Card<StrikeIronclad>().ToMutable();
        CardQuality.Restore(normal,100,123);
        Check(QualityBenefits.For(normal)==default, "duplicate fallback on Strike");
        var off = ModEntry.Config;
        var setter=AccessTools.PropertySetter(typeof(ModEntry),"Config");
        try
        {
            setter.Invoke(null,[Options.Parse(["StatusEffects=false"])]);
            var disabled=ModelDb.Card<Wound>().ToMutable();
            CardQuality.Restore(disabled,100,123);
            Check(QualityBenefits.For(disabled)==default, "status switch");
        }
        finally { setter.Invoke(null,[off]); }
        Console.WriteLine($"STATUS CATALOG PASS kinds={all.Length} checks={count} plain=30 hidden=1 disabled=1");
    }

    internal static async Task Run(Player player, CombatRoom room)
    {
        var fight=room.CombatState;
        var battle=player.PlayerCombatState!;
        var enemy=fight.HittableEnemies.Single();
        var body=player.Creature;
        var context=new ThrowingPlayerChoiceContext();
        var deck=player.Deck.Cards.Select(QualityChecks.Fingerprint).ToArray();
        // Use a non-drawing tier for every status. Verify actual block, energy,
        // powers, and the original debuff without bypassing any game command.
        int[] Totals() => [body.Block,battle.Energy,body.GetPowerAmount<VigorPower>(),
            body.GetPowerAmount<BlockNextTurnPower>(),body.GetPowerAmount<DrawCardsNextTurnPower>(),
            body.GetPowerAmount<EnergyNextTurnPower>(),enemy.GetPowerAmount<PoisonPower>()];
        int[] Delta(Benefit b) => [b.Block,b.Energy,b.Vigor,b.NextBlock,b.NextDraw,b.NextEnergy,b.Poison];
        int hands=0, plays=0, choices=0;
        foreach(var model in All.OrderBy(c=>c is KnowledgeDemon.IChoosable ? 2 :
                     c.Keywords.Contains(CardKeyword.Unplayable) ? 1 : 0))
        {
            while(battle.Hand.Cards.Count>4)
                await CardPileCmd.Add(battle.Hand.Cards[^1],PileType.Discard,skipVisuals:true);
            var card=fight.CreateCard(model,player);
            Check(CardQuality.Of(card)==null && QualityBenefits.For(card)==default, "status candidate leaked " + card.Id);
            var before=Totals();
            string label=card.Id.Entry;
            if(card is KnowledgeDemon.IChoosable selected)
            {
                var other=fight.CreateCard(model,player);
                await selected.OnChosen();
                Check(QualityBenefits.For(card).When==BenefitWhen.Chosen && CardQuality.Of(other)==null, "choice "+label);
                Check(body.Powers.Any(p=>p.GetType().Name==card.GetType().Name+"Power"),"native power "+label);
                choices++;
            }
            else
            {
                CardQuality.Restore(card,81,CardQuality.State(card)!.ValueSeed);
                await CardPileCmd.AddGeneratedCardToCombat(card,PileType.Hand,player);
                if(card.Keywords.Contains(CardKeyword.Unplayable))
                {
                    var first=Totals();
                    await CardPileCmd.Add(card,PileType.Discard,skipVisuals:true);
                    await CardPileCmd.Add(card,PileType.Hand,skipVisuals:true);
                    Check(first.SequenceEqual(Totals()), "status first hand twice "+label);
                    await CardPileCmd.Add(card,PileType.Exhaust,skipVisuals:true);
                    hands++;
                }
                else
                {
                    Check(before.SequenceEqual(Totals()),"status before play "+label);
                    await CardCmd.AutoPlay(context,card,null,skipCardPileVisuals:true);
                    plays++;
                }
            }
            var gift=QualityBenefits.For(card);
            int[] got=Totals().Zip(before,(a,b)=>a-b).ToArray();
            Check(got.SequenceEqual(Delta(gift)),label+" got "+string.Join(",",got)+" expected "+string.Join(",",Delta(gift)));
            Console.WriteLine($"STATUS EFFECT {label} actual={string.Join(",",got)}");
        }
        Check(deck.SequenceEqual(player.Deck.Cards.Select(QualityChecks.Fingerprint)),"status deck pollution");
        Check(choices==5 && plays==5 && hands==8,"status trigger totals");
        Console.WriteLine($"STATUS PLAY PASS hand={hands} played={plays} chosen={choices} reentry={hands} deck=clean");
    }
}

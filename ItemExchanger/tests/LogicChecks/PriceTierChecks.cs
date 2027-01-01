using System.Collections.Generic;
using ItemExchanger;

internal static partial class Program
{
    private static void PriceTierChecks()
    {
        Equal(175, PriceTierRules.KnownCount, "tier table count 175");
        Equal(ItemPriceTable.Count, PriceTierRules.KnownCount, "tier table covers every priced item");

        var counts = new Dictionary<PriceTier, int>();
        foreach (int id in PriceTierRules.KnownIds)
        {
            Check(PriceTierRules.TryGetTier(id, out PriceTier t), $"known id {id} has tier");
            Check(PointRules.GetUnitPrice(id) > 0, $"tier item {id} has positive price");
            counts.TryGetValue(t, out int c);
            counts[t] = c + 1;
        }
        Equal(56, counts[PriceTier.White], "white tier count 56 (merged grey+white)");
        Equal(39, counts[PriceTier.Green], "green tier count 39");
        Equal(34, counts[PriceTier.Blue], "blue tier count 34");
        Equal(23, counts[PriceTier.Purple], "purple tier count 23");
        Equal(16, counts[PriceTier.Red], "red tier count 16");
        Equal(6, counts[PriceTier.Orange], "orange tier count 6");
        Equal(1, counts[PriceTier.Gold], "gold tier count 1");

        // Palette A exact RGBA and hex strings (user-confirmed 2026-12-31).
        Equal(new Rgba32(0xFF, 0xFF, 0xFF, 0xFF), PriceTierRules.ColorForTier(PriceTier.White), "tier white rgba");
        Equal(new Rgba32(0x22, 0xD6, 0x6B, 0xFF), PriceTierRules.ColorForTier(PriceTier.Green), "tier green rgba");
        Equal(new Rgba32(0x38, 0xB6, 0xFF, 0xFF), PriceTierRules.ColorForTier(PriceTier.Blue), "tier blue rgba");
        Equal(new Rgba32(0xB5, 0x6C, 0xFF, 0xFF), PriceTierRules.ColorForTier(PriceTier.Purple), "tier purple rgba");
        Equal(new Rgba32(0xFF, 0x40, 0x40, 0xFF), PriceTierRules.ColorForTier(PriceTier.Red), "tier red rgba");
        Equal(new Rgba32(0xED, 0x7D, 0x31, 0xFF), PriceTierRules.ColorForTier(PriceTier.Orange), "tier orange rgba");
        Equal(new Rgba32(0xFF, 0xC0, 0x00, 0xFF), PriceTierRules.ColorForTier(PriceTier.Gold), "tier gold rgba");

        Equal("#FFFFFF", PriceTierRules.HexForTier(PriceTier.White), "tier white hex");
        Equal("#22D66B", PriceTierRules.HexForTier(PriceTier.Green), "tier green hex");
        Equal("#38B6FF", PriceTierRules.HexForTier(PriceTier.Blue), "tier blue hex");
        Equal("#B56CFF", PriceTierRules.HexForTier(PriceTier.Purple), "tier purple hex");
        Equal("#FF4040", PriceTierRules.HexForTier(PriceTier.Red), "tier red hex");
        Equal("#ED7D31", PriceTierRules.HexForTier(PriceTier.Orange), "tier orange hex");
        Equal("#FFC000", PriceTierRules.HexForTier(PriceTier.Gold), "tier gold hex");

        // Representative item memberships (incl. rounding edge case 3001).
        Equal(PriceTier.White, PriceTierRules.GetTier(2001, 4), "belt 2001 white");
        Equal(PriceTier.White, PriceTierRules.GetTier(2011, 9), "sorter 2011 white");
        Equal(PriceTier.White, PriceTierRules.GetTier(2012, 19), "fast sorter 2012 white");
        Equal(PriceTier.White, PriceTierRules.GetTier(2201, 12), "power tower 2201 white");
        Equal(PriceTier.Green, PriceTierRules.GetTier(2003, 73), "fast belt 2003 green");
        Equal(PriceTier.Blue, PriceTierRules.GetTier(2202, 170), "power tower 2202 blue");
        Equal(100, PointRules.GetUnitPrice(3001), "gauss tower rounded unit price is 100");
        Equal(PriceTier.Blue, PriceTierRules.GetTier(3001, 100), "gauss tower 3001 stays blue per xlsx Q despite rounded 100");
        Equal(PriceTier.Purple, PriceTierRules.GetTier(2107, 568), "distributor 2107 purple");
        Equal(PriceTier.Red, PriceTierRules.GetTier(2211, 2975), "fusion plant 2211 red");
        Equal(PriceTier.Orange, PriceTierRules.GetTier(2210, 25160), "artificial star 2210 orange");
        Equal(PriceTier.Gold, PriceTierRules.GetTier(2105, 101983), "orbital collector 2105 gold");

        // Fallback interval mapping for unknown ids / non-table prices.
        Check(!PriceTierRules.TryGetTier(999999, out _), "unknown id not in tier table");
        Equal(PriceTier.White, PriceTierRules.TierForUnitPrice(20), "fallback 20 white");
        Equal(PriceTier.Green, PriceTierRules.TierForUnitPrice(21), "fallback 21 green");
        Equal(PriceTier.Blue, PriceTierRules.TierForUnitPrice(101), "fallback 101 blue");
        Equal(PriceTier.Purple, PriceTierRules.TierForUnitPrice(501), "fallback 501 purple");
        Equal(PriceTier.Red, PriceTierRules.TierForUnitPrice(2501), "fallback 2501 red");
        Equal(PriceTier.Orange, PriceTierRules.TierForUnitPrice(10001), "fallback 10001 orange");
        Equal(PriceTier.Gold, PriceTierRules.TierForUnitPrice(100001), "fallback 100001 gold");
        Equal(PriceTier.Purple, PriceTierRules.GetTier(999999, 568), "unknown id falls back to unit price tier");

        // Monitor two-line rich text: label uncolored, numeric value wrapped in size+color.
        Equal("物品单价\n<size=14><color=#22D66B>73</color></size>", PriceTierRules.MonitorPriceText(2003, 73, true), "monitor zh green text");
        Equal("物品单价\n<size=14><color=#FFC000>101,983</color></size>", PriceTierRules.MonitorPriceText(2105, 101983, true), "monitor zh gold formatted text");
        Equal("Item price\n<size=14><color=#38B6FF>170</color></size>", PriceTierRules.MonitorPriceText(2202, 170, false), "monitor en blue text");
        Equal("物品单价\n未定价", PriceTierRules.MonitorPriceText(999999, 0, true), "monitor unpriced zh keeps original");
        Equal("Item price\nN/A", PriceTierRules.MonitorPriceText(999999, 0, false), "monitor unpriced en keeps original");
        (int id, int unit)[] monitorSamples = { (2001, 4), (2003, 73), (2202, 170), (2107, 568), (2211, 2975), (2210, 25160), (2105, 101983) };
        foreach (var (id, unit) in monitorSamples)
        {
            string txt = PriceTierRules.MonitorPriceText(id, unit, true);
            string[] lines = txt.Split('\n');
            Equal(2, lines.Length, $"monitor text 2 lines for {id}");
            Equal("物品单价", lines[0], $"monitor top label plain text for {id}");
            Check(txt.Contains($"<size=14><color={PriceTierRules.HexForTier(PriceTierRules.GetTier(id, unit))}>") && txt.EndsWith("</color></size>"),
                $"monitor value rich text tags exact for {id}");
        }

        // Formatter integration: PriceColor follows item tier, label tone untouched, unlisted stays gray.
        (int id, int unit, PriceTier tier)[] reps =
        {
            (2001, 4, PriceTier.White),
            (2003, 73, PriceTier.Green),
            (2202, 170, PriceTier.Blue),
            (2107, 568, PriceTier.Purple),
            (2211, 2975, PriceTier.Red),
            (2210, 25160, PriceTier.Orange),
            (2105, 101983, PriceTier.Gold),
        };
        foreach (var (id, unit, tier) in reps)
        {
            var sq = new ShopQuote(id, 1, 99999999L, true, false, false);
            var v = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "item", true, true, true, unit, 1, sq, false, 50, 1, 99999999L, id));
            Equal(PriceTierRules.ColorForTier(tier), v.PriceColor, $"quote PriceColor for item {id} tier {tier}");
            Equal("单价", v.PriceLabel, "price label text unchanged");
        }
        var gaussView = ReplicatorQuoteFormatter.Build(new QuoteInputs(true, "高斯机枪塔", true, true, true, 100, 1,
            new ShopQuote(3001, 1, 99999999L, true, false, false), false, 50, 1, 99999999L, 3001));
        Equal(PriceTierRules.BlueColor, gaussView.PriceColor, "quote gauss 100 price renders blue");

        var baseIn = new QuoteInputs(true, "a", true, true, true, 4, 12, new ShopQuote(2001, 12, 43800, true, false, false), false, 300, 3, 43800, 2001);
        var otherIn = new QuoteInputs(true, "a", true, true, true, 4, 12, new ShopQuote(2001, 12, 43800, true, false, false), false, 300, 3, 43800, 2011);
        Check(!baseIn.Equals(otherIn), "QuoteInputs equality includes explicit ItemId");
    }
}

using System;
using System.Linq;
using ItemExchanger;

internal static partial class Program
{
    static void ShopChecks()
    {
        int[] items = ShopRules.Slots.Where(i => i != 0).ToArray();
        Equal(84, ShopRules.Slots.Length, "6 x 14 grid");
        Equal(75, items.Length, "75 products");
        Equal(75, items.Distinct().Count(), "unique products");
        Check(ShopRules.Listed(2206) && !ShopRules.Listed(2207), "uncharged accumulator only");
        Check(ShopRules.Slots.Skip(70).OrderBy(i => i).SequenceEqual(new[]{1131,1210,1801,1802,1803,1804,5001,5002,5003,5101,5102,5103,5111,5112}), "supplies");
        foreach (int id in items)
        {
            int unit = PointRules.GetUnitPrice(id);
            Check(unit > 0, "priced: " + id);
            foreach (int qty in new[] { 1, 2, 10, 100, 137, 999, 1000 })
            {
                var q = new ShopQuote(id, qty, long.MaxValue, true, false, false);
                Check(q.Status == ShopStatus.Ready && q.Requested == qty && q.Count == qty &&
                    q.MaxCount == 1000 && q.Cost == (long)unit*qty && q.ActualCost == (long)unit*qty && !q.Free,
                    $"item {id} ×{qty} (not recipe or stack multiplier)");
            }
        }
        ShopQuote Quote(int id = 2003, int qty = 1000, long balance = 43800, bool unlocked = true,
                        bool paused = false, bool free = false) =>
            new ShopQuote(id, qty, balance, unlocked, paused, free);
        var preview = Quote(qty: 350);
        Check(preview.Status == ShopStatus.Ready && preview.Affordable == 600 && preview.MaxCount == 600 &&
            preview.Count == 350 && preview.Cost == 25550 && preview.ActualCost == 25550 && !preview.Free,
            "affordable request");
        var short_ = Quote();
        Check(short_.Status == ShopStatus.Poor && short_.Requested == 1000 && short_.Affordable == 600 &&
            short_.MaxCount == 600 && short_.Count == 600 && short_.Cost == 73000 && short_.ActualCost == 43800,
            "request total vs actual affordable total");
        Check(Quote(qty: 10).Count == 10 && Quote(qty: 10).Cost == 730, "request count separate from max affordable");
        Equal(40L, Quote(id:2001, qty:10).Cost, "10 belts = 40");
        var fractional = Quote(qty: 2, balance: 145);
        Check(fractional.Status == ShopStatus.Poor && fractional.Count == 1 && fractional.Cost == 146 &&
            fractional.ActualCost == 73, "fractional affordability");
        Equal(ShopStatus.Poor, Quote(qty: 1, balance: 72).Status, "less than 1");
        var free = Quote(qty: 1000, balance: 0, free: true);
        Check(free.Status == ShopStatus.Ready && free.Free && free.Count == 1000 && free.MaxCount == 1000 &&
            free.Cost == 0 && free.ActualCost == 0 && free.Affordable == 0, "sandbox free with empty balance");
        var freeRef = Quote(qty: 1000, balance: 43800, free: true);
        Check(freeRef.Status == ShopStatus.Ready && freeRef.Free && freeRef.Count == 1000 &&
            freeRef.Cost == 0 && freeRef.ActualCost == 0 && freeRef.Affordable == 600,
            "sandbox free keeps points as reference");
        Equal(ShopStatus.Locked, Quote(unlocked: false).Status, "tech gate");
        Equal(ShopStatus.Locked, Quote(unlocked: false, free: true).Status, "sandbox still requires tech unlock");
        var paused = Quote(paused: true);
        Equal(ShopStatus.Paused, paused.Status, "paused game cannot buy");
        Check(paused.Count == 0 && paused.Cost == 0 && paused.ActualCost == 0, "paused quote has no checkout");
        var unavailable = Quote(id: 2207);
        Check(unavailable.Status == ShopStatus.Unavailable && unavailable.Count == 0 && unavailable.Cost == 0,
            "excluded even if priced");
        Equal(ShopStatus.Unavailable, Quote(qty: 1001).Status, "invalid amount");
        Check(Quote(qty: 1001).Requested == 0 && Quote(qty: 1001).Count == 0, "invalid amount has no request");
        var freeForm = Quote(id: 2001, qty: 4, balance: 43800);
        Check(freeForm.Status == ShopStatus.Ready && freeForm.Count == 4 && freeForm.Cost == 16 &&
            freeForm.ActualCost == 16, "finished count is free-form: 4 belts cost 16, not rounded to 6");
        var batchFree = Quote(id: 2001, qty: 300, balance: 0, free: true);
        Check(batchFree.Status == ShopStatus.Ready && batchFree.Free && batchFree.Count == 300 &&
            batchFree.Cost == 0 && batchFree.ActualCost == 0, "sandbox batch 300 belts free");
        // Rule: sandbox is free ONLY when Directly obtain is ON; otherwise normal cost.
        Check(ShopRules.SandboxFree(true, true), "SandboxFree true only when sandbox tools and Directly obtain both ON");
        Check(!ShopRules.SandboxFree(true, false), "SandboxFree false when sandbox tools ON but Directly obtain OFF");
        Check(!ShopRules.SandboxFree(false, true), "SandboxFree false when sandbox tools OFF even if Directly obtain pref true");
        Check(!ShopRules.SandboxFree(false, false), "SandboxFree false when both OFF");
        var sbNormal = Quote(id: 2001, qty: 12, balance: 43800, free: ShopRules.SandboxFree(true, false));
        Check(!sbNormal.Free && sbNormal.Status == ShopStatus.Ready && sbNormal.Count == 12 &&
            sbNormal.Cost == 48 && sbNormal.ActualCost == 48 && sbNormal.Affordable == 10950,
            "sandbox Directly obtain OFF charges normal 4x12=48 points");
        var sbPoor = Quote(id: 2001, qty: 12, balance: 10, free: ShopRules.SandboxFree(true, false));
        Check(!sbPoor.Free && sbPoor.Status == ShopStatus.Poor && sbPoor.Affordable == 2 &&
            sbPoor.Count == 2 && sbPoor.ActualCost == 8 && sbPoor.Cost == 48,
            "sandbox Directly obtain OFF with balance 10 is Poor (2 affordable, not free)");
        Equal(12, ShopRules.DefaultQuantity(4, 3), "belt 4x default is 12 finished items");
        Equal(4, ShopRules.DefaultQuantity(4, 1), "rocket 4x default is 4 finished items");
        Equal(300, ShopRules.DefaultQuantity(1, 300), "belt batch 1x default is one stack of 300");
        Equal(1000, ShopRules.DefaultQuantity(4, 300), "default clamps to 1000 finished items");
        Equal(1, ShopRules.DefaultQuantity(0, 0), "default guards non-positive inputs");
        Equal(4, ShopRules.NativeMultiplierFor(12, 3), "12 belts sync to native 4x");
        Equal(2, ShopRules.NativeMultiplierFor(4, 3), "4 belts sync upward to native 2x");
        Equal(1, ShopRules.NativeMultiplierFor(1, 3), "1 belt syncs to native 1x");
        Equal(1, ShopRules.NativeMultiplierFor(300, 300), "300 belts batch sync to native 1x");
        Equal(4, ShopRules.NativeMultiplierFor(1000, 300), "1000 belt batch sync to native 4x");
        Equal(125, ShopRules.NativeMultiplierFor(1000, 8), "1000 space warpers sync to native 125x");
        Equal(1000, ShopRules.NativeMultiplierFor(1000, 1), "native multiplier allows 1000x");
        foreach (var valid in new[] { "1", "2", "0137", "999", "1000" })
            Check(ShopRules.TryQuantity(valid, out _) , "valid typed order " + valid);
        foreach (var invalid in new string[] { null, "", "0", "+2", "-2", " 7", "1,000", "1.5", "1001", "2147483648" })
            Check(!ShopRules.TryQuantity(invalid, out _), "invalid typed order " + invalid);
        QuantitySteps(preview);
        Equal(10001L, Quote(qty: 137, balance: long.MaxValue).Cost, "direct non-preset amount quotes exact integer price");
        // Manual quotes have no power input; automatic pacing retains the strict threshold.
        Equal(0.0, PointRules.RatePerTick(0f, 60, 1200), "automatic exchange off grid");
        Equal(0.0, PointRules.RatePerTick(.1f, 60, 1200), "automatic exchange exact cutoff");
        Check(PointRules.RatePerTick(.101f, 60, 1200) > 0.0, "automatic exchange above cutoff");
        Equal(300, ShopRules.SlotRoom(2003,300,0,0,0,0), "empty");
        Equal(44, ShopRules.SlotRoom(2003,300,2003,0,256,300), "partial slot");
        Equal(10, ShopRules.SlotRoom(2003,300,2003,2003,90,100), "custom slot");
        Equal(0, ShopRules.SlotRoom(2003,300,0,2002,0,300), "reserved for other item");
        Equal(0, ShopRules.SlotRoom(2003,300,2002,0,50,300), "other item");
        Equal(0, ShopRules.SlotRoom(2003,300,2003,0,301,300), "overfull");
    }

    private static void QuantitySteps(ShopQuote quote)
    {
        (QuantityModifiers Modifiers, int Factor)[] steps = {
            (QuantityModifiers.None, 1), (QuantityModifiers.Control, 10), (QuantityModifiers.Shift, 100),
            (QuantityModifiers.Control | QuantityModifiers.Shift, 1000)
        };
        foreach (var (modifiers, step) in steps)
        foreach (int quantity in new[] { 1, 2, 47, 500, 999, 1000 })
        foreach (int direction in new[] { -1, 1 })
        {
            int expected = Math.Clamp(quantity + 3 * step * direction, 1, 1000);
            Check(ShopRules.TryAdjustQuantity(quantity, direction, modifiers, 0, 3, out var actual) && actual == expected,
                $"recipe step {modifiers}: {quantity} {direction:+#;-#} × {step} recipes -> {expected}");
        }

        Equal(15, Step(12, 1, QuantityModifiers.None, 3, 0), "belt +1 recipe adds 3 items");
        Equal(42, Step(12, 1, QuantityModifiers.Control, 3, 0), "belt Ctrl + adds 30 items");
        Equal(312, Step(12, 1, QuantityModifiers.Shift, 3, 0), "belt Shift + adds 300 items");
        Equal(1000, Step(12, 1, QuantityModifiers.Control | QuantityModifiers.Shift, 3, 0), "belt Ctrl+Shift clamps to 1000");
        Equal(1, Step(4, -1, QuantityModifiers.None, 3, 0), "belt 4 minus one recipe clamps to 1");
        Equal(600, Step(300, 1, QuantityModifiers.None, 300, 0), "batch +1 group adds 300 items");
        Equal(1, Step(300, -1, QuantityModifiers.None, 300, 0), "batch minus one group clamps to 1");
        Equal(2, Step(1, 1, QuantityModifiers.None, 1, 0), "sandbox direct + adds 1 item");

        Check(ShopRules.TryAdjustQuantity(23, 1, QuantityModifiers.Alt, quote.MaxCount, 3, out int fit) && fit == 600,
            "Alt+plus uses affordable count, not order size");
        Check(ShopRules.TryAdjustQuantity(1000, 1, QuantityModifiers.Alt, 37, 3, out int reduced) && reduced == 37,
            "Alt+plus can fit a maximum request to a smaller limit");
        Check(ShopRules.TryAdjustQuantity(23, 1, QuantityModifiers.Alt, int.MaxValue, 3, out int capped) && capped == 1000,
            "Alt+plus never exceeds maximum order");
        Check(!ShopRules.TryAdjustQuantity(23, 1, QuantityModifiers.Alt, 0, 3, out int unchanged) && unchanged == 23,
            "Alt+plus with nothing available leaves request alone");
        Check(ShopRules.TryAdjustQuantity(23, -1, QuantityModifiers.Alt, 0, 3, out int reset) && reset == 1,
            "Alt+minus resets even when nothing can be redeemed");
        foreach (var unsupported in new[] { QuantityModifiers.Alt | QuantityModifiers.Control,
            QuantityModifiers.Alt | QuantityModifiers.Shift, QuantityModifiers.AltGr })
            Check(!ShopRules.TryAdjustQuantity(23, 1, unsupported, 350, 3, out int ignored) && ignored == 23,
                "undefined chord leaves the order alone: " + unsupported);
    }

    private static int Step(int quantity, int direction, QuantityModifiers modifiers, int unit, int available)
    {
        ShopRules.TryAdjustQuantity(quantity, direction, modifiers, available, unit, out int result);
        return result;
    }
}

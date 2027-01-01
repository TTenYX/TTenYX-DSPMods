using System;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using ItemExchanger;

// Only logging is substituted. These tests compile the production save/ledger code.
internal static class ItemExchangerPlugin
{
    public static TestLog Log => null;
    internal class TestLog { public void LogWarning(string message) { } }
}

internal static partial class Program
{
    private struct Target : IExchangeTarget
    {
        public int Room, Requested;
        public bool Fail, ChangeSave;
        public Action DuringInsert;
        public void Insert(int quantity, ref int received)
        {
            Requested = quantity;
            received = Math.Min(Room, quantity);
            DuringInsert?.Invoke();
            if (ChangeSave) ExchangeSaveData.Reset();
            if (Fail) throw new IOException("simulated insertion failure");
        }
    }

    static void LedgerChecks()
    {
        ExchangeSaveData.Reset();
        var key = ExchangeSaveData.MakeKey(301, 1);
        int session = ExchangeSaveData.Session;
        ExchangeSaveData.AddBalance(100);
        var output = new Target { Room = 3 };
        Equal(0, ExchangeSaveData.Deliver(session, key, 2001, 10, ref output), "disabled monitor");
        ExchangeSaveData.SetEnabled(301, 1, true);
        Equal(0, ExchangeSaveData.Deliver(session, key, 9999, 10, ref output), "unpriced output");
        Equal(3, ExchangeSaveData.Deliver(session, key, 2001, 10, ref output), "partial stack");
        Equal(88L, ExchangeSaveData.Balance, "refund unfilled part");
        output.Room = 0;
        Equal(0, ExchangeSaveData.Deliver(session, key, 2001, 10, ref output), "blocked belt");
        Equal(88L, ExchangeSaveData.Balance, "blocked refund");
        output.Fail = true;
        try { ExchangeSaveData.Deliver(session, key, 2001, 10, ref output); }
        catch (IOException) { }
        Equal(88L, ExchangeSaveData.Balance, "refund on exception");
        output.Room = 1;
        try { ExchangeSaveData.Deliver(session, key, 2001, 10, ref output); }
        catch (IOException) { }
        Equal(84L, ExchangeSaveData.Balance, "exception after one receipt");
        using var data = new MemoryStream();
        ExchangeSaveData.Export(new BinaryWriter(data));
        Equal(22L, data.Length, "v1 save footprint");
        data.Position = 0;
        ExchangeSaveData.Import(new BinaryReader(data));
        Equal(84L, ExchangeSaveData.Balance, "v1 points round trip");
        Check(ExchangeSaveData.IsEnabled(301, 1), "v1 monitor round trip");
        output.Fail = false;
        Equal(0, ExchangeSaveData.Deliver(session, key, 2001, 1, ref output), "reject stale session");
        session = ExchangeSaveData.Session;
        int total = 0;
        Parallel.For(0, 1024, i => {
            var t = new Target { Room = i % 2 == 0 ? 1000 : 1 };
            Interlocked.Add(ref total, ExchangeSaveData.Deliver(session, key, 2001, t.Room, ref t));
        });
        Equal(21, total, "1024 concurrent belt attempts");
        Equal(0L, ExchangeSaveData.Balance, "no double-spend");
        ExchangeSaveData.AddBalance(20);
        output.ChangeSave = true;
        ExchangeSaveData.Deliver(session, key, 2001, 5, ref output);
        Equal(0L, ExchangeSaveData.Balance, "never refund into another save");

        ShopLedgerChecks();
        MixedLedgerChecks();

        Equal((byte)8, PointRules.RemainingInc(4, 16, 2), "partial stack keeps two sprayed items");
        Equal((byte)6, PointRules.RemainingInc(4, 10, 2), "native spray remainder");
        Equal((byte)0, PointRules.RemainingInc(4, 16, 4), "whole stack consumed");
        double acc = 0;
        Equal(4, PointRules.GenerationBatch(ref acc, 12, 1), "stack limit");
        Equal(1, PointRules.GenerationBatch(ref acc, 0.5, 5), "return to single stack");
    }

    private static void ShopLedgerChecks()
    {
        ExchangeSaveData.Reset();
        int session = ExchangeSaveData.Session;
        long key = ExchangeSaveData.MakeKey(301, 1);
        ExchangeSaveData.AddBalance(23);
        var package = new Target { Room = 2 };
        Equal(0, ExchangeSaveData.Deliver(session, key, 2001, 10, ref package), "automatic rejects disabled monitor");
        Equal(0, package.Requested, "disabled monitor does not touch target");
        Equal(23L, ExchangeSaveData.Balance, "disabled monitor does not spend");
        Equal(2, ExchangeSaveData.DeliverShop(session, 2001, 10, ref package), "manual succeeds without a monitor");
        Equal(5, package.Requested, "manual reservation limited by points");
        Equal(15L, ExchangeSaveData.Balance, "manual partial receipt is charged for two");
        Equal(0, ExchangeSaveData.EnabledCount, "manual does not create an enabled monitor");

        var blocked = new Target();
        Equal(0, ExchangeSaveData.DeliverShop(session, 2001, 3, ref blocked), "manual full package");
        Equal(15L, ExchangeSaveData.Balance, "manual zero receipt is fully refunded");
        var invalid = new Target { Room = 1 };
        Equal(0, ExchangeSaveData.DeliverShop(session, 9999, 1, ref invalid), "manual rejects unpriced item");
        Equal(0, ExchangeSaveData.DeliverShop(session, 2001, 0, ref invalid), "manual rejects empty order");
        Equal(0, invalid.Requested, "invalid order never calls target");

        var fault = new Target { Room = 1, Fail = true };
        bool threw = false;
        try { ExchangeSaveData.DeliverShop(session, 2001, 3, ref fault); }
        catch (IOException) { threw = true; }
        Check(threw, "manual insertion exception is not swallowed");
        Equal(11L, ExchangeSaveData.Balance, "manual exception after one receipt refunds only unfilled items");

        // Inspect the persisted contract in memory; no load or write of a real save.
        using var data = new MemoryStream();
        ExchangeSaveData.Export(new BinaryWriter(data));
        data.Position = 0;
        using var read = new BinaryReader(data);
        Equal((ushort)1, read.ReadUInt16(), "manual purchases retain v1 save header");
        Equal(11L, read.ReadInt64(), "v1 save stores settled balance");
        Equal(0, read.ReadInt32(), "v1 save has no pseudo monitor");
        Equal(data.Length, data.Position, "v1 save has no added state");

        var switching = new Target { Room = 1, DuringInsert = () => {
            ExchangeSaveData.Reset();
            ExchangeSaveData.AddBalance(25);
        } };
        Equal(1, ExchangeSaveData.DeliverShop(session, 2001, 2, ref switching), "manual receipt in old session");
        Equal(25L, ExchangeSaveData.Balance, "manual refund cannot credit newly loaded ledger");
        var stale = new Target { Room = 1 };
        Equal(0, ExchangeSaveData.DeliverShop(session, 2001, 1, ref stale), "manual refuses stale session");
        Equal(0, stale.Requested, "stale purchase does not touch package");
        Equal(25L, ExchangeSaveData.Balance, "stale purchase does not touch current balance");
    }

    private static void MixedLedgerChecks()
    {
        ExchangeSaveData.Reset();
        int session = ExchangeSaveData.Session;
        long key = ExchangeSaveData.MakeKey(301, 1);
        ExchangeSaveData.SetEnabled(301, 1, true);
        ExchangeSaveData.AddBalance(43);

        using var entered = new ManualResetEventSlim();
        using var resume = new ManualResetEventSlim();
        TimeSpan timeout = TimeSpan.FromSeconds(10);
        var shop = Task.Run(() => {
            var target = new Target { Room = 2, DuringInsert = () => {
                entered.Set();
                if (!resume.Wait(timeout)) throw new TimeoutException("timed out settling mixed purchase");
            } };
            return ExchangeSaveData.DeliverShop(session, 2001, 7, ref target);
        });
        try
        {
            bool inFlight = entered.Wait(timeout);
            Check(inFlight, "manual delivery reaches callback with reservation held");
            if (inFlight)
            {
                Equal(15L, ExchangeSaveData.Balance, "manual reservation visible before settlement");
                var belt = new Target { Room = 7 };
                Equal(3, ExchangeSaveData.Deliver(session, key, 2001, 7, ref belt), "overlapping belt pays from unreserved points");
                Equal(3L, ExchangeSaveData.Balance, "shared ledger never spends reserved manual points");
            }
        }
        finally { resume.Set(); }
        Equal(2, shop.GetAwaiter().GetResult(), "manual settles partial delivery after belt");
        Equal(23L, ExchangeSaveData.Balance, "mixed delivery conservation: 43 - 2*4 - 3*4");
    }
}

using System;

namespace ItemExchanger;

// Both UI entry points use the current player's package in one save session.
// Monitor state, cargo and power belong exclusively to automatic exchange.
internal readonly struct ShopContext
{
    private readonly GameData _world;
    private readonly Player _player;
    private readonly StorageComponent _package;
    private readonly int _session;

    internal ShopContext(Player player)
    {
        _world = GameMain.data;
        _player = player;
        _package = player?.package;
        _session = ExchangeSaveData.Session;
    }

    internal bool Active
    {
        get
        {
            if (!GameMain.isRunning || DSPGame.IsMenuDemo || DSPGame.IsCombatCutscene ||
                _world == null || _world != GameMain.data || _session != ExchangeSaveData.Session ||
                _player == null || _player != _world.mainPlayer || _package?.grids == null || _package != _player.package)
                return false;
            var controller = _player.controller;
            return controller != null && controller.gameData == _world;
        }
    }

    internal ShopQuote Quote(int itemId, int quantity, int limit = ShopRules.MaxQuantity)
    {
        var history = _world?.history;
        if (!Active || history == null || !ShopRules.Listed(itemId) || LDB.items.Select(itemId) == null)
            return new ShopQuote(0, 0, 0, false, false, false);
        bool directlyObtain = UIRoot.instance != null && UIRoot.instance.uiGame != null &&
            UIRoot.instance.uiGame.replicator != null && UIRoot.instance.uiGame.replicator.isInstantItem;
        return new ShopQuote(itemId, quantity, ExchangeSaveData.Balance,
            history.ItemUnlocked(itemId), GameMain.isPaused || GameMain.isFullscreenPaused,
            ShopRules.SandboxFree(GameMain.sandboxToolsEnabled, directlyObtain), limit);
    }

    internal int Buy(int itemId, int quantity, int displayedCount, int limit = ShopRules.MaxQuantity)
    {
        ShopQuote current = Quote(itemId, quantity, limit);
        if (current.Status != ShopStatus.Ready || displayedCount <= 0) return 0;

        int count = Math.Min(current.Count, displayedCount);
        if (count <= 0) return 0;
        var target = new ShopDeliveryTarget { Player = _player, ItemId = itemId };
        int received = 0;
        if (current.Free)
        {
            // Free only in sandbox with Directly obtain ON: deliver the full
            // requested amount at 0 points, overflow thrown on the ground.
            target.Insert(count, ref received);
        }
        else
        {
            // A live producer may change the balance between drawing and clicking.
            // Never spend MORE than the last visible quote, even if funds increased.
            received = ExchangeSaveData.DeliverShop(_session, itemId, count, ref target);
        }
        if (received <= 0 || !Active) return received;

        RecordProduction(itemId, received);
        int overflow = received - target.BagAdded;
        if (overflow > 0)
        {
            ItemProto item = LDB.items.Select(itemId);
            UIRealtimeTip.Popup(string.Format("背包已满未添加".Translate(), overflow, item?.name ?? string.Empty));
        }
        if (target.BagAdded > 0 && Active)
        {
            UIItemup.Up(itemId, target.BagAdded);
            _player.NotifyReplenishPreferred(itemId, target.BagAdded);
        }
        return received;
    }

    private void RecordProduction(int itemId, int received)
    {
        // The native Mecha method dereferences the supplied factory/stat slot.
        // With no valid slot (e.g. in space), still deliver and notify normally.
        var mecha = _player.mecha;
        var stats = _world.statistics?.production?.factoryStatPool;
        var factories = _world.factories;
        if (mecha == null || mecha.gameData != _world || stats == null || factories == null) return;

        var factory = _player.nearestFactory;
        if (factory == null) return;
        int index = factory.index;
        if ((uint)index < (uint)factories.Length && factories[index] == factory &&
            (uint)index < (uint)stats.Length && stats[index] != null)
            mecha.AddProductionStat(itemId, received, factory);
    }
}

internal struct ShopDeliveryTarget : IExchangeTarget
{
    internal Player Player;
    internal int ItemId;
    internal int BagAdded;

    public void Insert(int quantity, ref int received)
    {
        // Native manufacturing delivery: main package, then delivery slots,
        // then throw the remainder on the ground. The full requested amount is
        // still considered produced and charged.
        int added = Player.TryAddItemToPackage(ItemId, quantity, 0, throwTrash: true);
        BagAdded = added;
        received = quantity;
    }
}

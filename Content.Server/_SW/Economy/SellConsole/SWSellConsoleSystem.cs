using Content.Shared.DeviceLinking.Components;
using Content.Server.Cargo.Components;
using Content.Shared.Cargo.BUI;
using Content.Shared.Cargo.Components;
using Content.Shared.Cargo;
using Content.Shared.Cargo.Events;
using Content.Shared.Cargo.Prototypes;
using Robust.Shared.Prototypes;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;
using Robust.Server.GameObjects;
using Content.Server.Cargo.Systems;
using Content.Shared.Mobs.Components;
using Content.Shared.Coordinates;
using System.ComponentModel;
using Content.Server.Stack;
using Content.Shared.DeviceLinking;
using Content.Shared._SW.Economy.BankSystem;
using Content.Shared._SW.Economy.Messages;

namespace Content.Server._SW.Economy.SellConsole;

public sealed partial class SWSellConsoleSystem : EntitySystem
{
    [Dependency] private UserInterfaceSystem _uiSystem = default!;
    [Dependency] private EntityLookupSystem _lookup = default!;
    [Dependency] private PricingSystem _pricing = default!;
    [Dependency] private SWSharedBankSystem _bankSystem = default!;
    [Dependency] private IPrototypeManager _prototypeManager = default!;
    [Dependency] private StackSystem _stack = default!;

    private EntityQuery<TransformComponent> _xformQuery;
    private EntityQuery<MobStateComponent> _mobQuery;
    private EntityQuery<CargoSellBlacklistComponent> _blacklistQuery;
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWSellConsoleComponent, CargoPalletSellMessage>(OnPalletSale);
        SubscribeLocalEvent<SWSellConsoleComponent, CargoPalletAppraiseMessage>(OnPalletAppraise);
        _xformQuery = GetEntityQuery<TransformComponent>();
        _mobQuery = GetEntityQuery<MobStateComponent>();
        _blacklistQuery = GetEntityQuery<CargoSellBlacklistComponent>();
    }
    private void OnPalletAppraise(Entity<SWSellConsoleComponent> ent, ref CargoPalletAppraiseMessage args)
    {
        UpdatePalletConsoleInterface(ent);
    }

    private void UpdatePalletConsoleInterface(Entity<SWSellConsoleComponent> ent)
    {
        if (Transform(ent).GridUid is not { } gridUid)
        {
            _uiSystem.SetUiState(ent.Owner,
                SWSellConsoleUIKey.Key,
                new SWCargoPalletConsoleInterfaceState(0, 0,
                                            false,
                                            ent.Comp.OutputCurrency));
            return;
        }
        GetPalletGoods(ent, out var toSell, out var goods);
        var totalAmount = (float)goods.Sum(t => t.Item3);
        _bankSystem.TransferCurrency(totalAmount, ent.Comp.StaticPriceCurrency, ent.Comp.OutputCurrency, out totalAmount);
        _uiSystem.SetUiState(ent.Owner,
            SWSellConsoleUIKey.Key,
            new SWCargoPalletConsoleInterfaceState(
                (int)totalAmount,
                toSell.Count,
                true,
                ent.Comp.OutputCurrency));
    }
    private void OnPalletSale(Entity<SWSellConsoleComponent> ent, ref CargoPalletSellMessage args)
    {
        GetPalletGoods(ent, out var toSell, out var goods);
        var totalAmount = (float) goods.Sum(t => t.Item3);
        _bankSystem.TransferCurrency(totalAmount,
                                    ent.Comp.StaticPriceCurrency,
                                    ent.Comp.OutputCurrency,
                                    out var transferredAmount);

        foreach (var entity in toSell)
        {
            QueueDel(entity);
        }

        var curProto = _prototypeManager.Index(ent.Comp.OutputCurrency);
        var spawned = Spawn(curProto.CashEntity, ent.Owner.ToCoordinates());
        _stack.SetCount(spawned, (int)transferredAmount);
        UpdatePalletConsoleInterface(ent);
    }

    private void GetPalletGoods(Entity<SWSellConsoleComponent> ent, out HashSet<EntityUid> toSell, out HashSet<(EntityUid, OverrideSellComponent?, double)> goods)
    {
        goods = new HashSet<(EntityUid, OverrideSellComponent?, double)>();
        toSell = new HashSet<EntityUid>();
        HashSet<EntityUid> setEnts = new();
        foreach (var palletUid in GetCargoPallets(ent))
        {
            // Containers should already get the sell price of their children so can skip those.
            setEnts.Clear();
            _lookup.GetEntitiesIntersecting(
                palletUid,
                setEnts,
                LookupFlags.Dynamic | LookupFlags.Sundries);
            foreach (var e in setEnts)
            {
                // Dont sell:
                // - anything already being sold
                // - anything anchored (e.g. light fixtures)
                // - anything blacklisted (e.g. players).
                if (toSell.Contains(e) ||
                    _xformQuery.TryGetComponent(e, out var xform) &&
                    (xform.Anchored || !CanSell(e, xform)))
                {
                    continue;
                }

                if (_blacklistQuery.HasComponent(e))
                    continue;

                var price = _pricing.GetPrice(e);
                if (price == 0)
                    continue;

                toSell.Add(e);
                goods.Add((e, CompOrNull<OverrideSellComponent>(e), price));
            }
        }
    }
    private bool CanSell(EntityUid uid, TransformComponent xform)
    {
        if (_mobQuery.HasComponent(uid))
        {
            return false;
        }

        // Recursively check for mobs at any point.
        var children = xform.ChildEnumerator;
        while (children.MoveNext(out var child))
        {
            if (!CanSell(child, _xformQuery.GetComponent(child)))
                return false;
        }

        return true;
    }
    private List<EntityUid> GetCargoPallets(Entity<SWSellConsoleComponent> ent)
    {
        var comp = Comp<DeviceLinkSourceComponent>(ent);

        var outputs = comp.Outputs;

        if (outputs.TryGetValue(ent.Comp.Port, out var pallets))
        {
            return pallets.ToList();
        }

        return new List<EntityUid>();
    }

}

using Content.Shared.Inventory;
using Content.Shared.Inventory.Events;
using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Content.Shared._SW.CantEquipOnSlot;
public sealed partial class SWDisableSlotSystem : EntitySystem
{
    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWDisableSlotComponent, IsEquippingAttemptEvent>(OnTryEquip);
    }

    private void OnTryEquip(Entity<SWDisableSlotComponent> ent, ref IsEquippingAttemptEvent args)
    {
        if ((ent.Comp.ProhibitedSlots & args.SlotFlags) != 0)
        {
            args.Cancel();
        }
    }
}

using Content.Shared.Inventory;
using Content.Shared.Item.ItemToggle;
using Content.Shared.Item.ItemToggle.Components;
using Robust.Shared.Containers;

namespace Content.Shared._SW.Item;

/// <summary>
/// Prevents activation and active insertion into inventory slots whose flags
/// intersect BlockedSlots. Mirrors SWItemToggleNoFootwearSlotSystem, but targets
/// inventory slots (container owner is the wearer) instead of clothing item slots.
/// </summary>
public sealed partial class SWItemToggleBlockedSlotsSystem : EntitySystem
{
    [Dependency] private SharedContainerSystem _containers = default!;
    [Dependency] private InventorySystem _inventory = default!;
    [Dependency] private ItemToggleSystem _itemToggle = default!;

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<SWItemToggleBlockedSlotsComponent, ItemToggleActivateAttemptEvent>(OnActivateAttempt);
        SubscribeLocalEvent<SWItemToggleBlockedSlotsComponent, ContainerGettingInsertedAttemptEvent>(OnInsertAttempt);
    }

    private void OnActivateAttempt(Entity<SWItemToggleBlockedSlotsComponent> ent, ref ItemToggleActivateAttemptEvent args)
    {
        if (_containers.TryGetContainingContainer(ent.Owner, out var container) && IsBlockedInventorySlot(ent.Comp, container))
        {
            args.Cancelled = true;
        }
    }

    private void OnInsertAttempt(
        EntityUid uid,
        SWItemToggleBlockedSlotsComponent component,
        ContainerGettingInsertedAttemptEvent args)
    {
        if (TryComp(uid, out ItemToggleComponent? toggle)
            && _itemToggle.IsActivated((uid, toggle))
            && IsBlockedInventorySlot(component, args.Container))
        {
            args.Cancel();
        }
    }

    private bool IsBlockedInventorySlot(SWItemToggleBlockedSlotsComponent component, BaseContainer container)
    {
        // Inventory slot containers live on the wearer and are addressed by slot
        // name; storage containers inside clothing/backpacks have no slot
        // definition and are therefore never blocked here.
        return _inventory.TryGetSlotContainer(container.Owner, container.ID, out _, out var slotDefinition)
            && (slotDefinition.SlotFlags & component.BlockedSlots) != 0;
    }
}

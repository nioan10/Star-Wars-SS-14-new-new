using System.Linq;
using Content.Shared.Body;
using Content.Shared._SW.Loadouts;
using Content.Shared.Clothing;
using Content.Shared.GameTicking;
using Content.Shared.Inventory;
using Content.Shared.Preferences;
using Content.Shared.Preferences.Loadouts;
using Content.Shared.Roles;
using Content.Shared.Station.Systems;
using Robust.Shared.Map;
using Robust.Shared.Prototypes;
using Robust.Shared.Utility;

namespace Content.Client.Lobby.UI.ProfileEditorControls;

public sealed partial class ProfilePreviewSpriteView
{
    /// <summary>
    /// A slim reload that only updates the entity itself and not any of the job entities, etc.
    /// </summary>
    private void ReloadHumanoidEntity(HumanoidCharacterProfile humanoid)
    {
        if (!EntMan.EntityExists(PreviewDummy) ||
            !EntMan.HasComponent<VisualBodyComponent>(PreviewDummy))
            return;

        EntMan.System<SharedVisualBodySystem>().ApplyProfileTo(PreviewDummy, humanoid);
    }

    /// <summary>
    /// Loads the profile onto a dummy entity.
    /// </summary>
    private void LoadHumanoidEntity(HumanoidCharacterProfile? humanoid, JobPrototype? job, bool jobClothes)
    {
        EntProtoId? previewEntity = null;
        if (humanoid != null && jobClothes)
        {
            job ??= GetPreferredJob(humanoid);

            previewEntity = job.JobPreviewEntity ?? (EntProtoId?)job?.JobEntity;
        }

        if (previewEntity != null)
        {
            // Special type like borg or AI, do not spawn a human just spawn the entity.
            PreviewDummy = EntMan.SpawnEntity(previewEntity, MapCoordinates.Nullspace);
            return;
        }
        else if (humanoid is not null)
        {
            var dummy = _prototypeManager.Index(humanoid.Species).DollPrototype;
            PreviewDummy = EntMan.SpawnEntity(dummy, MapCoordinates.Nullspace);
            EntMan.System<SharedVisualBodySystem>().ApplyProfileTo(PreviewDummy, humanoid);
        }
        else
        {
            PreviewDummy = EntMan.SpawnEntity(_prototypeManager.Index(HumanoidCharacterProfile.DefaultSpecies).DollPrototype, MapCoordinates.Nullspace);
        }

        if (humanoid != null && jobClothes)
        {
            DebugTools.Assert(job != null);

            SWDressDummy(humanoid, job);
        }
    }

    /// <summary>
    /// Gets the highest priority job for the profile.
    /// </summary>
    private JobPrototype GetPreferredJob(HumanoidCharacterProfile profile)
    {
        var highPriorityJob = profile.JobPriorities.FirstOrDefault(p => p.Value == JobPriority.High).Key;
        // ReSharper disable once NullCoalescingConditionIsAlwaysNotNullAccordingToAPIContract (what is resharper smoking?)
        return _prototypeManager.Index<JobPrototype>(highPriorityJob.Id ?? GameTicker.FallbackOverflowJob);
    }

    private void SWDressDummy(HumanoidCharacterProfile profile, JobPrototype job)
    {
        var inventory = EntMan.System<InventorySystem>();
        if (!inventory.TryGetSlots(PreviewDummy, out var slots))
            return;

        var roleId = LoadoutSystem.GetJobPrototype(job.ID);
        _prototypeManager.TryIndex<RoleLoadoutPrototype>(roleId, out var role);
        var loadout = role == null
            ? null
            : profile.GetLoadoutOrDefault(roleId, _playerManager.LocalSession, profile.Species, EntMan, _prototypeManager);
        _prototypeManager.Resolve(job.StartingGear, out var jobGear);
        IEquipmentLoadout gear = SWMergedGear.Build(jobGear, loadout, role, _prototypeManager, inventorySlots: slots);

        foreach (var slot in slots)
        {
            var itemType = gear.GetGear(slot.Name);
            if (itemType == string.Empty || !SWSpeciesSlots.CanWear(profile.Species, slot.Name, _prototypeManager, EntMan.ComponentFactory))
                continue;

            var item = EntMan.SpawnEntity(itemType, MapCoordinates.Nullspace);
            if (!inventory.TryEquip(PreviewDummy, item, slot.Name, silent: true))
                EntMan.DeleteEntity(item);
        }
    }
}

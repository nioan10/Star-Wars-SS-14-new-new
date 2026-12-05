using Content.IntegrationTests.Utility;

namespace Content.IntegrationTests.Tests;

[TestFixture]
public sealed class GameDataScroungerVariantsTest
{
    [Test]
    public void VariantsAndTheirInheritedComponentsAreIndexed()
    {
        var entities = GameDataScrounger.PrototypesOfKind("entity");
        Assert.That(entities, Does.Contain("GasThermoMachineFreezer"));
        Assert.That(entities, Does.Contain("GasThermoMachineFreezerAlt2"));
        Assert.That(entities, Does.Contain("GasThermoMachineFreezerEnabledAlt2"));

        var wired = GameDataScrounger.EntitiesWithComponent("WiredNetwork");
        Assert.That(wired, Does.Contain("GasThermoMachineFreezerEnabledAlt2"));
        Assert.That(wired, Does.Contain("SWFreezer"));
    }
}

using Atlas.Api;
using Atlas.XUnit;
using Prosequor.Ability;
using Vintagestory.API.Common;
using Vintagestory.API.Common.Entities;
using Vintagestory.API.MathTools;
using Vintagestory.GameContent;
using Xunit;

namespace Prosequor.Scenarios;

/// <summary>
/// Player feed timer (<see cref="AnimalFeedTimer"/>) and the hand-feed bridge
/// (<see cref="AnimalHandFeed"/>) against live vanilla multiply state.
/// Sheep: males have no multiply behavior (always eat); females gate on <c>ShouldEat</c>.
/// </summary>
public class HusbandryHandFeedScenarios : AtlasScenarioBase
{
    const string SheepMale = "game:sheep-bighorn-adult-male";
    const string SheepFemale = "game:sheep-bighorn-adult-female";
    const double CooldownHours = 12;

    [AtlasScenario]
    [Trait("Layer", "Action")]
    [Trait("Kind", "HusbandryHandFeed")]
    public async Task HandFeed_Should_AddPortion_Then_BeNotReady_InsideWindow()
    {
        ITestPlayer joined = await World.JoinPlayer("HFPortion");
        Entity animal = SpawnNear(joined, SheepMale);

        Assert.True(AnimalFeedTimer.CanFeed(animal));
        Assert.True(AnimalHandFeed.VanillaWouldEat(animal));
        float before = Saturation(animal);

        HandFeedResult first = AnimalHandFeed.TryFeed(animal, joined.Player, food: null, CooldownHours);
        Assert.Equal(HandFeedResult.FedWithPortion, first);
        Assert.Equal(before + 1f, Saturation(animal), 3);
        Assert.True(animal.WatchedAttributes.HasAttribute("lastMealEatenTotalHours"));

        double now = World.Api.World.Calendar.TotalHours;
        Assert.True(AnimalFeedTimer.TryGetReadyAt(animal, out double readyAt));
        Assert.InRange(readyAt - now, CooldownHours - 1, CooldownHours);
        Assert.False(AnimalFeedTimer.CanFeed(animal));

        HandFeedResult second = AnimalHandFeed.TryFeed(animal, joined.Player, food: null, CooldownHours);
        Assert.Equal(HandFeedResult.NotReady, second);
        Assert.Equal(before + 1f, Saturation(animal), 3);

        AnimalFeedTimer.Clear(animal);
        Assert.True(AnimalFeedTimer.CanFeed(animal));
    }

    [AtlasScenario]
    [Trait("Layer", "Action")]
    [Trait("Kind", "HusbandryHandFeed")]
    public async Task HandFeed_Should_SetTimerOnly_When_Pregnant()
    {
        ITestPlayer joined = await World.JoinPlayer("HFPregnant");
        Entity animal = SpawnNear(joined, SheepFemale);
        EntityBehaviorMultiply? multiply = animal.GetBehavior<EntityBehaviorMultiply>();
        Assert.NotNull(multiply);
        multiply!.IsPregnant = true;

        Assert.False(AnimalHandFeed.VanillaWouldEat(animal));
        float before = Saturation(animal);

        HandFeedResult result = AnimalHandFeed.TryFeed(animal, joined.Player, food: null, CooldownHours);
        Assert.Equal(HandFeedResult.FedTimerOnly, result);
        Assert.Equal(before, Saturation(animal), 3);
        Assert.True(AnimalFeedTimer.TryGetReadyAt(animal, out _));
        Assert.False(AnimalFeedTimer.CanFeed(animal));
    }

    [AtlasScenario]
    [Trait("Layer", "Server")]
    [Trait("Kind", "Command")]
    public async Task HandFeedCommand_Should_ReportResult_When_EntityIdPassed()
    {
        ITestPlayer joined = await World.JoinPlayer("HFCommand");
        Entity animal = SpawnNear(joined, SheepMale);

        CommandResult status = await joined.ExecuteCommand($"/prosequor feedstatus {animal.EntityId}");
        Assert.True(status.Ok, status.Message);
        Assert.Contains("canFeed=True", status.Message);

        CommandResult fed = await joined.ExecuteCommand($"/prosequor handfeed 6 {animal.EntityId}");
        Assert.True(fed.Ok, fed.Message);
        Assert.Contains(nameof(HandFeedResult.FedWithPortion), fed.Message);

        CommandResult again = await joined.ExecuteCommand($"/prosequor handfeed 6 {animal.EntityId}");
        Assert.True(again.Ok, again.Message);
        Assert.Contains(nameof(HandFeedResult.NotReady), again.Message);
    }

    Entity SpawnNear(ITestPlayer joined, string code)
    {
        BlockPos pos = joined.Position.AddCopy(2, 0, 0);
        return World.SpawnEntity(code, pos);
    }

    static float Saturation(Entity animal) =>
        animal.WatchedAttributes.GetTreeAttribute("hunger")?.GetFloat("saturation", 0) ?? 0;
}

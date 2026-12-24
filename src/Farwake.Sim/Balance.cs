using System.Text.Json;

namespace Farwake.Sim;

public sealed record StructureSpec(int Alloy, int Propellant, int Minutes);
public sealed record ShipSpec(int Alloy, int Propellant, int Minutes, int Strike, int Guard, int Hold, int FuelPerHop, int MinutesPerHop, int Shipyard, int Moorings = 1);
public sealed record StartSpec(int Alloy, int Propellant, SortedDictionary<string, int> Levels, SortedDictionary<string, int> Ships);
public sealed record OccupationSpec(int Player, int Neutral, int Outpost);

public sealed record TraitSpec(string Label, string Blurb, int AlloyPercent = 0, int PropellantPercent = 0, int CapPercent = 0,
    int YardPercent = 0, int SensorMinutes = 0, int GuardPercent = 0, int FuelPercent = 0);

/// <summary>Every tunable number. Each world stores the copy it began with.</summary>
public sealed record Balance
{
    public int Version { get; init; }
    public required int[] RingPeriodsHours { get; init; }
    /// <summary>Slots per turn. Four means every moon is at a bridge for exactly one turn in five.</summary>
    public int RingStride { get; init; }
    public required StartSpec Start { get; init; }
    public required SortedDictionary<string, StructureSpec> Structures { get; init; }
    public int CostGrowthPermille { get; init; }
    public int TimeGrowthPermille { get; init; }
    public int MaxLevel { get; init; }
    public required int[] MineRate { get; init; }
    public required int[] RefineryRate { get; init; }
    public required int[] DepotCap { get; init; }
    public int ShipyardSpeedPercentPerLevel { get; init; }
    public int SensorMinutesPerLevel { get; init; }
    public int SensorSizeLevel { get; init; }
    public int SensorMissionLevel { get; init; }
    public int SpireGuardPercentPerLevel { get; init; }
    public int BaseCommandCapacity { get; init; }
    /// <summary>Spire levels that earn one more colony. A spire below this adds nothing, so conquest alone never pays for itself.</summary>
    public int SpireLevelsPerCommand { get; init; }
    public int MooringsPerColony { get; init; }
    public int MooringsPerShipyardLevel { get; init; }
    public int ReservePercent { get; init; }
    public required SortedDictionary<string, ShipSpec> Ships { get; init; }
    public required SortedDictionary<string, TraitSpec> Traits { get; init; }
    public int FuelPercentPerExtraColony { get; init; }
    public int FreeColonies { get; init; }
    public int MaxFleets { get; init; }
    public int MaxQueue { get; init; }
    public int MaxShipBatch { get; init; }
    public required OccupationSpec OccupationMinutes { get; init; }
    public int OccupationProductionPercent { get; init; }
    public int ContestedRatioPermille { get; init; }
    public int ContestedMinutes { get; init; }
    public int OccupierSightMinutes { get; init; }
    public int UnrestHours { get; init; }
    public int UnrestProductionPercent { get; init; }
    public int GraceHours { get; init; }
    public int ProtectionHours { get; init; }
    public int RestHours { get; init; }
    public int RestNoticeHours { get; init; }
    public int AllianceMax { get; init; }
    public int AllianceRejoinHours { get; init; }
    public int VictoryHours { get; init; }
    public int StrandedRetryMinutes { get; init; }
    public int RivalThinkMinutes { get; init; }
    /// <summary>How fast structures and ships are built, in percent. Only a sandbox's host changes these. See Tuning.cs.</summary>
    public int BuildSpeedPercent { get; init; } = 100;
    public int YardSpeedPercent { get; init; } = 100;

    public static Balance Default { get; } = Load();

    private static Balance Load()
    {
        using var stream = typeof(Balance).Assembly.GetManifestResourceStream("balance.v1.json")
            ?? throw new InvalidOperationException("balance.v1.json is not embedded.");
        return JsonSerializer.Deserialize<Balance>(stream, SimJson.Options)!;
    }

    private static int Grow(int value, int permille, int steps)
    {
        long v = value * 1000L;
        for (var i = 0; i < steps; i++) v = v * permille / 1000;
        return (int)((v + 500) / 1000);
    }

    /// <summary>Cost of going from <paramref name="level"/> to the next level.</summary>
    public Cost StructureCost(string structure, int level)
    {
        var s = Structures[structure];
        var steps = Math.Max(0, level - 1);
        return new Cost(Grow(s.Alloy, CostGrowthPermille, steps), Grow(s.Propellant, CostGrowthPermille, steps));
    }

    public long StructureMs(string structure, int level) =>
        Grow(Structures[structure].Minutes * 60, TimeGrowthPermille, Math.Max(0, level - 1)) * 1000L * 100 / BuildSpeedPercent;

    public long ShipMs(string ship, int shipyardLevel) =>
        Ships[ship].Minutes * 60_000L * 100 / (100 + ShipyardSpeedPercentPerLevel * Math.Max(0, shipyardLevel - 1)) * 100 / YardSpeedPercent;
}

public readonly record struct Cost(int Alloy, int Propellant)
{
    public static Cost operator *(Cost c, int n) => new(c.Alloy * n, c.Propellant * n);
}

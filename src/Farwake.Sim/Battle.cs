namespace Farwake.Sim;

/// <summary>One contributor to a battle. FleetId is null for a garrison.</summary>
public sealed record Force(string? FleetId, string? OwnerId, SortedDictionary<string, int> Ships);
public sealed record ForceOutcome(string? FleetId, string? OwnerId, IReadOnlyDictionary<string, int> Before, IReadOnlyDictionary<string, int> Lost, IReadOnlyDictionary<string, int> After);
public sealed record BattleOutcome(bool ArrivingWins, long ArrivingPower, long HoldingPower, int GuardPercent, long RatioPermille, long LossPermille,
    IReadOnlyList<ForceOutcome> Arriving, IReadOnlyList<ForceOutcome> Holding);

/// <summary>The published combat formula and nothing else. See CONTRACTS.md section 7.</summary>
public static class Battle
{
    /// <summary>Power in hundredths, so a percentage bonus stays exact.</summary>
    public static long Strike(Balance b, IEnumerable<Force> side) => side.Sum(f => f.Ships.Sum(s => (long)b.Ships[s.Key].Strike * s.Value)) * 100;
    public static long Guard(Balance b, IEnumerable<Force> side, int guardPercent) => side.Sum(f => f.Ships.Sum(s => (long)b.Ships[s.Key].Guard * s.Value)) * (100 + guardPercent);

    public static BattleOutcome Resolve(Balance b, IReadOnlyList<Force> arriving, IReadOnlyList<Force> holding, int guardPercent)
    {
        long strike = Strike(b, arriving), guard = Guard(b, holding, guardPercent);
        var arrivingWins = strike > guard;
        long winner = arrivingWins ? strike : guard, loser = arrivingWins ? guard : strike;
        return new BattleOutcome(arrivingWins, strike, guard, guardPercent,
            winner == 0 ? 0 : loser * 1000 / winner,
            winner == 0 ? 0 : (long)((Int128)loser * loser * 1000 / ((Int128)winner * winner)),
            arrivingWins ? Winners(arriving, loser, winner) : Losers(arriving),
            arrivingWins ? Losers(holding) : Winners(holding, loser, winner));
    }

    private static List<ForceOutcome> Losers(IReadOnlyList<Force> side) =>
        [.. side.Select(f => new ForceOutcome(f.FleetId, f.OwnerId, new SortedDictionary<string, int>(f.Ships), new SortedDictionary<string, int>(f.Ships), new SortedDictionary<string, int>()))];

    private static List<ForceOutcome> Winners(IReadOnlyList<Force> side, long loser, long winner)
    {
        var lost = side.Select(_ => new SortedDictionary<string, int>(StringComparer.Ordinal)).ToList();
        foreach (var ship in Ship.All)
        {
            var total = side.Sum(f => (long)f.Ships.GetValueOrDefault(ship));
            if (total == 0 || winner == 0) continue;
            // total x (loser / winner)^2, rounded half up, in exact integers.
            Int128 num = (Int128)total * loser * loser, den = (Int128)winner * winner;
            var losses = (long)((2 * num + den) / (2 * den));
            if (losses == 0) continue;
            // Largest remainder across contributing fleets; ties go to the garrison, then the lower fleet id.
            var shares = side.Select((f, i) => (i, f.FleetId, n: (Int128)f.Ships.GetValueOrDefault(ship) * losses)).ToList();
            var given = shares.ToDictionary(x => x.i, x => (long)(x.n / total));
            foreach (var x in shares.OrderByDescending(x => x.n % total).ThenBy(x => x.FleetId ?? "", IdOrder.Instance).Take((int)(losses - given.Values.Sum())))
                given[x.i]++;
            foreach (var (i, n) in given) if (n > 0) lost[i][ship] = (int)n;
        }
        return [.. side.Select((f, i) =>
        {
            var after = new SortedDictionary<string, int>(f.Ships, StringComparer.Ordinal);
            foreach (var (ship, n) in lost[i]) Simulation.AddShips(after, ship, -n);
            return new ForceOutcome(f.FleetId, f.OwnerId, new SortedDictionary<string, int>(f.Ships), lost[i], after);
        })];
    }
}

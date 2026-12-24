namespace Farwake.Sim;

/// <summary>Holding all three relays. CONTRACTS.md section 12.</summary>
public sealed partial class Simulation
{
    /// <summary>Call after anything that changes who owns or occupies a relay, or who is allied with whom.</summary>
    internal void TouchVictory()
    {
        var v = S.Victory;
        if (v.Winner is not null) return;
        var relays = S.Sites.Values.Where(s => s.Relay).ToList();
        var holder = relays.Count == 0 ? null : HolderOf(relays);
        if (holder != v.Holder)
        {
            if (v.Holder is not null) TellAll("relays", $"{PartyName(v.Holder)} no longer hold every relay. The count is reset.");
            if (holder is not null) TellAll("relays", $"{PartyName(holder)} hold all three relays. {B.VictoryHours} hours to victory.");
            v.Holder = holder;
            v.ElapsedMs = 0;
            v.RunningSinceMs = null;
        }
        if (holder is null) return;
        var occupied = relays.Any(r => r.Occupation is not null);
        if (occupied && v.RunningSinceMs is { } since) { v.ElapsedMs += Now - since; v.RunningSinceMs = null; }
        else if (!occupied && v.RunningSinceMs is null)
        {
            v.RunningSinceMs = Now;
            Schedule(EventKind.VictoryCheck, Math.Max(Now, Now + B.VictoryHours * 3_600_000L - v.ElapsedMs), holder); // a host may have shortened the count
        }
    }

    private string? HolderOf(List<Site> relays)
    {
        if (relays.Any(r => r.OwnerId is null)) return null;
        var owners = relays.Select(r => r.OwnerId!).Distinct().ToList();
        if (S.Players[owners[0]].AllianceId is { } a) return owners.All(o => S.Players[o].AllianceId == a) ? "a:" + a : null;
        return owners.Count == 1 ? "p:" + owners[0] : null;
    }

    private string PartyName(string holder) => holder[0] == 'a' ? S.Alliances.GetValueOrDefault(holder[2..])?.Name ?? "A former alliance" : NameOf(holder[2..]);

    private void OnVictoryCheck(ScheduledEvent ev)
    {
        var v = S.Victory;
        if (v.Winner is not null || v.Holder != ev.Ref || v.RunningSinceMs is not { } since || v.ElapsedMs + Now - since < B.VictoryHours * 3_600_000L) return;
        (v.Winner, v.WinnerName, v.WonMs) = (v.Holder, PartyName(v.Holder), Now);
        TellAll("victory", $"{v.WinnerName} held all three relays for {B.VictoryHours} hours and won. The world goes on.");
        Log("victory", $"{v.WinnerName} won.");
    }

    private void TellAll(string kind, string text) { foreach (var p in S.Players.Keys) Tell(p, kind, text); }
}

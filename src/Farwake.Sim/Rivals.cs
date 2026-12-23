namespace Farwake.Sim;
public sealed partial class Simulation
{
    private void OnRivalThink(ScheduledEvent ev) => Schedule(EventKind.RivalThink, Now + B.RivalThinkMinutes * 60_000L, ev.Ref);
}

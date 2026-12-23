using System.Text.Json;
namespace Farwake.Sim;
public sealed partial class Simulation
{
    private CommandResult AllianceCommand(Player me, string type, JsonElement payload) => throw new RuleException("unknown_command", "That order is not recognised.");
}

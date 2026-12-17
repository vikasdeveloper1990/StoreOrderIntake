namespace StoreOrderIntake;

/// <summary>The "Intake" section of appsettings.json.</summary>
public class IntakeOptions
{
    public string CapacityConfigFile { get; set; } = "data/capacity-config.json"; // relative to the app's output folder
    public string? SeedMessagesFile { get; set; } = "data/order-messages.json";   // replayed on startup; empty = none
    public string DecisionsFile { get; set; } = "out/decisions.jsonl";            // published decision events
    public bool ResetDatabaseOnStartup { get; set; } = true;                      // fresh, repeatable demo runs
    public int Partitions { get; set; } = 4;                                      // parallel consumers
}

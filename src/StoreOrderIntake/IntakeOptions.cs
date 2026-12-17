namespace StoreOrderIntake;

/// <summary>The "Intake" section of appsettings.json.</summary>
public class IntakeOptions
{
    public string CapacityConfigFile { get; set; } = "data/capacity-config.json"; // relative to the app's output folder
    public string MessagesFile { get; set; } = "data/order-messages.json";        // OMS messages, read on startup
    public string DecisionsFile { get; set; } = "out/decisions.jsonl";            // published decision events
    public bool ResetDatabaseOnStartup { get; set; } = true;                      // fresh, repeatable demo runs
    public int Partitions { get; set; } = 4;                                      // parallel consumers
}

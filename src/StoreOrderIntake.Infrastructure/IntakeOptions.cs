namespace StoreOrderIntake.Infrastructure;

/// <summary>Bound from the <c>Intake</c> configuration section.</summary>
public sealed class IntakeOptions
{
    public const string Section = "Intake";

    /// <summary>Relative paths resolve against the app's output directory, where <c>data/</c> is copied.</summary>
    public string CapacityConfigPath { get; set; } = "data/capacity-config.json";

    /// <summary>OMS messages to replay into the queue on startup. Empty means start idle.</summary>
    public string? SeedMessagesPath { get; set; } = "data/order-messages.json";

    /// <summary>A relative <c>Data Source</c> resolves against the content root.</summary>
    public string ConnectionString { get; set; } = "Data Source=storeorderintake.db";

    /// <summary>Drop and recreate the database on startup, so every run replays the seed file deterministically.</summary>
    public bool ResetDatabaseOnStartup { get; set; } = true;

    /// <summary>Number of parallel consumer lanes. Messages for the same store and ship date share a lane.</summary>
    public int Partitions { get; set; } = 4;

    /// <summary>A relative path resolves against the content root. Empty disables the file publisher.</summary>
    public string? DecisionsFilePath { get; set; } = "out/decisions.jsonl";
}

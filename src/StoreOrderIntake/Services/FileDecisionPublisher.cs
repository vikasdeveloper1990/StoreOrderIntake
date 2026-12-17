using Microsoft.Extensions.Options;

namespace StoreOrderIntake.Services;

/// <summary>Appends each decision event as one JSON line to the decisions file.</summary>
public class FileDecisionPublisher(IOptions<IntakeOptions> options) : IDecisionPublisher
{
    private readonly string _path = Path.GetFullPath(options.Value.DecisionsFile);

    public async Task PublishAsync(string payload, CancellationToken ct = default)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
        await File.AppendAllTextAsync(_path, payload + Environment.NewLine, ct);
    }
}

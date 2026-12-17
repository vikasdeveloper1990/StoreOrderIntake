namespace StoreOrderIntake.Services;

/// <summary>The output channel for decision events. Swap the implementation to publish somewhere else, such as Service Bus.</summary>
public interface IDecisionPublisher
{
    Task PublishAsync(string payload, CancellationToken ct = default);
}

using StoreOrderIntake.Models.Domain;
using StoreOrderIntake.Models.Messages;

namespace StoreOrderIntake.Services;

public interface IOrderIntakeService
{
    /// <summary>Decides one OMS message and saves the result. Safe to call again with the same message.</summary>
    Task<IntakeResult> ProcessAsync(OmsMessage message, CancellationToken ct = default);
}

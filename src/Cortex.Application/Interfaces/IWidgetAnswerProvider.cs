namespace Cortex.Application.Interfaces;

public interface IWidgetAnswerProvider
{
    Task<string> AnswerAsync(Guid organizationId, string question, CancellationToken ct, IReadOnlyList<ChatTurn>? history = null);
}

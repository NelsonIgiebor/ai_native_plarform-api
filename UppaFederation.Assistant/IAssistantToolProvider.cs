using Microsoft.Extensions.AI;

namespace UppaFederation.Assistant;

/// <summary>
/// Creates request-scoped tools whose delegates are bound to a trusted identity context.
/// Tool handlers must still enforce authorization at the data/API boundary.
/// </summary>
public interface IAssistantToolProvider
{
    IReadOnlyList<AITool> CreateTools(AssistantRequestContext context);
}

using Anthropic.Models.Messages;

namespace KnowledgeBase.Agent.Agents.Models;

/// <summary>
/// The provider and effort an agent runs on, the deployment's defaults and what the agent could switch to. A null
/// effort leaves it to the model.
/// </summary>
public sealed record AgentProviderSetting(
    string Agent,
    ModelProvider Provider,
    ModelProvider DefaultProvider,
    IReadOnlyList<ProviderChoice> Choices,
    Effort? Effort,
    Effort? DefaultEffort);

/// <summary>A provider an agent can be put on, with the model it would run, or why it cannot be chosen.</summary>
public sealed record ProviderChoice(ModelProvider Provider, string Model, string? Unavailable);

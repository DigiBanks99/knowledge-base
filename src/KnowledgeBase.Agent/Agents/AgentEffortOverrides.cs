using Anthropic.Models.Messages;

namespace KnowledgeBase.Agent.Agents;

/// <summary>The effort levels chosen on the settings page, and the deployment's defaults they override.</summary>
internal interface IAgentEffortOverrides
{
    /// <summary>
    /// The effort the deployment configures. An agent without one is left out: it runs on the model's own.
    /// </summary>
    IReadOnlyDictionary<string, Effort> Defaults { get; }

    /// <summary>The agents whose effort was chosen on the settings page, with that effort.</summary>
    IReadOnlyDictionary<string, Effort> Overrides { get; }

    /// <summary>Gives the agent <paramref name="effort"/>, or its default when it is null.</summary>
    void Set(string agent, Effort? effort);
}

/// <summary>The effort levels chosen on the settings page, as <c>{Agent}:Effort</c>.</summary>
internal sealed class AgentEffortOverrides(string path, IReadOnlyDictionary<string, Effort> defaults)
    : AgentOverrides<Effort>(path, nameof(AgentModelOptions.Effort)), IAgentEffortOverrides
{
    public IReadOnlyDictionary<string, Effort> Defaults { get; } = defaults;
}

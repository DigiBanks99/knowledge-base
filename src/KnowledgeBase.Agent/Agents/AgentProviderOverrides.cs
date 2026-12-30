namespace KnowledgeBase.Agent.Agents;

/// <summary>The providers chosen on the settings page, and the deployment's defaults they override.</summary>
internal interface IAgentProviderOverrides
{
    /// <summary>The provider the deployment configures for each known agent.</summary>
    IReadOnlyDictionary<string, ModelProvider> Defaults { get; }

    /// <summary>The agents whose provider was chosen on the settings page, with that provider.</summary>
    IReadOnlyDictionary<string, ModelProvider> Overrides { get; }

    /// <summary>Puts the agent on <paramref name="provider"/>, or back on its default when it is null.</summary>
    void Set(string agent, ModelProvider? provider);
}

/// <summary>
/// The providers chosen on the settings page, as <c>{Agent}:Provider</c>, read by the agent's chat client, the model
/// server's status signal and research's token counter.
/// </summary>
internal sealed class AgentProviderOverrides(string path, IReadOnlyDictionary<string, ModelProvider> defaults)
    : AgentOverrides<ModelProvider>(path, nameof(AgentModelOptions.Provider)), IAgentProviderOverrides
{
    public IReadOnlyDictionary<string, ModelProvider> Defaults { get; } = defaults;
}

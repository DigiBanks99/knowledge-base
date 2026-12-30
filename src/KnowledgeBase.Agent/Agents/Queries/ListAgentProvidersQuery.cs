using Anthropic.Models.Messages;

using KnowledgeBase.Agent.Agents.Models;

namespace KnowledgeBase.Agent.Agents.Queries;

public record struct ListAgentProvidersQuery;

internal sealed class ListAgentProvidersQueryHandler(
    IAgentProviderOverrides providers,
    IAgentEffortOverrides efforts,
    IConfiguration configuration)
{
    public IReadOnlyList<AgentProviderSetting> Handle(ListAgentProvidersQuery _) =>
        [.. KnownAgents.All.Select(agent => Describe(providers, efforts, configuration, agent))];

    /// <summary>The agent's provider and effort as the settings page shows them.</summary>
    internal static AgentProviderSetting Describe(
        IAgentProviderOverrides providers,
        IAgentEffortOverrides efforts,
        IConfiguration configuration,
        string agent)
    {
        ModelProvider defaultProvider = providers.Defaults.GetValueOrDefault(agent, ModelProvider.Anthropic);
        Effort? defaultEffort = efforts.Defaults.TryGetValue(agent, out Effort configured) ? configured : null;
        return new AgentProviderSetting(
            agent,
            providers.Overrides.GetValueOrDefault(agent, defaultProvider),
            defaultProvider,
            [
                .. AgentProviders.All.Select(provider => new ProviderChoice(
                    provider,
                    AgentProviders.Model(configuration, provider),
                    AgentProviders.Problem(configuration, provider)))
            ],
            efforts.Overrides.TryGetValue(agent, out Effort chosen) ? chosen : defaultEffort,
            defaultEffort);
    }
}

using Anthropic.Models.Messages;

using KnowledgeBase.Agent.Agents.Commands;
using KnowledgeBase.Agent.Agents.Queries;
using KnowledgeBase.Agent.Wiki;

namespace KnowledgeBase.Agent.Agents;

internal static class AgentsDependencyInjection
{
    extension(IHostApplicationBuilder builder)
    {
        /// <summary>
        /// Layers the providers and effort levels chosen on the settings page over the configuration. Call it before
        /// the agents are configured, so each starts on what was chosen for it.
        /// </summary>
        public IHostApplicationBuilder AddAgentOverrides()
        {
            string rootDirectory = builder.Configuration[$"{WikiConfigurationSettings.SectionName}:{nameof(WikiConfigurationSettings.RootDirectory)}"]
                ?? throw new InvalidOperationException(
                    $"'{WikiConfigurationSettings.SectionName}:{nameof(WikiConfigurationSettings.RootDirectory)}' is not set.");
            WikiConfigurationSettings wiki = new() { RootDirectory = rootDirectory };

            // Read before the overrides are layered on, so these are the deployment's own.
            Dictionary<string, ModelProvider> providers = KnownAgents.All.ToDictionary(
                agent => agent,
                agent => AgentProviders.Current(builder.Configuration, agent));
            Dictionary<string, Effort> efforts = [];
            foreach (string agent in KnownAgents.All)
            {
                if (AgentProviders.CurrentEffort(builder.Configuration, agent) is { } effort)
                {
                    efforts[agent] = effort;
                }
            }

            AgentProviderOverrides providerOverrides = new(wiki.AgentProvidersPath, providers);
            AgentEffortOverrides effortOverrides = new(wiki.AgentEffortsPath, efforts);
            builder.Configuration.Add(providerOverrides);
            builder.Configuration.Add(effortOverrides);
            builder.Services
                .AddSingleton<IAgentProviderOverrides>(providerOverrides)
                .AddSingleton<IAgentEffortOverrides>(effortOverrides)
                .AddSingleton<ListAgentProvidersQueryHandler>()
                .AddSingleton<SetAgentProviderCommandHandler>()
                .AddSingleton<SetAgentEffortCommandHandler>();

            return builder;
        }
    }
}

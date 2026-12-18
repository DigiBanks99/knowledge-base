using System.Reflection;

using KnowledgeBase.Agent.Agents;
using KnowledgeBase.Agent.Auth;
using KnowledgeBase.Agent.Common;
using KnowledgeBase.Agent.Wiki;

namespace KnowledgeBase.Agent.OpenApi;

/// <summary>
/// The build writes the OpenAPI document (<c>openapi.json</c>, from which the UI's types are generated) by starting
/// <c>Program</c> inside Microsoft.Extensions.ApiDescription.Server's GetDocument tool, with a server that never
/// listens. That start must not need the deployment's secrets or reach anything outside: placeholder settings stand in
/// for them, the background jobs are left out and the wiki is neither prepared nor watched.
/// </summary>
internal static class OpenApiDocumentGeneration
{
    /// <summary>Whether <c>Program</c> runs inside the build's GetDocument tool rather than as the API.</summary>
    public static bool IsActive { get; } = Assembly.GetEntryAssembly()?.GetName().Name == "GetDocument.Insider";

    extension(WebApplicationBuilder builder)
    {
        /// <summary>
        /// Replaces the settings a start needs with placeholders while the document is generated, so the document is
        /// the same on every machine and never depends on the author's configuration. Call it first.
        /// </summary>
        public WebApplicationBuilder AddOpenApiDocumentGenerationSettings()
        {
            if (!IsActive)
            {
                return builder;
            }

            // Beside the build output, so a clean removes it: the wiki is never prepared there, but the framework still
            // writes a data protection key and the API its log file.
            string root = Path.Combine(AppContext.BaseDirectory, "openapi-generation");
            Dictionary<string, string?> settings = new()
            {
                [ConfigFiles.ConfigDirectoryKey] = Path.Combine(root, "config"),
                [$"{WikiConfigurationSettings.SectionName}:{nameof(WikiConfigurationSettings.RootDirectory)}"] = root,
                ["ConnectionStrings:cache"] = "localhost:6379,abortConnect=false",
                [$"{AuthSettings.SectionName}:TenantId"] = "00000000-0000-0000-0000-000000000001",
                [$"{AuthSettings.SectionName}:ClientId"] = "00000000-0000-0000-0000-000000000002",
                [$"{AuthSettings.SectionName}:ClientSecret"] = "not-a-secret",
                [$"{AnthropicOptions.SectionName}:{nameof(AnthropicOptions.ApiKey)}"] = "not-a-key",
                [AgentInstructions.SharedInstructionsKey] = "Shared instructions.",
                [AgentInstructions.WikiRulesKey] = "Wiki rules."
            };
            foreach (string agent in KnownAgents.All)
            {
                settings[$"{agent}:Provider"] = nameof(ModelProvider.Anthropic);
                settings[$"{agent}:Instructions"] = $"You are the {agent}.";
            }

            builder.Configuration.AddInMemoryCollection(settings);
            return builder;
        }

        /// <summary>Leaves the API's background jobs out while the document is generated. Call it last.</summary>
        public WebApplicationBuilder WithoutBackgroundJobsForOpenApiDocumentGeneration()
        {
            if (!IsActive)
            {
                return builder;
            }

            ServiceDescriptor[] jobs = builder.Services
                .Where(service => service.ServiceType == typeof(IHostedService)
                    && service.ImplementationType?.Assembly == typeof(OpenApiDocumentGeneration).Assembly)
                .ToArray();
            foreach (ServiceDescriptor job in jobs)
            {
                builder.Services.Remove(job);
            }

            return builder;
        }
    }
}

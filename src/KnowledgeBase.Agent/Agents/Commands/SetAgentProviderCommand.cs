using KnowledgeBase.Agent.Agents.Errors;
using KnowledgeBase.Agent.Agents.Models;
using KnowledgeBase.Agent.Agents.Queries;

namespace KnowledgeBase.Agent.Agents.Commands;

/// <summary>The author's choice of provider for an agent, applied from the agent's next request.</summary>
public record SetAgentProviderCommand(string Agent, ModelProvider Provider);

internal sealed class SetAgentProviderCommandHandler(
    ILogger<SetAgentProviderCommandHandler> logger,
    IAgentProviderOverrides overrides,
    IAgentEffortOverrides efforts,
    IConfiguration configuration)
{
    public Result<AgentProviderSetting, SetAgentProviderFailure> Handle(SetAgentProviderCommand request) => Result
        .Success<string?, SetAgentProviderFailure>(KnownAgents.All.FirstOrDefault(agent => string.Equals(agent, request.Agent, StringComparison.OrdinalIgnoreCase)))
        .Ensure(agent => agent is not null, (SetAgentProviderFailure)new UnknownAgentError(request.Agent))
        .Map(agent => agent!)
        .Ensure(
            _ => Enum.IsDefined(request.Provider),
            (SetAgentProviderFailure)new ValidationError("ProviderInvalid", $"'{request.Provider}' is not a model provider."))
        .Bind(agent => AgentProviders.Problem(configuration, request.Provider) is { } problem
            ? Result.Failure<string, SetAgentProviderFailure>(new ProviderUnavailableError(agent, request.Provider, problem))
            : Result.Success<string, SetAgentProviderFailure>(agent))
        // Choosing the default clears the choice, so a later change to the deployment's default applies again.
        .Tap(agent => overrides.Set(
            agent,
            request.Provider == overrides.Defaults.GetValueOrDefault(agent, ModelProvider.Anthropic) ? null : request.Provider))
        .Tap(agent => logger.AgentProviderSet(agent, request.Provider))
        .Map(agent => ListAgentProvidersQueryHandler.Describe(overrides, efforts, configuration, agent));
}

/// <summary>Why a provider could not be chosen for an agent.</summary>
internal union SetAgentProviderFailure(ValidationError, UnknownAgentError, ProviderUnavailableError);

using Anthropic.Models.Messages;

using KnowledgeBase.Agent.Agents.Errors;
using KnowledgeBase.Agent.Agents.Models;
using KnowledgeBase.Agent.Agents.Queries;

namespace KnowledgeBase.Agent.Agents.Commands;

/// <summary>
/// The author's choice of effort for an agent, applied from the agent's next request. A null effort goes back to the
/// deployment's default.
/// </summary>
public record SetAgentEffortCommand(string Agent, Effort? Effort);

internal sealed class SetAgentEffortCommandHandler(
    ILogger<SetAgentEffortCommandHandler> logger,
    IAgentProviderOverrides providers,
    IAgentEffortOverrides overrides,
    IConfiguration configuration)
{
    public Result<AgentProviderSetting, SetAgentEffortFailure> Handle(SetAgentEffortCommand request) => Result
        .Success<string?, SetAgentEffortFailure>(KnownAgents.All.FirstOrDefault(agent => string.Equals(agent, request.Agent, StringComparison.OrdinalIgnoreCase)))
        .Ensure(agent => agent is not null, (SetAgentEffortFailure)new UnknownAgentError(request.Agent))
        .Map(agent => agent!)
        .Ensure(
            _ => request.Effort is not { } effort || Enum.IsDefined(effort),
            (SetAgentEffortFailure)new ValidationError("EffortInvalid", $"'{request.Effort}' is not an effort level."))
        // Choosing the default clears the choice, so a later change to the deployment's default applies again.
        .Tap(agent => overrides.Set(
            agent,
            overrides.Defaults.TryGetValue(agent, out Effort configured) && request.Effort == configured
                ? null
                : request.Effort))
        .Tap(agent => logger.AgentEffortSet(agent, AgentProviders.CurrentEffort(configuration, agent)?.ToString() ?? "the model's own"))
        .Map(agent => ListAgentProvidersQueryHandler.Describe(providers, overrides, configuration, agent));
}

/// <summary>Why an effort could not be chosen for an agent.</summary>
internal union SetAgentEffortFailure(ValidationError, UnknownAgentError);

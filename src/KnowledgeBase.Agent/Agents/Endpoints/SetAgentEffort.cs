using KnowledgeBase.Agent.Agents.Commands;
using KnowledgeBase.Agent.Agents.Errors;
using KnowledgeBase.Agent.Agents.Models;

using Microsoft.AspNetCore.Mvc;

using IResult = Microsoft.AspNetCore.Http.IResult;

namespace KnowledgeBase.Agent.Agents.Endpoints;

internal static class SetAgentEffort
{
    extension(IEndpointRouteBuilder endpoints)
    {
        internal IEndpointRouteBuilder MapSetAgentEffort()
        {
            endpoints
                .MapPut("effort", Handle)
                .WithName(nameof(SetAgentEffort))
                .WithSummary("Change an agent's effort")
                .WithDescription("Gives an agent an effort level from its next request, and keeps the choice across restarts. Choosing the deployment's default, or none, clears the choice. Only the Anthropic provider uses it.")
                .Produces<AgentProviderSetting>()
                .Produces(StatusCodes.Status400BadRequest)
                .Produces(StatusCodes.Status404NotFound)
                .Produces(StatusCodes.Status500InternalServerError);

            return endpoints;
        }
    }

    private static IResult Handle(
        [FromBody] SetAgentEffortCommand request,
        SetAgentEffortCommandHandler handler) => handler
        .Handle(request)
        .Match(
            Results.Ok,
            error => Results.Problem(error.Message, statusCode: error switch
            {
                ValidationError => StatusCodes.Status400BadRequest,
                UnknownAgentError => StatusCodes.Status404NotFound
            }));
}

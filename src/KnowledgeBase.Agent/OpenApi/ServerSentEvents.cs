using System.Text.Json.Nodes;

using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace KnowledgeBase.Agent.OpenApi;

/// <summary>The event types an endpoint's server-sent event stream sends, for its OpenAPI description.</summary>
internal sealed record ServerSentEventsMetadata(IReadOnlyList<string> EventTypes);

internal static class ServerSentEvents
{
    public const string ContentType = "text/event-stream";

    extension(RouteHandlerBuilder endpoint)
    {
        /// <summary>
        /// Describes a 200 response that is a server-sent event stream: one event of each of
        /// <paramref name="eventTypes"/> at a time, whose data is a <typeparamref name="TData"/> as JSON.
        /// </summary>
        public RouteHandlerBuilder ProducesServerSentEvents<TData>(params string[] eventTypes) => endpoint
            .Produces<TData>(StatusCodes.Status200OK, ContentType)
            .WithMetadata(new ServerSentEventsMetadata(eventTypes));
    }
}

/// <summary>
/// Rewrites a server-sent event stream's response the way OpenAPI 3.2 describes sequential media types: an
/// <c>itemSchema</c> for each event, naming its types, whose <c>data</c> holds the payload as JSON. ASP.NET Core
/// describes the payload as the schema of the whole response, which would claim the stream is a single JSON value.
/// </summary>
internal sealed class ServerSentEventsOperationTransformer : IOpenApiOperationTransformer
{
    public Task TransformAsync(OpenApiOperation operation, OpenApiOperationTransformerContext context, CancellationToken cancellationToken)
    {
        ServerSentEventsMetadata? metadata = context.Description.ActionDescriptor.EndpointMetadata
            .OfType<ServerSentEventsMetadata>()
            .LastOrDefault();
        if (metadata is null
            || operation.Responses?.TryGetValue(StatusCodes.Status200OK.ToString(), out IOpenApiResponse? response) is not true
            || response.Content?.TryGetValue(ServerSentEvents.ContentType, out IOpenApiMediaType? mediaType) is not true
            || mediaType is not OpenApiMediaType { Schema: { } payload } stream)
        {
            return Task.CompletedTask;
        }

        IOpenApiSchema eventType = new OpenApiSchema
        {
            Type = JsonSchemaType.String,
            Enum = [.. metadata.EventTypes.Select(name => (JsonNode)JsonValue.Create(name))]
        };
        // A component of its own (AskQuestionEventType) so the UI's generated types name the events it handles.
        if (operation.OperationId is { } operationId && context.Document is { } document)
        {
            string id = $"{operationId}EventType";
            document.AddComponent(id, eventType);
            eventType = new OpenApiSchemaReference(id, document);
        }

        stream.Schema = null;
        stream.ItemSchema = new OpenApiSchema
        {
            Type = JsonSchemaType.Object,
            Required = new HashSet<string> { "event", "data" },
            Properties = new Dictionary<string, IOpenApiSchema>
            {
                ["event"] = eventType,
                ["data"] = new OpenApiSchema
                {
                    Type = JsonSchemaType.String,
                    ContentMediaType = "application/json",
                    ContentSchema = payload
                }
            }
        };

        return Task.CompletedTask;
    }
}

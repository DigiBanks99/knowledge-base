using Microsoft.AspNetCore.OpenApi;

namespace KnowledgeBase.Agent.OpenApi;

internal static class OpenApiDependencyInjection
{
    extension(WebApplicationBuilder builder)
    {
        /// <summary>
        /// Describes the API as an OpenAPI 3.2 document. The build writes it to <c>openapi.json</c>, from which the UI's
        /// types are generated, so it must describe every response and event payload the UI reads.
        /// </summary>
        public WebApplicationBuilder AddOpenApiDocument()
        {
            builder.Services.AddOpenApi(options =>
            {
                // Endpoints declare their request bodies as nested types that share a name (SetTopicMuted.Body,
                // ClarifyTopic.Body, ...); without their declaring type the schemas would collide.
                options.CreateSchemaReferenceId = typeInfo =>
                {
                    string? id = OpenApiOptions.CreateDefaultSchemaReferenceId(typeInfo);
                    return id is not null && typeInfo.Type.DeclaringType is { } declaringType ? declaringType.Name + id : id;
                };
                options.AddSchemaTransformer<NumberSchemaTransformer>();
                options.AddOperationTransformer<ServerSentEventsOperationTransformer>();
            });

            return builder;
        }
    }
}

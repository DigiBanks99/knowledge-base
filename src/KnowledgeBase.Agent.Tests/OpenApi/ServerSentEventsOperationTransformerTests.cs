using KnowledgeBase.Agent.OpenApi;

using Microsoft.AspNetCore.Mvc.Abstractions;
using Microsoft.AspNetCore.Mvc.ApiExplorer;
using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace KnowledgeBase.Agent.Tests.OpenApi;

public sealed class ServerSentEventsOperationTransformerTests
{
    private readonly ServerSentEventsOperationTransformer _transformer = new();
    private readonly OpenApiDocument _document = new() { Components = new OpenApiComponents() };
    private readonly OpenApiSchemaReference _payload;
    private readonly OpenApiMediaType _stream;
    private readonly OpenApiOperation _operation;

    public ServerSentEventsOperationTransformerTests()
    {
        _payload = new OpenApiSchemaReference("ConversationStreamEvent", _document);
        _stream = new OpenApiMediaType { Schema = _payload };
        _operation = new OpenApiOperation
        {
            OperationId = "AskQuestion",
            Responses = new OpenApiResponses
            {
                ["200"] = new OpenApiResponse
                {
                    Description = "OK",
                    Content = new Dictionary<string, IOpenApiMediaType> { [ServerSentEvents.ContentType] = _stream }
                }
            }
        };
    }

    [Test]
    public async Task AnEndpointStreamsEvents()
    {
        await _transformer.TransformAsync(_operation, Context(new ServerSentEventsMetadata(["delta", "done", "error"])), CancellationToken.None);

        ItShouldNotDescribeTheStreamAsOnePayload();
        ItShouldNameTheEventTypesInAComponent();
        ItShouldRequireTheEventTypeAndData();
        ItShouldCarryThePayloadAsJsonInTheData();

        void ItShouldNotDescribeTheStreamAsOnePayload() => _stream.Schema.ShouldBeNull();

        void ItShouldNameTheEventTypesInAComponent()
        {
            _stream.ItemSchema!.Properties!["event"].ShouldBeOfType<OpenApiSchemaReference>().Reference.Id.ShouldBe("AskQuestionEventType");
            _document.Components!.Schemas!["AskQuestionEventType"].Enum!
                .Select(value => value.GetValue<string>())
                .ShouldBe(["delta", "done", "error"]);
        }

        void ItShouldRequireTheEventTypeAndData() => _stream.ItemSchema!.Required.ShouldBe(["event", "data"], ignoreOrder: true);

        void ItShouldCarryThePayloadAsJsonInTheData()
        {
            OpenApiSchema data = _stream.ItemSchema!.Properties!["data"].ShouldBeOfType<OpenApiSchema>();
            data.Type.ShouldBe(JsonSchemaType.String);
            data.ContentMediaType.ShouldBe("application/json");
            data.ContentSchema.ShouldBeSameAs(_payload);
        }
    }

    [Test]
    public async Task AnEndpointAnswersWithoutEvents()
    {
        await _transformer.TransformAsync(_operation, Context(), CancellationToken.None);

        ItShouldKeepItsSchema();
        ItShouldHaveNoItemSchema();

        void ItShouldKeepItsSchema() => _stream.Schema.ShouldBeSameAs(_payload);

        void ItShouldHaveNoItemSchema() => _stream.ItemSchema.ShouldBeNull();
    }

    private OpenApiOperationTransformerContext Context(params object[] metadata) => new()
    {
        DocumentName = "v1",
        Document = _document,
        Description = new ApiDescription { ActionDescriptor = new ActionDescriptor { EndpointMetadata = [.. metadata] } },
        ApplicationServices = Substitute.For<IServiceProvider>()
    };
}

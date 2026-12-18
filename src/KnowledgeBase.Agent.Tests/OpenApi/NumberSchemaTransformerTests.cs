using System.Text.Json;
using System.Text.Json.Serialization.Metadata;

using KnowledgeBase.Agent.OpenApi;

using Microsoft.AspNetCore.OpenApi;
using Microsoft.OpenApi;

namespace KnowledgeBase.Agent.Tests.OpenApi;

public sealed class NumberSchemaTransformerTests
{
    private readonly NumberSchemaTransformer _transformer = new();

    private readonly OpenApiSchemaTransformerContext _context = new()
    {
        DocumentName = "v1",
        JsonTypeInfo = JsonTypeInfo.CreateJsonTypeInfo<int>(JsonSerializerOptions.Web),
        JsonPropertyInfo = null,
        ParameterDescription = null,
        ApplicationServices = Substitute.For<IServiceProvider>()
    };

    [Test]
    public async Task ANumberMayBeReadFromAString()
    {
        OpenApiSchema schema = new()
        {
            Type = JsonSchemaType.Integer | JsonSchemaType.String,
            Format = "int32",
            Pattern = "^-?(?:0|[1-9]\\d*)$"
        };

        await _transformer.TransformAsync(schema, _context, CancellationToken.None);

        ItShouldBeAnIntegerOnly();
        ItShouldHaveNoPattern();
        ItShouldKeepItsFormat();

        void ItShouldBeAnIntegerOnly() => schema.Type.ShouldBe(JsonSchemaType.Integer);

        void ItShouldHaveNoPattern() => schema.Pattern.ShouldBeNull();

        void ItShouldKeepItsFormat() => schema.Format.ShouldBe("int32");
    }

    [Test]
    public async Task ANullableNumberMayBeReadFromAString()
    {
        OpenApiSchema schema = new() { Type = JsonSchemaType.Number | JsonSchemaType.String | JsonSchemaType.Null };

        await _transformer.TransformAsync(schema, _context, CancellationToken.None);

        ItShouldBeANullableNumber();

        void ItShouldBeANullableNumber() => schema.Type.ShouldBe(JsonSchemaType.Number | JsonSchemaType.Null);
    }

    [Test]
    public async Task AStringHasAPattern()
    {
        OpenApiSchema schema = new() { Type = JsonSchemaType.String, Pattern = "^[a-z]+$" };

        await _transformer.TransformAsync(schema, _context, CancellationToken.None);

        ItShouldStayAString();
        ItShouldKeepItsPattern();

        void ItShouldStayAString() => schema.Type.ShouldBe(JsonSchemaType.String);

        void ItShouldKeepItsPattern() => schema.Pattern.ShouldBe("^[a-z]+$");
    }
}

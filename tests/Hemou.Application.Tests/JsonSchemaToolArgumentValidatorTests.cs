using Hemou.Infrastructure.Workflow;

namespace Hemou.Application.Tests;

public sealed class JsonSchemaToolArgumentValidatorTests
{
    private readonly JsonSchemaToolArgumentValidator _validator = new();

    [Fact]
    public void Validate_NestedObjectArrayEnumPatternNumericBounds_AcceptsValidInput()
    {
        const string schema = """
            {
              "type": "object",
              "required": ["tag", "priority", "tags", "meta"],
              "additionalProperties": false,
              "properties": {
                "tag": { "type": "string", "minLength": 2, "maxLength": 10, "pattern": "^[A-Z]+-\\d+$" },
                "priority": { "type": "integer", "minimum": 1, "maximum": 5 },
                "tags": { "type": "array", "items": { "type": "string", "enum": ["pump", "valve"] } },
                "meta": {
                  "type": "object",
                  "required": ["unit"],
                  "additionalProperties": false,
                  "properties": {
                    "unit": { "type": "string", "minLength": 1 }
                  }
                }
              }
            }
            """;

        var ok = _validator.Validate(schema, """{"tag":"P-101","priority":2,"tags":["pump"],"meta":{"unit":"U100"}}""");
        Assert.True(ok.IsSuccess);
    }

    [Theory]
    [InlineData("""{"tag":"P","priority":2,"tags":["pump"],"meta":{"unit":"U100"}}""")]
    [InlineData("""{"tag":"invalid","priority":2,"tags":["pump"],"meta":{"unit":"U100"}}""")]
    [InlineData("""{"tag":"P-101","priority":9,"tags":["pump"],"meta":{"unit":"U100"}}""")]
    [InlineData("""{"tag":"P-101","priority":2.5,"tags":["pump"],"meta":{"unit":"U100"}}""")]
    [InlineData("""{"tag":"P-101","priority":2,"tags":["compressor"],"meta":{"unit":"U100"}}""")]
    [InlineData("""{"tag":"P-101","priority":2,"tags":["pump"],"meta":{}}""")]
    [InlineData("""{"tag":"P-101","priority":2,"tags":["pump"],"meta":{"unit":"U100"},"extra":1}""")]
    public void Validate_InvalidArguments_FailsClosed(string argsJson)
    {
        const string schema = """
            {
              "type": "object",
              "required": ["tag", "priority", "tags", "meta"],
              "additionalProperties": false,
              "properties": {
                "tag": { "type": "string", "minLength": 2, "maxLength": 10, "pattern": "^[A-Z]+-\\d+$" },
                "priority": { "type": "integer", "minimum": 1, "maximum": 5 },
                "tags": { "type": "array", "items": { "type": "string", "enum": ["pump", "valve"] } },
                "meta": {
                  "type": "object",
                  "required": ["unit"],
                  "additionalProperties": false,
                  "properties": {
                    "unit": { "type": "string", "minLength": 1 }
                  }
                }
              }
            }
            """;

        var result = _validator.Validate(schema, argsJson);
        Assert.True(result.IsFailure);
        Assert.Equal("workflow.invalid_arguments", result.Error.Code);
    }

    [Fact]
    public void ValidateSchema_UnknownKeyword_FailsClosedAtStartup()
    {
        const string badSchema = """{"type":"object","oneOf":[{"type":"string"}]}""";
        var ex = Assert.Throws<InvalidOperationException>(() => _validator.ValidateSchema(badSchema));
        Assert.Contains("oneOf", ex.Message, StringComparison.Ordinal);

        var validateResult = _validator.Validate(badSchema, "{}");
        Assert.True(validateResult.IsFailure);
    }
}

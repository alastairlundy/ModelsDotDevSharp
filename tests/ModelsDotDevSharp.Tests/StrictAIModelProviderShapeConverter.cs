using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModelsDotDevSharp.Tests;

/// <summary>
/// Test-only string enum converter that accepts a single named value but rejects numeric tokens
/// and comma-separated combinations such as "completions, responses".
/// </summary>
internal sealed class StrictAIModelProviderShapeConverter : JsonConverter<AIModelProviderShape>
{
    public override AIModelProviderShape Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException(
                $"Unsupported AIModelProviderShape token {reader.TokenType}; expected a single wire name such as \"responses\".");
        }

        string? text = reader.GetString();
        if (text is not null && text.Contains(',', StringComparison.Ordinal))
        {
            throw new JsonException(
                $"Unsupported AIModelProviderShape value \"{text}\"; expected a single wire name such as \"responses\".");
        }

        return text switch
        {
            "completions" => AIModelProviderShape.Completions,
            "responses" => AIModelProviderShape.Responses,
            _ => throw new JsonException(
                $"Unsupported AIModelProviderShape value \"{text}\"; expected \"completions\" or \"responses\"."),
        };
    }

    public override void Write(Utf8JsonWriter writer, AIModelProviderShape value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value switch
        {
            AIModelProviderShape.Completions => "completions",
            AIModelProviderShape.Responses => "responses",
            _ => throw new ArgumentOutOfRangeException(nameof(value)),
        });
    }
}
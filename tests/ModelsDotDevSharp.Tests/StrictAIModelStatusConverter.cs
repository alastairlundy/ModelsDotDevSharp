using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModelsDotDevSharp.Tests;

/// <summary>
/// Test-only string enum converter that accepts a single named value but rejects numeric tokens
/// and comma-separated combinations such as "alpha, beta".
/// </summary>
internal sealed class StrictAIModelStatusConverter : JsonConverter<AIModelStatus>
{
    public override AIModelStatus Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException(
                $"Unsupported AIModelStatus token {reader.TokenType}; expected a single wire name such as \"beta\".");
        }

        string? text = reader.GetString();
        if (text is not null && text.Contains(',', StringComparison.Ordinal))
        {
            throw new JsonException(
                $"Unsupported AIModelStatus value \"{text}\"; expected a single wire name such as \"beta\".");
        }

        return text switch
        {
            "alpha" => AIModelStatus.Alpha,
            "beta" => AIModelStatus.Beta,
            "deprecated" => AIModelStatus.Deprecated,
            _ => throw new JsonException(
                $"Unsupported AIModelStatus value \"{text}\"; expected \"alpha\", \"beta\" or \"deprecated\"."),
        };
    }

    public override void Write(Utf8JsonWriter writer, AIModelStatus value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value switch
        {
            AIModelStatus.Alpha => "alpha",
            AIModelStatus.Beta => "beta",
            AIModelStatus.Deprecated => "deprecated",
            _ => throw new ArgumentOutOfRangeException(nameof(value)),
        });
    }
}
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModelsDotDevSharp.Tests;

/// <summary>
/// Test-only string enum converter that accepts a single named value but rejects numeric tokens
/// and comma-separated combinations such as "toggle, budget_tokens".
/// </summary>
internal sealed class StrictAIModelReasoningOptionTypeConverter : JsonConverter<AIModelReasoningOptionType>
{
    public override AIModelReasoningOptionType Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType != JsonTokenType.String)
        {
            throw new JsonException(
                $"Unsupported AIModelReasoningOptionType token {reader.TokenType}; expected a single wire name such as \"effort\".");
        }

        string? text = reader.GetString();
        if (text is not null && text.Contains(',', StringComparison.Ordinal))
        {
            throw new JsonException(
                $"Unsupported AIModelReasoningOptionType value \"{text}\"; expected a single wire name such as \"effort\".");
        }

        return text switch
        {
            "toggle" => AIModelReasoningOptionType.Toggle,
            "budget_tokens" => AIModelReasoningOptionType.BudgetTokens,
            "effort" => AIModelReasoningOptionType.Effort,
            _ => throw new JsonException(
                $"Unsupported AIModelReasoningOptionType value \"{text}\"; expected \"toggle\", \"budget_tokens\" or \"effort\"."),
        };
    }

    public override void Write(Utf8JsonWriter writer, AIModelReasoningOptionType value, JsonSerializerOptions options)
    {
        writer.WriteStringValue(value switch
        {
            AIModelReasoningOptionType.Toggle => "toggle",
            AIModelReasoningOptionType.BudgetTokens => "budget_tokens",
            AIModelReasoningOptionType.Effort => "effort",
            _ => throw new ArgumentOutOfRangeException(nameof(value)),
        });
    }
}
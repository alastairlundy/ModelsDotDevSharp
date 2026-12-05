using System.Text.Json;
using System.Text.Json.Serialization;

namespace ModelsDotDevSharp.Tests;

/// <summary>
/// Strict test-only counterpart to the product's
/// <see cref="Converters.InterleavedBooleanOrObjectConverter"/>. The product converter
/// silently degrades a malformed object such as <c>{"field":123}</c> to the bare
/// boolean form (<c>Field = null</c>); this converter throws instead, preserving only
/// the valid boolean forms and the recognized field strings.
/// </summary>
internal sealed class StrictInterleavedBooleanOrObjectConverter : JsonConverter<AIModelInterleaved?>
{
    public override AIModelInterleaved? Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options)
    {
        if (reader.TokenType == JsonTokenType.True)
        {
            return new AIModelInterleaved { Field = null };
        }

        if (reader.TokenType == JsonTokenType.False || reader.TokenType == JsonTokenType.Null)
        {
            return null;
        }

        if (reader.TokenType == JsonTokenType.StartObject)
        {
            string? fieldName = null;
            bool hasField = false;
            while (reader.Read())
            {
                if (reader.TokenType == JsonTokenType.EndObject)
                {
                    break;
                }

                if (reader.TokenType == JsonTokenType.PropertyName)
                {
                    string propertyName = reader.GetString() ?? string.Empty;
                    reader.Read();
                    if (string.Equals(propertyName, "field", StringComparison.Ordinal))
                    {
                        hasField = true;
                        if (reader.TokenType != JsonTokenType.String)
                        {
                            throw new JsonException(
                                $"Unsupported interleaved field value of kind {reader.TokenType}; expected a string \"reasoning_content\" or \"reasoning_details\".");
                        }

                        fieldName = reader.GetString();
                    }
                    else
                    {
                        throw new JsonException(
                            $"Unsupported interleaved member \"{propertyName}\"; expected only \"field\".");
                    }
                }
            }

            if (!hasField)
            {
                return new AIModelInterleaved { Field = null };
            }

            return fieldName switch
            {
                "reasoning_content" => new AIModelInterleaved { Field = AIModelInterleavedField.ReasoningContent },
                "reasoning_details" => new AIModelInterleaved { Field = AIModelInterleavedField.ReasoningDetails },
                _ => throw new JsonException(
                    $"Unsupported interleaved field value \"{fieldName}\"; expected \"reasoning_content\" or \"reasoning_details\"."),
            };
        }

        throw new JsonException(
            $"Unexpected token type {reader.TokenType}. Expected boolean, null, or object for AIModelInterleaved?.");
    }

    public override void Write(Utf8JsonWriter writer, AIModelInterleaved? value, JsonSerializerOptions options)
    {
        if (value is null)
        {
            writer.WriteBooleanValue(false);
            return;
        }

        if (value.Field is null)
        {
            writer.WriteBooleanValue(true);
            return;
        }

        writer.WriteStartObject();
        writer.WritePropertyName("field");
        writer.WriteStringValue(value.Field.Value switch
        {
            AIModelInterleavedField.ReasoningContent => "reasoning_content",
            AIModelInterleavedField.ReasoningDetails => "reasoning_details",
            _ => throw new ArgumentOutOfRangeException(nameof(value)),
        });
        writer.WriteEndObject();
    }
}
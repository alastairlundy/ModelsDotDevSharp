using System.Text.Json.Serialization;

namespace ModelsDotDevSharp.Tests;

/// <summary>
/// Test-only string enum converter that accepts named values but rejects numeric tokens.
/// </summary>
internal sealed class StrictAIModelInterleavedFieldConverter() : JsonStringEnumConverter<AIModelInterleavedField>(allowIntegerValues: false);
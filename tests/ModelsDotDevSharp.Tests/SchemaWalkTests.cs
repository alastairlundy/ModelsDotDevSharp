using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;
using ModelsDotDevSharp.Converters;

namespace ModelsDotDevSharp.Tests;

/// <summary>
/// Verifies the drift-detection machinery itself: the strict context's registration and
/// converters, the reflection-derived expected keys, the walk's JSON paths in both drift
/// directions, dynamic-map peeling, and the allowlist mechanism.
/// </summary>
public class SchemaWalkTests
{
    [Test]
    public async Task MappedTypes_AreDerivedFromTheStrictContextRegistration()
    {
        await Assert.That(SchemaWalk.MappedTypes.Any(type => type == typeof(AIModelInfo))).IsTrue();
        await Assert.That(SchemaWalk.MappedTypes.Any(type => type == typeof(AIModelMetadata))).IsTrue();
        await Assert.That(SchemaWalk.MappedTypes.Any(type => type == typeof(AICatalog))).IsTrue();

        // Enums, arrays and primitives are leaves or containers - never walk roots - even if
        // they are registered so the strict context can bind them.
        await Assert.That(SchemaWalk.MappedTypes.Any(type => type.IsEnum || type.IsArray || type.IsPrimitive)).IsFalse();

        IJsonTypeInfoResolver resolver = SchemaWalkJsonContext.Default;
        foreach (Type type in SchemaWalk.MappedTypes)
        {
            await Assert.That(resolver.GetTypeInfo(type, SchemaWalkJsonContext.Default.Options)).IsNotNull();
        }
    }

    [Test]
    public async Task ExpectedKeys_ComeFromJsonPropertyNameAttributes()
    {
        IReadOnlySet<string> limitKeys = SchemaWalk.ExpectedKeys(typeof(AIModelLimit));
        await Assert.That(limitKeys.SetEquals(["context", "input", "output"])).IsTrue();

        IReadOnlySet<string> providerKeys = SchemaWalk.ExpectedKeys(typeof(AIProviderInfo));
        await Assert.That(providerKeys.SetEquals(["id", "npm", "name", "doc", "api", "env", "models"])).IsTrue();

        // The interleaved wire shape is converter-owned: the payload carries "field", not
        // the attribute's "interleaved".
        IReadOnlySet<string> interleavedKeys = SchemaWalk.ExpectedKeys(typeof(AIModelInterleaved));
        await Assert.That(interleavedKeys.SetEquals(["field"])).IsTrue();
    }

    [Test]
    public async Task StrictContext_RegistersTheNamedConverters()
    {
        JsonConverter[] converters = [.. SchemaWalkJsonContext.Default.Options.Converters];

        await Assert.That(converters.Any(converter => converter is FlexibleDateOnlyConverter)).IsTrue();
        await Assert.That(converters.Any(converter => converter is StrictInterleavedBooleanOrObjectConverter)).IsTrue();
        await Assert.That(converters.Any(converter => converter is StrictAIModelStatusConverter)).IsTrue();
        await Assert.That(converters.Any(converter => converter is StrictAIModelReasoningOptionTypeConverter)).IsTrue();
        await Assert.That(converters.Any(converter => converter is StrictAIModelProviderShapeConverter)).IsTrue();
        await Assert.That(converters.Any(converter => converter is JsonStringEnumConverter<AIModelInterleavedField>)).IsTrue();
    }

    [Test]
    public async Task StrictInterleavedConverter_RejectsMalformedFieldValues_PreservesValidForms()
    {
        // Malformed: non-string field values must throw instead of degrading to Field = null.
        string[] malformed = ["{\"field\":123}", "{\"field\":true}", "{\"field\":null}", "{\"field\":\"bogus\"}", "{\"rogue\":true}"];
        foreach (string body in malformed)
        {
            bool threw = false;
            try
            {
                JsonSerializer.Deserialize(body, SchemaWalkJsonContext.Default.AIModelInterleaved);
            }
            catch (JsonException)
            {
                threw = true;
            }

            await Assert.That(threw).IsTrue();
        }

        // Valid forms still bind: bare booleans/null and the recognized field strings.
        AIModelInterleaved? bare = JsonSerializer.Deserialize("true", SchemaWalkJsonContext.Default.AIModelInterleaved);
        await Assert.That(bare).IsNotNull();
        await Assert.That(bare.Field).IsNull();

        await Assert.That(JsonSerializer.Deserialize("false", SchemaWalkJsonContext.Default.AIModelInterleaved)).IsNull();
        await Assert.That(JsonSerializer.Deserialize("null", SchemaWalkJsonContext.Default.AIModelInterleaved)).IsNull();

        AIModelInterleaved? content = JsonSerializer.Deserialize(
            """{"field":"reasoning_content"}""", SchemaWalkJsonContext.Default.AIModelInterleaved);
        await Assert.That(content?.Field).IsEqualTo(AIModelInterleavedField.ReasoningContent);

        AIModelInterleaved? details = JsonSerializer.Deserialize(
            """{"field":"reasoning_details"}""", SchemaWalkJsonContext.Default.AIModelInterleaved);
        await Assert.That(details?.Field).IsEqualTo(AIModelInterleavedField.ReasoningDetails);
    }

    [Test]
    public async Task StrictAIModelStatusConverter_RejectsCommaSeparatedNames()
    {
        AIModelStatus beta = JsonSerializer.Deserialize(
            "\"beta\"", SchemaWalkJsonContext.Default.AIModelStatus);
        await Assert.That(beta).IsEqualTo(AIModelStatus.Beta);

        bool threw = false;
        try
        {
            JsonSerializer.Deserialize(
                "\"alpha, beta\"", SchemaWalkJsonContext.Default.AIModelStatus);
        }
        catch (JsonException)
        {
            threw = true;
        }

        await Assert.That(threw).IsTrue();
    }

    [Test]
    public async Task StrictAIModelReasoningOptionTypeConverter_RejectsCommaSeparatedNames()
    {
        await Assert.That(JsonSerializer.Deserialize(
                "\"toggle\"", SchemaWalkJsonContext.Default.AIModelReasoningOptionType))
            .IsEqualTo(AIModelReasoningOptionType.Toggle);
        await Assert.That(JsonSerializer.Deserialize(
                "\"budget_tokens\"", SchemaWalkJsonContext.Default.AIModelReasoningOptionType))
            .IsEqualTo(AIModelReasoningOptionType.BudgetTokens);
        await Assert.That(JsonSerializer.Deserialize(
                "\"effort\"", SchemaWalkJsonContext.Default.AIModelReasoningOptionType))
            .IsEqualTo(AIModelReasoningOptionType.Effort);

        bool threw = false;
        try
        {
            JsonSerializer.Deserialize(
                "\"toggle, budget_tokens\"", SchemaWalkJsonContext.Default.AIModelReasoningOptionType);
        }
        catch (JsonException)
        {
            threw = true;
        }

        await Assert.That(threw).IsTrue();
    }

    [Test]
    public async Task StrictAIModelProviderShapeConverter_RejectsCommaSeparatedNames()
    {
        await Assert.That(JsonSerializer.Deserialize(
                "\"completions\"", SchemaWalkJsonContext.Default.AIModelProviderShape))
            .IsEqualTo(AIModelProviderShape.Completions);
        await Assert.That(JsonSerializer.Deserialize(
                "\"responses\"", SchemaWalkJsonContext.Default.AIModelProviderShape))
            .IsEqualTo(AIModelProviderShape.Responses);

        bool threw = false;
        try
        {
            JsonSerializer.Deserialize(
                "\"completions, responses\"", SchemaWalkJsonContext.Default.AIModelProviderShape);
        }
        catch (JsonException)
        {
            threw = true;
        }

        await Assert.That(threw).IsTrue();
    }

    [Test]
    public async Task StrictContext_RejectsPayloadKeysWithNoMappedProperty()
    {
        const string body = """{"name":"GPT One","definitely_unmapped":true}""";

        bool threw = false;
        try
        {
            JsonSerializer.Deserialize(body, SchemaWalkJsonContext.Default.AIModelInfo);
        }
        catch (JsonException)
        {
            threw = true;
        }

        await Assert.That(threw).IsTrue();
    }

    [Test]
    public async Task ValidateCostTree_RejectsExtensionDataSwallowedKeys_AndBadOverrideValues()
    {
        // [JsonExtensionData] captures unknown cost members even with Disallow, so the
        // strict deserializer alone accepts both fragments below. The explicit cost
        // validator must reject them.
        const string mysteryBody = """{"input":1.0,"mystery_key":9}""";
        using (JsonDocument mystery = JsonDocument.Parse(mysteryBody))
        {
            AIModelCostInfo? strict = JsonSerializer.Deserialize(
                mysteryBody, SchemaWalkJsonContext.Default.AIModelCostInfo);
            await Assert.That(strict).IsNotNull();

            IReadOnlyList<SchemaDriftFinding> findings =
                SchemaWalk.ValidateCostTree(mystery.RootElement, "$.cost");
            await Assert.That(findings.Any(finding => string.Equals(finding.Key, "mystery_key", StringComparison.OrdinalIgnoreCase))).IsTrue();
        }

        const string badOverrideBody = """{"input":1.0,"context_over_200k":{"input":"cheap"}}""";
        using (JsonDocument badOverride = JsonDocument.Parse(badOverrideBody))
        {
            AIModelCostInfo? strict = JsonSerializer.Deserialize(
                badOverrideBody, SchemaWalkJsonContext.Default.AIModelCostInfo);
            await Assert.That(strict).IsNotNull();

            IReadOnlyList<SchemaDriftFinding> findings =
                SchemaWalk.ValidateCostTree(badOverride.RootElement, "$.cost");
            await Assert.That(findings.Any(finding => finding.Path.Contains("context_over_200k", StringComparison.Ordinal))).IsTrue();
        }

        // A valid override (numeric fields, null allowed) stays supported.
        const string validBody = """{"input":1.0,"context_over_200k":{"input":0.4,"output":1.8}}""";
        using (JsonDocument valid = JsonDocument.Parse(validBody))
        {
            IReadOnlyList<SchemaDriftFinding> findings =
                SchemaWalk.ValidateCostTree(valid.RootElement, "$.cost");
            await Assert.That(findings.Count).IsEqualTo(0);
        }
    }

    [Test]
    public async Task StrictContext_DeserializesApiJsonModelFragment()
    {
        // /api.json model value: enums, flexible dates, interleaved, provider override,
        // nested cost with tiers and a context_over_* extension key, experimental modes.
        const string modelBody = """
                                 {"name":"GPT One","type":"chat","canonical_model_id":"openai/gpt-1","status":"beta",
                                  "knowledge":"2024-05","release_date":"2024-01-15","last_updated":"2024-06-01",
                                  "attachment":true,"temperature":true,"reasoning":true,"structured_output":true,
                                  "tool_call":true,"open_weights":false,
                                  "modalities":{"input":["text"],"output":["text"]},
                                  "limit":{"context":400000,"input":400000,"output":128000},
                                  "cost":{"input":1.25,"output":10,"reasoning":4.4,"cache_read":0.5,"cache_write":2,
                                          "tiers":[{"input":0.4,"output":1.8,"cache_read":0.04,"cache_write":0.6,
                                                    "reasoning":0.8,"tier":{"type":"context","size":272000}}],
                                          "context_over_200k":{"input":0.4,"output":1.8}},
                                  "reasoning_options":[{"type":"effort","min":1,"max":3,"values":["low","medium","high"]}],
                                  "interleaved":{"field":"reasoning_content"},
                                  "provider":{"shape":"responses","npm":"openai","api":"https://api.openai.com"},
                                  "experimental":{"modes":{"fast":{"cost":{"input":0.2625,"output":0.875,"cache_read":0.0525},
                                                               "provider":{"body":{"service_tier":"priority"},
                                                                           "headers":{"x-mode":"fast"}}}}}}
                                 """;

        AIModelInfo? model = JsonSerializer.Deserialize(modelBody, SchemaWalkJsonContext.Default.AIModelInfo);
        await Assert.That(model).IsNotNull();
        await Assert.That(model.Status).IsEqualTo(AIModelStatus.Beta);
        await Assert.That(model.Knowledge).IsEqualTo(new DateOnly(2024, 5, 1));
        await Assert.That(model.ReasoningOptions?[0].Type).IsEqualTo(AIModelReasoningOptionType.Effort);
        await Assert.That(model.Interleaved?.Field).IsEqualTo(AIModelInterleavedField.ReasoningContent);
        await Assert.That(model.ProviderOverride?.Shape).IsEqualTo(AIModelProviderShape.Responses);
        await Assert.That(model.Cost?.ContextOverridesRaw).IsNotNull();
        await Assert.That(model.Cost?.ContextOverridesRaw?.ContainsKey("context_over_200k")).IsTrue();
    }

    [Test]
    public async Task StrictContext_DeserializesApiJsonProviderFragment()
    {
        // /api.json provider value, with the model id map peeled off (the walk owns that map).
        const string providerBody = """
                                    {"id":"openai","name":"OpenAI","npm":"openai","env":["OPENAI_API_KEY"],
                                     "doc":"https://docs.openai.com","api":"https://api.openai.com"}
                                    """;

        AIProviderInfo? provider = JsonSerializer.Deserialize(providerBody, SchemaWalkJsonContext.Default.AIProviderInfo);
        await Assert.That(provider).IsNotNull();
        await Assert.That(provider.Name).IsEqualTo("OpenAI");
    }

    [Test]
    public async Task StrictContext_DeserializesModelsJsonMetadataFragment()
    {
        // /models.json model metadata value.
        const string metadataBody = """
                                    {"name":"GPT One","description":"A helpful model","type":"chat","license":"Apache-2.0",
                                     "links":[{"label":"Model docs","url":"https://example.com/docs","type":"docs"}],
                                     "weights":[{"label":"Base","url":"https://example.com/w","format":"safetensors",
                                                 "quantization":"fp8"}]}
                                    """;

        AIModelMetadata? metadata = JsonSerializer.Deserialize(metadataBody, SchemaWalkJsonContext.Default.AIModelMetadata);
        await Assert.That(metadata).IsNotNull();
        await Assert.That(metadata.License).IsEqualTo("Apache-2.0");
    }

    [Test]
    public async Task StrictContext_DeserializesCatalogFragment()
    {
        // /catalog.json document.
        const string catalogBody = """
                                   {"models":{"oai/gpt-1":{"name":"GPT One","description":"A helpful model","license":"Apache-2.0"}},
                                    "providers":{"openai":{"name":"OpenAI"}}}
                                   """;

        AICatalog? catalog = JsonSerializer.Deserialize(catalogBody, SchemaWalkJsonContext.Default.AICatalog);
        await Assert.That(catalog).IsNotNull();
        await Assert.That(catalog.Models.ContainsKey("oai/gpt-1")).IsTrue();
        await Assert.That(catalog.Providers.ContainsKey("openai")).IsTrue();
    }

    [Test]
    public async Task Walk_ReportsUnmappedKeysAndStaleProperties_WithJsonPaths()
    {
        const string body = """
                            {"openai":{"models":{
                              "gpt-1":{"name":"GPT One","brand_new":true,
                                       "cost":{"input":1.0,"mystery_key":9,"context_over_200k":{"input":0.4}},
                                       "experimental":{"modes":{
                                         "fast":{"cost":{"input":0.2625},"rogue":true}}}}}}}
                            """;

        using JsonDocument document = JsonDocument.Parse(body);
        SchemaWalkReport report = SchemaWalk.WalkApiJson(document.RootElement);

        // Unmapped keys, each with the JSON path of the key itself - including one inside
        // the manually walked model id map and one inside the experimental mode map.
        await Assert.That(Has(report, SchemaDriftKind.UnmappedKey, "$.openai.models['gpt-1'].brand_new")).IsTrue();
        await Assert.That(Has(report, SchemaDriftKind.UnmappedKey, "$.openai.models['gpt-1'].cost.mystery_key")).IsTrue();
        await Assert.That(Has(report, SchemaDriftKind.UnmappedKey, "$.openai.models['gpt-1'].experimental.modes.fast.rogue")).IsTrue();

        // The cost object's context_over_* key is dynamic extension data, not drift.
        await Assert.That(report.Findings.Any(finding =>
            finding.Kind == SchemaDriftKind.UnmappedKey && finding.Path.Contains("context_over_200k", StringComparison.Ordinal))).IsFalse();

        // Stale mapped properties, including inside the walked maps.
        await Assert.That(Has(report, SchemaDriftKind.StaleProperty, "$.openai.name")).IsTrue();
        await Assert.That(Has(report, SchemaDriftKind.StaleProperty, "$.openai.models['gpt-1'].description")).IsTrue();
        await Assert.That(Has(report, SchemaDriftKind.StaleProperty, "$.openai.models['gpt-1'].experimental.modes.fast.provider")).IsTrue();

        // The id of a map value comes from its map key, so it is never stale there.
        await Assert.That(Has(report, SchemaDriftKind.StaleProperty, "$.openai.id")).IsFalse();
        await Assert.That(Has(report, SchemaDriftKind.StaleProperty, "$.openai.models['gpt-1'].id")).IsFalse();
    }

    [Test]
    public async Task Walk_SilencesOnlyAllowlistedKeys_AndEveryEntryCarriesAReason()
    {
        const string body = """{"name":"GPT One","brand_new":true,"deliberately_unmapped":true}""";
        using JsonDocument document = JsonDocument.Parse(body);

        // With an explicit empty allowlist, every unmapped key is reported - the same
        // hand-built fragment reports the stale direction alongside it.
        SchemaWalkReport withEmptyAllowlist = SchemaWalk.Walk(document.RootElement, typeof(AIModelInfo), allowlist: []);
        await Assert.That(UnmappedKeys(withEmptyAllowlist).Contains("brand_new")).IsTrue();
        await Assert.That(UnmappedKeys(withEmptyAllowlist).Contains("deliberately_unmapped")).IsTrue();
        await Assert.That(Has(withEmptyAllowlist, SchemaDriftKind.StaleProperty, "$.description")).IsTrue();

        // An allowlist entry silences its key; other unmapped keys still report.
        SchemaWalkAllowlistEntry[] allowlist = [new("deliberately_unmapped", "Speculative upstream field the library will map later.")];
        SchemaWalkReport withAllowlist = SchemaWalk.Walk(document.RootElement, typeof(AIModelInfo), allowlist: allowlist);
        await Assert.That(UnmappedKeys(withAllowlist).Contains("brand_new")).IsTrue();
        await Assert.That(UnmappedKeys(withAllowlist).Contains("deliberately_unmapped")).IsFalse();

        // Every allowlist entry must carry a written reason.
        await Assert.That(SchemaWalkAllowlist.Entries.All(entry => !string.IsNullOrWhiteSpace(entry.Reason))).IsTrue();
    }

    private static bool Has(SchemaWalkReport report, SchemaDriftKind kind, string path) =>
        report.Findings.Any(finding => finding.Kind == kind && string.Equals(finding.Path, path, StringComparison.OrdinalIgnoreCase));

    private static HashSet<string> UnmappedKeys(SchemaWalkReport report) =>
        [.. report.Findings.Where(finding => finding.Kind == SchemaDriftKind.UnmappedKey).Select(finding => finding.Key)];
}
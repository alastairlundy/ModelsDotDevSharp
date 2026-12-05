using System.Text.Json.Serialization;
using ModelsDotDevSharp.Converters;

namespace ModelsDotDevSharp.Tests;

/// <summary>
/// The strict, test-only counterpart to the product's contexts. Every registered type
/// deserializes with <see cref="JsonUnmappedMemberHandling.Disallow"/>, so a payload key with no
/// mapped property throws instead of silently disappearing, and the four wire enums are read
/// through the generic string enum converters with integer values disabled (never the
/// non-generic converter, which is not native-AOT-safe). The product's flattening converters are deliberately absent: they
/// hardcode the product's contexts, so <see cref="SchemaWalk"/> peels the dynamic maps
/// manually instead. The tests project is never AOT-published, which is what makes a
/// test-only context acceptable here.
/// </summary>
/// <remarks>
/// The [JsonSerializable] registrations below are the single expected-shape source shared by
/// both drift mechanisms in this file: the generator emits one <c>JsonTypeInfo</c>
/// property per type it binds, and <see cref="SchemaWalk.MappedTypes"/> is derived from those
/// properties, so adding or removing a mapped type here moves the strict context and the
/// reflection walk together - they cannot drift apart.
/// </remarks>
[JsonSerializable(typeof(AICatalog))]
[JsonSerializable(typeof(AIProviderInfo))]
[JsonSerializable(typeof(AIModelInfo))]
[JsonSerializable(typeof(AIModelMetadata))]
[JsonSerializable(typeof(AIModelCostInfo))]
[JsonSerializable(typeof(AIModelCostTier))]
[JsonSerializable(typeof(AIModelTierInfo))]
[JsonSerializable(typeof(AIModelModalities))]
[JsonSerializable(typeof(AIModelLimit))]
[JsonSerializable(typeof(AIModelReasoningOption))]
[JsonSerializable(typeof(AIModelInterleaved))]
[JsonSerializable(typeof(AIModelExperimental))]
[JsonSerializable(typeof(AIModelExperimentalMode))]
[JsonSerializable(typeof(AIModelModeProvider))]
[JsonSerializable(typeof(AIModelProviderOverride))]
[JsonSerializable(typeof(AIModelWeightInfo))]
[JsonSerializable(typeof(AIModelBenchmark))]
[JsonSerializable(typeof(AIModelLinkInfo))]
[JsonSerializable(typeof(AIModelStatus))]
[JsonSerializable(typeof(AIModelReasoningOptionType))]
[JsonSerializable(typeof(AIModelProviderShape))]
[JsonSerializable(typeof(AIModelInterleavedField))]
[JsonSourceGenerationOptions(
    UnmappedMemberHandling = JsonUnmappedMemberHandling.Disallow,
    Converters =
    [
        typeof(FlexibleDateOnlyConverter),
        typeof(StrictInterleavedBooleanOrObjectConverter),
        typeof(StrictAIModelStatusConverter),
        typeof(StrictAIModelReasoningOptionTypeConverter),
        typeof(StrictAIModelProviderShapeConverter),
        typeof(StrictAIModelInterleavedFieldConverter),
    ])]
public partial class SchemaWalkJsonContext : JsonSerializerContext
{
}
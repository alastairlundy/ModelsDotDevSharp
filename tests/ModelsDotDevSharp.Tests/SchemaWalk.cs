/*
    MIT License

    Copyright (c) 2026 Alastair Lundy

    Permission is hereby granted, free of charge, to any person obtaining a copy
    of this software and associated documentation files (the "Software"), to deal
    in the Software without restriction, including without limitation the rights
    to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
    copies of the Software, and to permit persons to whom the Software is
    furnished to do so, subject to the following conditions:

    The above copyright notice and this permission notice shall be included in all
    copies or substantial portions of the Software.

    THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
    IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
    FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
    AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
    LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
    OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
    SOFTWARE.
 */

using System.Collections;
using System.Collections.Concurrent;
using System.Globalization;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.Json.Serialization.Metadata;

namespace ModelsDotDevSharp.Tests;

/// <summary>
/// Two-directional payload drift detection: a reflection walk that compares every mapped
/// object's expected JSON keys (derived from <c>[JsonPropertyName]</c>) against the keys a
/// payload actually carries, reporting unmapped keys and stale properties with their JSON
/// paths. It pairs with <see cref="SchemaWalkJsonContext"/>, whose
/// <c>JsonUnmappedMemberHandling.Disallow</c> supplies throw-safety for values; both mechanisms
/// take their type list from that context's registrations, so they stay in sync.
/// </summary>
/// <remarks>
/// The dynamic maps - the provider id map at the <c>/api.json</c> root, the model id map under
/// each provider's <c>models</c> (and the model id map at the <c>/models.json</c> root), and
/// the <c>experimental.modes</c> map - are walked manually here. The product's flattening
/// converters are never used: they deserialize through the product's contexts, and the wire
/// shape of those maps is owned by this walk instead.
/// </remarks>
public static class SchemaWalk
{
    /// <summary>
    /// The mapped object types to walk: every wire-keyed type bound by
    /// <see cref="SchemaWalkJsonContext"/>. Derived from the context's own generated type
    /// metadata (which the [JsonSerializable] registrations produce), which makes the strict
    /// context the single expected-shape source feeding both mechanisms.
    /// </summary>
    public static IReadOnlyList<Type> MappedTypes { get; } = DiscoverMappedTypes();

    private static readonly HashSet<Type> s_mappedTypes = [.. MappedTypes];

    private static readonly ConcurrentDictionary<Type, IReadOnlySet<string>> s_expectedKeys = new();

    private static readonly ConcurrentDictionary<Type, IReadOnlyDictionary<string, PropertyInfo>> s_propertiesByWireKey = new();

    private static readonly ConcurrentDictionary<Type, bool> s_hasExtensionData = new();

    // Wire shapes that a converter owns instead of the [JsonPropertyName] attributes. Each
    // entry exists because the registered converter, not the attribute, decides which keys the
    // payload carries for that type.
    private static readonly IReadOnlyDictionary<Type, WalkShape> s_converterShapes = new Dictionary<Type, WalkShape>
    {
        // InterleavedBooleanOrObjectConverter reads the "field" member of the interleaved
        // object (or a bare boolean), so the [JsonPropertyName("interleaved")] on
        // AIModelInterleaved.Field is never consulted on the wire; expect "field".
        [typeof(AIModelInterleaved)] = new(new HashSet<string>(StringComparer.OrdinalIgnoreCase) { "field" }, DynamicKeyPrefix: null),

        // AIModelCostInfo carries [JsonExtensionData]: keys prefixed "context_over_" become
        // typed context overrides after post-processing (and stay cost-shaped), while any
        // other extra key would be silently swallowed instead of throwing.
        [typeof(AIModelCostInfo)] = new(
            WireKeys: null,
            DynamicKeyPrefix: "context_over_",
            DynamicValueType: typeof(AIModelCostInfo)),
    };

    /// <summary>
    /// The expected JSON key set of <paramref name="type"/>, derived from its
    /// <c>[JsonPropertyName]</c> attributes via reflection, with converter-owned wire shapes
    /// (see <c>s_converterShapes</c>) taking precedence where a registered converter reads
    /// different keys than the attribute declares.
    /// </summary>
    public static IReadOnlySet<string> ExpectedKeys(Type type)
    {
        ArgumentNullException.ThrowIfNull(type);

        return s_expectedKeys.GetOrAdd(type, static candidate =>
        {
            if (s_converterShapes.TryGetValue(candidate, out WalkShape? shape) && shape.WireKeys is not null)
            {
                return shape.WireKeys;
            }

            HashSet<string> keys = [];
            foreach (PropertyInfo property in candidate.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetCustomAttribute<JsonPropertyNameAttribute>() is { Name: { } name })
                {
                    keys.Add(name);
                }
            }

            return keys;
        });
    }

    /// <summary>
    /// Walks one JSON object against <paramref name="type"/>'s expected shape, reporting every
    /// unmapped key and every stale property with its JSON path below
    /// <paramref name="path"/>. Keys on <see cref="SchemaWalkAllowlist.Entries"/> (or on a
    /// caller-supplied allowlist) are silenced; each silencing entry carries a written reason.
    /// </summary>
    /// <param name="element">A JSON object to walk.</param>
    /// <param name="type">A type bound by <see cref="SchemaWalkJsonContext"/>.</param>
    /// <param name="path">The JSON path <paramref name="element"/> sits at, defaulting to the root.</param>
    /// <param name="allowlist">
    /// Allowlist to consult; when null, <see cref="SchemaWalkAllowlist.Entries"/> applies.
    /// </param>
    public static SchemaWalkReport Walk(
        JsonElement element,
        Type type,
        string path = "$",
        IReadOnlyList<SchemaWalkAllowlistEntry>? allowlist = null)
    {
        IReadOnlyList<SchemaWalkAllowlistEntry> effectiveAllowlist = allowlist ?? SchemaWalkAllowlist.Entries;

        if (element.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException($"Expected a JSON object to walk for '{type.Name}'.", nameof(element));
        }

        if (type is null || !s_mappedTypes.Contains(type))
        {
            throw new ArgumentException(
                $"'{type}' is not bound by {nameof(SchemaWalkJsonContext)}, so it has no expected shape to walk against.",
                nameof(type));
        }

        List<SchemaDriftFinding> findings = [];
        WalkObject(element, type, path, idFromMapKey: false, findings, effectiveAllowlist);
        return new SchemaWalkReport(findings);
    }

    /// <summary>
    /// Walks a full <c>/api.json</c> document. The root is the dynamic provider id map: each
    /// entry is walked as an <see cref="AIProviderInfo"/> whose id comes from its map key
    /// (the product's flattening converter does the same peeling; this walk does it manually).
    /// </summary>
    public static SchemaWalkReport WalkApiJson(
        JsonElement root,
        IReadOnlyList<SchemaWalkAllowlistEntry>? allowlist = null) =>
        WalkDynamicMap(root, typeof(AIProviderInfo), "provider id map", allowlist);

    /// <summary>
    /// Walks a full <c>/models.json</c> document. The root is the dynamic model id map: each
    /// entry is walked as an <see cref="AIModelMetadata"/> whose id comes from its map key.
    /// </summary>
    public static SchemaWalkReport WalkModelsJson(
        JsonElement root,
        IReadOnlyList<SchemaWalkAllowlistEntry>? allowlist = null) =>
        WalkDynamicMap(root, typeof(AIModelMetadata), "model id map", allowlist);

    /// <summary>
    /// Walks a full <c>/catalog.json</c> document as an <see cref="AICatalog"/>, descending
    /// manually through its <c>providers</c> and <c>models</c> id maps.
    /// </summary>
    public static SchemaWalkReport WalkCatalogJson(
        JsonElement root,
        IReadOnlyList<SchemaWalkAllowlistEntry>? allowlist = null) =>
        Walk(root, typeof(AICatalog), path: "$", allowlist);

    private static IReadOnlyList<Type> DiscoverMappedTypes() =>
        [.. typeof(SchemaWalkJsonContext)
            .GetProperties(BindingFlags.Public | BindingFlags.Instance | BindingFlags.DeclaredOnly)
            .Select(property => property.PropertyType)
            .Where(propertyType => propertyType.IsGenericType
                && propertyType.GetGenericTypeDefinition() == typeof(JsonTypeInfo<>))
            .Select(propertyType => propertyType.GetGenericArguments()[0])
            .Where(IsMappedShape)
            .Distinct()];

    private static bool IsMappedShape(Type type) =>
        !type.IsEnum
        && !type.IsArray
        && !type.IsPrimitive
        && type.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Any(property => property.GetCustomAttribute<JsonPropertyNameAttribute>() is not null);

    private static SchemaWalkReport WalkDynamicMap(
        JsonElement root,
        Type valueType,
        string mapName,
        IReadOnlyList<SchemaWalkAllowlistEntry>? allowlist)
    {
        if (root.ValueKind != JsonValueKind.Object)
        {
            throw new ArgumentException($"The {mapName} must be a JSON object keyed by id.", nameof(root));
        }

        IReadOnlyList<SchemaWalkAllowlistEntry> effectiveAllowlist = allowlist ?? SchemaWalkAllowlist.Entries;
        List<SchemaDriftFinding> findings = [];
        foreach (JsonProperty entry in root.EnumerateObject())
        {
            WalkValue(entry.Value, valueType, Member("$", entry.Name), idFromMapKey: true, findings, effectiveAllowlist);
        }

        return new SchemaWalkReport(findings);
    }

    private static void WalkObject(
        JsonElement element,
        Type type,
        string path,
        bool idFromMapKey,
        List<SchemaDriftFinding> findings,
        IReadOnlyList<SchemaWalkAllowlistEntry> allowlist)
    {
        if (type == typeof(AIModelInterleaved))
        {
            ValidateInterleavedObject(element, path, findings);
        }

        IReadOnlySet<string> expectedKeys = ExpectedKeys(type);
        IReadOnlyDictionary<string, PropertyInfo> properties = PropertiesByWireKey(type);
        s_converterShapes.TryGetValue(type, out WalkShape? shape);
        bool extensionData = HasExtensionData(type);

        HashSet<string> presentKeys = new(StringComparer.Ordinal);
        foreach (JsonProperty member in element.EnumerateObject())
        {
            if (expectedKeys.Contains(member.Name))
            {
                presentKeys.Add(member.Name);
                if (properties.TryGetValue(member.Name, out PropertyInfo? property))
                {
                    WalkValue(member.Value, property.PropertyType, Member(path, member.Name),
                        idFromMapKey: false, findings, allowlist);
                }

                continue;
            }

            if (IsAllowlistedOrDynamic(member, path, shape, findings, allowlist))
            {
                continue;
            }

            findings.Add(new SchemaDriftFinding(
                SchemaDriftKind.UnmappedKey,
                Member(path, member.Name),
                member.Name,
                extensionData
                    ? "absorbed by the type's [JsonExtensionData] property instead of a mapped property"
                    : null));
        }

        ReportStaleProperties(expectedKeys, presentKeys, type, path, idFromMapKey, findings);
    }

    private static bool IsAllowlistedOrDynamic(
        JsonProperty member,
        string path,
        WalkShape? shape,
        List<SchemaDriftFinding> findings,
        IReadOnlyList<SchemaWalkAllowlistEntry> allowlist)
    {
        if (allowlist.Any(entry => string.Equals(entry.Key, member.Name, StringComparison.Ordinal)))
        {
            return true;
        }

        if (shape?.DynamicKeyPrefix is not { } prefix || !member.Name.StartsWith(prefix, StringComparison.Ordinal))
        {
            return false;
        }

        // A dynamic extension-data key. When its value has a known shape (for example,
        // context_over_* holds a cost object), walk it so drift inside the dynamic key is caught too.
        if (shape.DynamicValueType is not { } dynamicValueType || member.Value.ValueKind == JsonValueKind.Null)
        {
            return true;
        }

        if (member.Value.ValueKind != JsonValueKind.Object)
        {
            findings.Add(new SchemaDriftFinding(
                SchemaDriftKind.UnmappedKey,
                Member(path, member.Name),
                member.Name,
                $"unsupported {prefix}* override value of kind {member.Value.ValueKind}; expected a cost object or null"));
            return true;
        }

        WalkValue(member.Value, dynamicValueType, Member(path, member.Name), idFromMapKey: false, findings, allowlist);
        return true;
    }

    private static void ReportStaleProperties(
        IReadOnlySet<string> expectedKeys,
        HashSet<string> presentKeys,
        Type type,
        string path,
        bool idFromMapKey,
        List<SchemaDriftFinding> findings)
    {
        foreach (string key in expectedKeys)
        {
            if (presentKeys.Contains(key))
            {
                continue;
            }

            if (idFromMapKey && string.Equals(key, "id", StringComparison.Ordinal))
            {
                // Inside a dynamic id map the id comes from the map key, which is not a
                // JSON member of the value object - its absence is not staleness.
                continue;
            }

            findings.Add(new SchemaDriftFinding(SchemaDriftKind.StaleProperty, Member(path, key), key, DeclaringType: type));
        }
    }

    private static void WalkValue(
        JsonElement value,
        Type declaredType,
        string path,
        bool idFromMapKey,
        List<SchemaDriftFinding> findings,
        IReadOnlyList<SchemaWalkAllowlistEntry> allowlist)
    {
        Type type = Nullable.GetUnderlyingType(declaredType) ?? declaredType;

        if (TryGetDictionaryValueType(type, out Type? dictionaryValueType))
        {
            WalkDictionary(value, dictionaryValueType, path, findings, allowlist);
            return;
        }

        Type? elementType = EnumerableElementType(type);
        if (elementType is not null)
        {
            WalkEnumerable(value, elementType, path, findings, allowlist);
            return;
        }

        if (value.ValueKind == JsonValueKind.Object && s_mappedTypes.Contains(type))
        {
            WalkObject(value, type, path, idFromMapKey, findings, allowlist);
            return;
        }

        if (type == typeof(AIModelInterleaved))
        {
            ValidateInterleavedValue(value, path, findings);
        }

        // Scalars, booleans standing in for AIModelInterleaved, and free-form objects are
        // leaves: they have no keys of their own to check.
    }

    private static bool TryGetDictionaryValueType(Type type, out Type valueType)
    {
        if (type.IsGenericType)
        {
            Type definition = type.GetGenericTypeDefinition();
            if (definition == typeof(Dictionary<,>)
                || definition == typeof(IDictionary<,>)
                || definition == typeof(IReadOnlyDictionary<,>))
            {
                valueType = type.GetGenericArguments()[1];
                return true;
            }
        }

        valueType = typeof(object);
        return false;
    }

    private static void WalkDictionary(
        JsonElement value,
        Type valueType,
        string path,
        List<SchemaDriftFinding> findings,
        IReadOnlyList<SchemaWalkAllowlistEntry> allowlist)
    {
        if (value.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        // A dictionary whose value type is mapped is a dynamic map (the experimental
        // mode map, the catalog's id maps): its keys are data, not drift. Free-form
        // dictionaries (headers, bodies, context sizes) carry no expected keys.
        if (!s_mappedTypes.Contains(valueType))
        {
            return;
        }

        foreach (JsonProperty member in value.EnumerateObject())
        {
            WalkValue(member.Value, valueType, Member(path, member.Name), idFromMapKey: true, findings, allowlist);
        }
    }

    private static void WalkEnumerable(
        JsonElement value,
        Type elementType,
        string path,
        List<SchemaDriftFinding> findings,
        IReadOnlyList<SchemaWalkAllowlistEntry> allowlist)
    {
        if (value.ValueKind == JsonValueKind.Object)
        {
            // A declared array arriving as an object is a dynamic id map (the model id
            // map under a provider's "models"): walk it manually instead of flattening.
            if (!s_mappedTypes.Contains(elementType))
            {
                return;
            }

            foreach (JsonProperty member in value.EnumerateObject())
            {
                WalkValue(member.Value, elementType, Member(path, member.Name), idFromMapKey: true, findings, allowlist);
            }

            return;
        }

        if (value.ValueKind != JsonValueKind.Array || !s_mappedTypes.Contains(elementType))
        {
            return;
        }

        int index = 0;
        foreach (JsonElement item in value.EnumerateArray())
        {
            WalkValue(item, elementType, path + "[" + index.ToString(CultureInfo.InvariantCulture) + "]",
                idFromMapKey: false, findings, allowlist);
            index++;
        }
    }

    private static void ValidateInterleavedValue(JsonElement value, string path, List<SchemaDriftFinding> findings)
    {
        // The product converter accepts bare booleans/null; anything else must be an object.
        if (value.ValueKind is JsonValueKind.True or JsonValueKind.False or JsonValueKind.Null)
        {
            return;
        }

        findings.Add(new SchemaDriftFinding(
            SchemaDriftKind.UnmappedKey,
            path,
            "interleaved",
            $"unsupported interleaved value of kind {value.ValueKind}; expected a boolean or an object with a string \"field\""));
    }

    private static void ValidateInterleavedObject(JsonElement value, string path, List<SchemaDriftFinding> findings)
    {
        if (!value.TryGetProperty("field", out JsonElement field))
        {
            return;
        }

        bool valid = field.ValueKind == JsonValueKind.String
                     && field.GetString() is { } name
                     && (string.Equals(name, "reasoning_content", StringComparison.Ordinal)
                         || string.Equals(name, "reasoning_details", StringComparison.Ordinal));

        if (!valid)
        {
            findings.Add(new SchemaDriftFinding(
                SchemaDriftKind.UnmappedKey,
                Member(path, "field"),
                "field",
                "unsupported interleaved field value; expected \"reasoning_content\" or \"reasoning_details\""));
        }
    }

    /// <summary>
    /// Strict cost extension-data validation. <see cref="AIModelCostInfo"/> carries
    /// <c>[JsonExtensionData]</c>, which captures unknown members even when the strict
    /// context sets <see cref="JsonUnmappedMemberHandling.Disallow"/> - so strict
    /// deserialization alone accepts <c>cost.mystery_key</c> and unchecked
    /// <c>cost.context_over_*.input</c> values. This validator rejects unknown keys and
    /// recursively strict-deserializes each non-null <c>context_over_*</c> value so valid
    /// overrides remain supported.
    /// </summary>
    public static IReadOnlyList<SchemaDriftFinding> ValidateCostTree(JsonElement costElement, string path)
    {
        List<SchemaDriftFinding> findings = [];
        ValidateCostTreeRecursive(costElement, path, findings);
        return findings;
    }

    /// <summary>
    /// Validates every cost object reachable from one raw model object: its base
    /// <c>cost</c> and each <c>experimental.modes.*.cost</c>.
    /// </summary>
    public static IReadOnlyList<SchemaDriftFinding> ValidateModelCosts(JsonElement rawModel, string path)
    {
        List<SchemaDriftFinding> findings = [];
        if (rawModel.ValueKind != JsonValueKind.Object)
        {
            return findings;
        }

        if (rawModel.TryGetProperty("cost", out JsonElement cost)
            && cost.ValueKind == JsonValueKind.Object)
        {
            ValidateCostTreeRecursive(cost, Member(path, "cost"), findings);
        }

        if (rawModel.TryGetProperty("experimental", out JsonElement experimental)
            && experimental.ValueKind == JsonValueKind.Object
            && experimental.TryGetProperty("modes", out JsonElement modes)
            && modes.ValueKind == JsonValueKind.Object)
        {
            foreach (JsonProperty mode in modes.EnumerateObject())
            {
                if (mode.Value.ValueKind == JsonValueKind.Object
                    && mode.Value.TryGetProperty("cost", out JsonElement modeCost)
                    && modeCost.ValueKind == JsonValueKind.Object)
                {
                    string modePath = Member(Member(Member(path, "experimental"), "modes"), mode.Name);
                    ValidateCostTreeRecursive(modeCost, Member(modePath, "cost"), findings);
                }
            }
        }

        return findings;
    }

    private static void ValidateCostTreeRecursive(
        JsonElement costElement,
        string path,
        List<SchemaDriftFinding> findings)
    {
        if (costElement.ValueKind != JsonValueKind.Object)
        {
            return;
        }

        IReadOnlySet<string> expectedKeys = ExpectedKeys(typeof(AIModelCostInfo));
        foreach (JsonProperty member in costElement.EnumerateObject())
        {
            if (expectedKeys.Contains(member.Name))
            {
                continue;
            }

            if (member.Name.StartsWith("context_over_", StringComparison.Ordinal))
            {
                if (member.Value.ValueKind is JsonValueKind.Null or JsonValueKind.Undefined)
                {
                    continue;
                }

                if (member.Value.ValueKind != JsonValueKind.Object)
                {
                    findings.Add(new SchemaDriftFinding(
                        SchemaDriftKind.UnmappedKey,
                        Member(path, member.Name),
                        member.Name,
                        $"unsupported context_over_* override value of kind {member.Value.ValueKind}; expected a cost object or null"));
                    continue;
                }

                try
                {
                    JsonSerializer.Deserialize(
                        member.Value.GetRawText(),
                        SchemaWalkJsonContext.Default.AIModelCostInfo);
                }
                catch (JsonException exception)
                {
                    findings.Add(new SchemaDriftFinding(
                        SchemaDriftKind.UnmappedKey,
                        Member(path, member.Name),
                        member.Name,
                        $"context_over_* override failed strict deserialization: {exception.Message}"));
                    continue;
                }

                ValidateCostTreeRecursive(member.Value, Member(path, member.Name), findings);
                continue;
            }

            findings.Add(new SchemaDriftFinding(
                SchemaDriftKind.UnmappedKey,
                Member(path, member.Name),
                member.Name,
                "absorbed by the type's [JsonExtensionData] property instead of a mapped property"));
        }
    }

    private static IReadOnlyDictionary<string, PropertyInfo> PropertiesByWireKey(Type type) =>
        s_propertiesByWireKey.GetOrAdd(type, static candidate =>
        {
            Dictionary<string, PropertyInfo> map = new(StringComparer.Ordinal);
            foreach (PropertyInfo property in candidate.GetProperties(BindingFlags.Public | BindingFlags.Instance))
            {
                if (property.GetCustomAttribute<JsonPropertyNameAttribute>() is { Name: { } name })
                {
                    map[name] = property;
                }
            }

            return map;
        });

    private static bool HasExtensionData(Type type) => s_hasExtensionData.GetOrAdd(type, static candidate =>
        candidate.GetProperties(BindingFlags.Public | BindingFlags.Instance)
            .Any(property => property.GetCustomAttribute<JsonExtensionDataAttribute>() is not null));

    private static Type? EnumerableElementType(Type type)
    {
        if (type.IsArray)
        {
            return type.GetElementType();
        }

        if (type == typeof(string) || type == typeof(JsonElement))
        {
            return null;
        }

        return typeof(IEnumerable).IsAssignableFrom(type) && type.IsGenericType
            ? type.GetGenericArguments()[0]
            : null;
    }

    private static string Member(string path, string name)
    {
        if (IsSimpleName(name))
        {
            return path + "." + name;
        }

        string escaped = name
            .Replace("\\", "\\\\", StringComparison.Ordinal)
            .Replace("'", "\\'", StringComparison.Ordinal);
        return path + "['" + escaped + "']";
    }

    private static bool IsSimpleName(string name)
    {
        if (name.Length == 0 || (!char.IsLetter(name[0]) && name[0] != '_'))
        {
            return false;
        }

        foreach (char character in name)
        {
            if (!char.IsLetterOrDigit(character) && character != '_')
            {
                return false;
            }
        }

        return true;
    }

    private sealed record WalkShape(IReadOnlySet<string>? WireKeys, string? DynamicKeyPrefix, Type? DynamicValueType = null);
}
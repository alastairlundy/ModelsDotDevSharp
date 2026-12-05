namespace ModelsDotDevSharp.Tests;

/// <summary>
/// One drift finding. <see cref="Path"/> is the full JSON path of the offending (or missing)
/// member, so it already ends with <see cref="Key"/>; <see cref="Detail"/> carries extra
/// context when the key is swallowed by extension data rather than being wholly absent.
/// </summary>
public sealed record SchemaDriftFinding(SchemaDriftKind Kind, string Path, string Key, string? Detail = null, Type? DeclaringType = null)
{
    public override string ToString() =>
        Detail is null ? $"{Kind} at {Path}" : $"{Kind} at {Path} ({Detail})";
}
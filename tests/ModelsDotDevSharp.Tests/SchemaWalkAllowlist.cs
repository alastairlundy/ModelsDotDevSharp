namespace ModelsDotDevSharp.Tests;

/// <summary>
/// The allowlist for deliberately unmapped payload keys. It is empty today because stale
/// mappings were deleted rather than allowlisted; the mechanism exists so a future
/// deliberately-skipped key can be silenced without weakening the walk. Every entry added here
/// must carry a written reason, which the record signature and the suite both enforce.
/// </summary>
public static class SchemaWalkAllowlist
{
    public static IReadOnlyList<SchemaWalkAllowlistEntry> Entries { get; } = [];
}
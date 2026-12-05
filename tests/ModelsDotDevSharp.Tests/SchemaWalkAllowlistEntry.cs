namespace ModelsDotDevSharp.Tests;

/// <summary>
/// One deliberately unmapped payload key. <see cref="Reason"/> is mandatory: it is the written
/// justification for why a key the upstream payload sends is intentionally not mapped.
/// </summary>
public sealed record SchemaWalkAllowlistEntry(string Key, string Reason);
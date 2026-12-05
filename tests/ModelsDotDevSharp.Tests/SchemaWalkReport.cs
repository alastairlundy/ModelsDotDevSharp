namespace ModelsDotDevSharp.Tests;

/// <summary>The outcome of one walk: every unmapped key and every stale property found.</summary>
public sealed class SchemaWalkReport
{
    internal SchemaWalkReport(IReadOnlyList<SchemaDriftFinding> findings) => Findings = findings;

    public IReadOnlyList<SchemaDriftFinding> Findings { get; }

    public bool HasDrift => Findings.Count > 0;

    public override string ToString() => Findings.Count == 0
        ? "No drift detected."
        : string.Join(Environment.NewLine, Findings.Select(finding => finding.ToString()));
}
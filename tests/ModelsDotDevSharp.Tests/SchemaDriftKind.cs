namespace ModelsDotDevSharp.Tests;

/// <summary>The two directions payload drift can take.</summary>
public enum SchemaDriftKind
{
    /// <summary>A payload JSON key that no mapped property binds.</summary>
    UnmappedKey,

    /// <summary>A mapped property whose expected JSON key is absent from the payload.</summary>
    StaleProperty,
}
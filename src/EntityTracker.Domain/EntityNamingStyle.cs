namespace EntityTracker.Domain;

/// <summary>
/// How a <see cref="Schema"/> spells the names of entities it gains. <see cref="AsWritten"/> keeps a name as
/// it was typed or imported; the others rewrite its words in one convention. Existing names never change.
/// </summary>
public enum EntityNamingStyle
{
    AsWritten,
    PascalCase,
    CamelCase,
    SnakeCase,
    ScreamingSnakeCase,
    KebabCase
}

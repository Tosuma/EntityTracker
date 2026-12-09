namespace EntityTracker.Application;

public readonly record struct EntityNameTextPart(string Text, bool IsEntityName)
{
    public static implicit operator EntityNameTextPart(string text) => new(text, false);
}

/// <summary>Prose with exact entity names identified separately for presentation.</summary>
public sealed class EntityNameText(params EntityNameTextPart[] parts)
{
    public IReadOnlyList<EntityNameTextPart> Parts { get; } = Array.AsReadOnly(parts.ToArray());
    public string PlainText { get; } = string.Concat(parts.Select(part => part.Text));

    public static EntityNameTextPart Name(string text) => new(text, true);

    public static IEnumerable<EntityNameTextPart> JoinNames(IEnumerable<string> names, string separator)
    {
        string prefix = string.Empty;
        foreach (string name in names)
        {
            if (prefix.Length > 0) yield return prefix;
            yield return Name(name);
            prefix = separator;
        }
    }

    public static implicit operator EntityNameText(string text) => new(text);
}

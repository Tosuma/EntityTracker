using EntityTracker.Application.Dependencies;
using EntityTracker.Domain;

namespace EntityTracker.Application.Schemas;

/// <summary>Spells a name in an <see cref="EntityNamingStyle"/>, splitting it into words as search does.</summary>
public static class EntityNamingStyles
{
    /// <summary>
    /// The name in <paramref name="style"/>. <see cref="EntityNamingStyle.AsWritten"/>, and a name with no
    /// letters or digits, give the name back trimmed.
    /// </summary>
    public static string Apply(string name, EntityNamingStyle style)
    {
        ArgumentNullException.ThrowIfNull(name);
        string trimmed = name.Trim();
        string[] words = EntityNameWords.Words(trimmed);
        if (style == EntityNamingStyle.AsWritten || words.Length == 0) return trimmed;
        return style switch
        {
            EntityNamingStyle.PascalCase => string.Concat(words.Select(Capitalized)),
            EntityNamingStyle.CamelCase => words[0].ToLowerInvariant() +
                                           string.Concat(words.Skip(1).Select(Capitalized)),
            EntityNamingStyle.SnakeCase => string.Join('_', words.Select(static word => word.ToLowerInvariant())),
            EntityNamingStyle.ScreamingSnakeCase =>
                string.Join('_', words.Select(static word => word.ToUpperInvariant())),
            EntityNamingStyle.KebabCase => string.Join('-', words.Select(static word => word.ToLowerInvariant())),
            _ => throw new ArgumentOutOfRangeException(nameof(style))
        };
    }

    /// <summary>The style's name as the app shows it, e.g. "snake_case".</summary>
    public static string DisplayName(EntityNamingStyle style) => style switch
    {
        EntityNamingStyle.AsWritten => "As written",
        EntityNamingStyle.PascalCase => "PascalCase",
        EntityNamingStyle.CamelCase => "camelCase",
        EntityNamingStyle.SnakeCase => "snake_case",
        EntityNamingStyle.ScreamingSnakeCase => "SCREAMING_SNAKE_CASE",
        EntityNamingStyle.KebabCase => "kebab-case",
        _ => throw new ArgumentOutOfRangeException(nameof(style))
    };

    private static string Capitalized(string word) =>
        char.ToUpperInvariant(word[0]) + word[1..].ToLowerInvariant();
}

using EntityTracker.Application.Schemas;
using EntityTracker.Domain;

namespace EntityTracker.Wpf.ViewModels;

/// <summary>A naming style as the schema dialogs offer it: its name and an example of a name in it.</summary>
public sealed record NamingStyleOption(EntityNamingStyle Style)
{
    private const string ExampleName = "Order line";

    /// <summary>Every style, As written first.</summary>
    public static IReadOnlyList<NamingStyleOption> All { get; } =
        Enum.GetValues<EntityNamingStyle>().Select(static style => new NamingStyleOption(style)).ToArray();

    public string Label => EntityNamingStyles.DisplayName(Style);

    public string Example => Style == EntityNamingStyle.AsWritten
        ? "Names are kept as they are typed or imported"
        : "Order line becomes " + EntityNamingStyles.Apply(ExampleName, Style);

    public static NamingStyleOption For(EntityNamingStyle style) => All.First(option => option.Style == style);
}

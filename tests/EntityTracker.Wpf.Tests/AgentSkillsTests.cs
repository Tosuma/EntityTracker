using System.IO;

namespace EntityTracker.Wpf.Tests;

/// <summary>
/// Claude Code reads the skills from .claude/skills and Codex from .agents/skills. The first is a tracked copy
/// of the second (a symlink needs Windows Developer Mode to check out), so the two must stay identical.
/// </summary>
public sealed class AgentSkillsTests
{
    [Fact]
    public void ClaudeSkills_AreAnExactCopyOfTheAgentSkills()
    {
        string root = FindRepositoryRoot(AppContext.BaseDirectory);
        string source = Path.Combine(root, ".agents", "skills");
        string copy = Path.Combine(root, ".claude", "skills");
        Assert.True(Directory.Exists(source), $"{source} is missing.");
        Assert.True(Directory.Exists(copy),
            $"{copy} is missing or isn't a folder. Run scripts/Sync-AgentSkills.ps1 and commit .claude/skills.");

        Dictionary<string, string> expected = Files(source);
        Dictionary<string, string> actual = Files(copy);

        Assert.NotEmpty(expected);
        string[] differences = expected.Keys.Union(actual.Keys, StringComparer.Ordinal)
            .Where(path => !expected.TryGetValue(path, out string? want) ||
                           !actual.TryGetValue(path, out string? have) ||
                           !string.Equals(want, have, StringComparison.Ordinal))
            .Order(StringComparer.Ordinal)
            .ToArray();
        Assert.True(differences.Length == 0,
            ".claude/skills differs from .agents/skills in " + string.Join(", ", differences) +
            ". Edit .agents/skills, then run scripts/Sync-AgentSkills.ps1 and commit both folders.");
    }

    /// <summary>Each file by its path under the folder, with line endings made alike (Git may convert them).</summary>
    private static Dictionary<string, string> Files(string folder) =>
        Directory.EnumerateFiles(folder, "*", SearchOption.AllDirectories)
            .ToDictionary(
                file => Path.GetRelativePath(folder, file).Replace('\\', '/'),
                static file => File.ReadAllText(file).Replace("\r\n", "\n"),
                StringComparer.Ordinal);

    private static string FindRepositoryRoot(string startDirectory)
    {
        for (DirectoryInfo? current = new(startDirectory); current is not null; current = current.Parent)
            if (File.Exists(Path.Combine(current.FullName, "EntityTracker.slnx")))
                return current.FullName;
        throw new DirectoryNotFoundException("The repository root wasn't found.");
    }
}

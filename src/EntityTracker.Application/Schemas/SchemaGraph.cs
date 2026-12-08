namespace EntityTracker.Application.Schemas;

/// <summary>Finds a loop in a set of dependencies, each from a dependent to what it depends on.</summary>
internal static class SchemaGraph
{
    /// <summary>
    /// A loop as the nodes along it, first node repeated at the end (A, B, A), or null when there is none.
    /// </summary>
    public static IReadOnlyList<T>? FindCycle<T>(IEnumerable<(T Dependent, T Dependency)> edges)
        where T : notnull
    {
        ILookup<T, T> next = edges.ToLookup(static edge => edge.Dependent, static edge => edge.Dependency);
        Dictionary<T, int> state = [];
        List<T> path = [];
        foreach (T start in next.Select(static group => group.Key))
        {
            IReadOnlyList<T>? cycle = Visit(start);
            if (cycle is not null) return cycle;
        }

        return null;

        IReadOnlyList<T>? Visit(T node)
        {
            if (state.TryGetValue(node, out int seen))
            {
                if (seen == 2) return null;
                int from = path.IndexOf(node);
                return [.. path.Skip(from), node];
            }

            state[node] = 1;
            path.Add(node);
            foreach (T target in next[node])
            {
                IReadOnlyList<T>? cycle = Visit(target);
                if (cycle is not null) return cycle;
            }

            path.RemoveAt(path.Count - 1);
            state[node] = 2;
            return null;
        }
    }
}

namespace EntityTracker.Application.Dependencies;

/// <summary>
/// Recognises the same entity name in different spellings: <c>customer_order</c>, <c>CustomerOrder</c>,
/// <c>customerOrder</c> and <c>Customer Order</c> have the same <see cref="LooseKey"/>. Unlike
/// <see cref="EntityNameWords.MatchPriority"/>, which ranks search results, this is equality.
/// </summary>
public static class EntityNameMatching
{
    /// <summary>The name's words run together in upper case; a name with no words is its trimmed upper case.</summary>
    public static string LooseKey(string name)
    {
        ArgumentNullException.ThrowIfNull(name);
        string[] words = EntityNameWords.Words(name);
        return (words.Length == 0 ? name.Trim() : string.Concat(words)).ToUpperInvariant();
    }

    public static bool SameEntity(string left, string right) => LooseKey(left) == LooseKey(right);
}

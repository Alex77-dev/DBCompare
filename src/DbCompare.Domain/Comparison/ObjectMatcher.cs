namespace DbCompare.Domain.Comparison;

/// <summary>Pairs up objects from Source and Target.</summary>
public static class ObjectMatcher
{
    /// <summary>
    /// Matches by name first. Objects left over on both sides are then matched by <paramref name="structuralKey"/>
    /// when one is given, which lets a system-named constraint in Source pair with its differently named twin in Target.
    /// Returns Source order first, then Target-only objects in Target order.
    /// </summary>
    public static List<(T? Source, T? Target)> Match<T>(
        IEnumerable<T> source,
        IEnumerable<T> target,
        Func<T, string> name,
        IEqualityComparer<string> nameComparer,
        Func<T, string?>? structuralKey = null)
        where T : class
    {
        var sourceList = source.ToList();
        var remainingTargets = target.ToList();
        var pairs = new List<(T? Source, T? Target)>();
        var unmatchedSourceIndexes = new List<int>();

        foreach (var s in sourceList)
        {
            var t = remainingTargets.FirstOrDefault(x => nameComparer.Equals(name(x), name(s)));
            if (t is not null)
            {
                remainingTargets.Remove(t);
                pairs.Add((s, t));
            }
            else
            {
                unmatchedSourceIndexes.Add(pairs.Count);
                pairs.Add((s, null));
            }
        }

        if (structuralKey is not null)
        {
            foreach (var index in unmatchedSourceIndexes)
            {
                var s = pairs[index].Source!;
                var key = structuralKey(s);
                if (key is null) continue;
                var t = remainingTargets.FirstOrDefault(x => structuralKey(x) == key);
                if (t is null) continue;
                remainingTargets.Remove(t);
                pairs[index] = (s, t);
            }
        }

        pairs.AddRange(remainingTargets.Select(t => ((T?)null, (T?)t)));
        return pairs;
    }
}

namespace Broken.Core;

public static class NameLookup
{
    public static string? Find(IReadOnlyDictionary<int, string> names, int id) =>
        names.TryGetValue(id, out var name) ? name : null;

    public static int Length(IReadOnlyDictionary<int, string> names, int id)
    {
        var name = Find(names, id);
        return name.Length;
    }
}

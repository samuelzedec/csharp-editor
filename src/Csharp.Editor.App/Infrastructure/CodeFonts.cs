namespace Csharp.Editor.App.Infrastructure;

/// <summary>
/// A JetBrains Mono vem embutida (coleção <c>fonts:JetBrainsMono</c>). Nas configurações o usuário
/// escreve só o nome ("JetBrains Mono, Menlo, …"); aqui o nome vira a referência da fonte embutida,
/// para funcionar mesmo sem a fonte instalada no sistema.
/// </summary>
internal static class CodeFonts
{
    public const string Name = "JetBrains Mono";

    public static readonly Uri CollectionKey = new("fonts:JetBrainsMono", UriKind.Absolute);

    public static string Embedded => $"{CollectionKey}#{Name}";

    /// <summary>Troca "JetBrains Mono" da lista pela fonte embutida; as demais ficam como estão.</summary>
    public static string Resolve(string families) =>
        string.Join(", ", families.Split(',', StringSplitOptions.TrimEntries | StringSplitOptions.RemoveEmptyEntries)
            .Select(family => string.Equals(family, Name, StringComparison.OrdinalIgnoreCase) ? Embedded : family));
}
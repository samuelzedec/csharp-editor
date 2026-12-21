namespace Csharp.Editor.App.Features.Markdown;

/// <summary>Para onde um link do Markdown leva.</summary>
internal abstract record LinkTarget
{
    /// <summary><c>http(s)</c> ou <c>mailto</c>: navegador/cliente padrão.</summary>
    public sealed record External(Uri Uri) : LinkTarget;

    /// <summary>Arquivo do disco (relativo ao <c>.md</c>), aberto no editor; âncora opcional de título.</summary>
    public sealed record File(string Path, string? Anchor) : LinkTarget;

    /// <summary>Título no próprio documento (<c>#âncora</c>).</summary>
    public sealed record Heading(string Anchor) : LinkTarget;
}

internal static class MarkdownLinks
{
    public static LinkTarget? Resolve(string? href, string documentPath)
    {
        if (string.IsNullOrWhiteSpace(href))
            return null;

        href = href.Trim();
        if (href.StartsWith('#'))
            return href.Length > 1 ? new LinkTarget.Heading(Uri.UnescapeDataString(href[1..])) : null;

        if (Uri.TryCreate(href, UriKind.Absolute, out var absolute) && absolute.Scheme is "http" or "https" or "mailto")
            return new LinkTarget.External(absolute);

        if (Uri.TryCreate(href, UriKind.Absolute, out var other) && !other.IsFile)
            return null;

        var hash = href.IndexOf('#');
        var path = Uri.UnescapeDataString(hash >= 0 ? href[..hash] : href);
        var anchor = hash >= 0 && hash < href.Length - 1 ? Uri.UnescapeDataString(href[(hash + 1)..]) : null;
        var directory = System.IO.Path.GetDirectoryName(documentPath) ?? string.Empty;
        return new LinkTarget.File(System.IO.Path.GetFullPath(System.IO.Path.Combine(directory, path)), anchor);
    }
}
using Csharp.Editor.Core.Common;

namespace Csharp.Editor.Core.Text;

/// <summary>
/// Identificador de documento no formato URI (ex.: <c>file:///caminho/Program.cs</c>), normalizado
/// para que o mesmo arquivo sempre gere o mesmo valor.
/// </summary>
public sealed record DocumentUri
{
    public string Value { get; }

    private DocumentUri(string value) => Value = value;

    public bool IsFile => Value.StartsWith("file:", StringComparison.OrdinalIgnoreCase);

    public static DocumentUri FromFilePath(string path)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(path);
        return new DocumentUri(new Uri(Path.GetFullPath(path)).AbsoluteUri);
    }

    public static Result<DocumentUri> Parse(string value)
    {
        if (!Uri.TryCreate(value, UriKind.Absolute, out var uri))
            return Error.Validation($"'{value}' não é um URI absoluto.", DocumentUriCodes.Invalid);

        return new DocumentUri(uri.IsFile ? new Uri(uri.LocalPath).AbsoluteUri : uri.AbsoluteUri);
    }

    public Result<string> ToFilePath()
    {
        if (!IsFile)
            return Error.Validation($"'{Value}' não aponta para um arquivo local.", DocumentUriCodes.NotFile);

        return new Uri(Value).LocalPath;
    }

    public override string ToString() => Value;
}

public static class DocumentUriCodes
{
    public const string Invalid = "document_uri_invalid";
    public const string NotFile = "document_uri_not_file";
}

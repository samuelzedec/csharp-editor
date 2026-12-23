using System.Xml;
using System.Xml.Linq;

using Csharp.Editor.Core.Common;

namespace Csharp.Editor.App.Features.Commands.Import;

/// <summary>XML de fora lido sem DTD (nada de entidades externas).</summary>
internal static class XmlFiles
{
    private static readonly XmlReaderSettings Settings = new() { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };

    public static Result<XDocument> Parse(string text, string name)
    {
        try
        {
            using var reader = XmlReader.Create(new StringReader(text), Settings);
            return XDocument.Load(reader);
        }
        catch (XmlException exception)
        {
            return Error.Validation($"{name} não é um XML válido: {exception.Message}", "keymap_import_invalid");
        }
    }
}
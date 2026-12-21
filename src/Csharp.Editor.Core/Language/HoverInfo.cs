using Csharp.Editor.Core.Text;

namespace Csharp.Editor.Core.Language;

public sealed record HoverInfo(string Text, TextRange? Range = null);

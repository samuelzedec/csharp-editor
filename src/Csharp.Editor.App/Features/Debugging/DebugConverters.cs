using Avalonia.Data.Converters;

namespace Csharp.Editor.App.Features.Debugging;

internal static class DebugConverters
{
    /// <summary>Quadros sem código (runtime, bibliotecas) ficam apagados na pilha.</summary>
    public static readonly IValueConverter SourceOpacity = new FuncValueConverter<bool, double>(hasSource => hasSource ? 1 : 0.5);
}
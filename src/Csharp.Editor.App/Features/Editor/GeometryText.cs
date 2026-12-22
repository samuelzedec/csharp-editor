using System.Globalization;

using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Csharp.Editor.App.Features.Editor;

/// <summary>Texto de caminho SVG em <see cref="Geometry"/>, para ícones definidos pelo view model.</summary>
internal sealed class GeometryText : IValueConverter
{
    public static GeometryText Instance { get; } = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is string data ? Geometry.Parse(data) : null;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
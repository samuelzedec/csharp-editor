using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Media;

namespace Csharp.Editor.App.Features.Explorer;

/// <summary>Converte o id do ícone (<see cref="FileIcons"/>) no <see cref="IImage"/> do recurso <c>FileIcon.{id}</c>.</summary>
internal sealed class FileIconConverter : IValueConverter
{
    public static readonly FileIconConverter Instance = new();

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        if (value is not string id || Application.Current is not { } application)
            return null;

        return application.TryGetResource($"FileIcon.{id}", application.ActualThemeVariant, out var icon)
            ? icon as IImage
            : application.TryGetResource($"FileIcon.{FileIcons.Default}", application.ActualThemeVariant, out var fallback) ? fallback as IImage : null;
    }

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

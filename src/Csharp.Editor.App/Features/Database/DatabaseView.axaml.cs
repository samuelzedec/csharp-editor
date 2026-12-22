using System.Globalization;

using Avalonia.Controls;
using Avalonia.Data.Converters;
using Avalonia.Input;
using Avalonia.Interactivity;

namespace Csharp.Editor.App.Features.Database;

internal sealed partial class DatabaseView : UserControl
{
    public DatabaseView()
    {
        InitializeComponent();
        Tree.Tapped += OnTapped;
        Tree.DoubleTapped += OnDoubleTapped;
    }

    /// <summary>Clique no triângulo abre e fecha; no resto, só seleciona.</summary>
    private async void OnTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is DatabaseViewModel viewModel && e.Source is TextBlock { Classes: var classes, DataContext: DatabaseNode node } && classes.Contains("TreeGlyph"))
            await viewModel.ToggleAsync(node, CancellationToken.None);
    }

    private async void OnDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is DatabaseViewModel viewModel && e.Source is Control { DataContext: DatabaseNode node })
            await viewModel.ActivateAsync(node, CancellationToken.None);
    }

    private void OnDismissNotice(object? sender, RoutedEventArgs e) => (DataContext as DatabaseViewModel)?.DismissNotice();
}

/// <summary>Compara o texto com uma constante, para ligar classes de estilo (cor da conexão) sem reflection.</summary>
internal sealed class EqualsText(string expected) : IValueConverter
{
    public static EqualsText Green { get; } = new("Green");

    public static EqualsText Yellow { get; } = new("Yellow");

    public static EqualsText Red { get; } = new("Red");

    public static EqualsText Blue { get; } = new("Blue");

    public object? Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value is string text && text == expected;

    public object? ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
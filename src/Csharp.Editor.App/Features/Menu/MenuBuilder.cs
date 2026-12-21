using System.Windows.Input;

using Avalonia.Controls;
using Avalonia.Input;

using Csharp.Editor.App.Features.Commands;
using Csharp.Editor.App.Features.Welcome;

namespace Csharp.Editor.App.Features.Menu;

/// <summary>
/// Gera a barra de menus a partir de <see cref="MainMenu"/>: <see cref="NativeMenu"/> no macOS e
/// <see cref="MenuItem"/> na barra de título nos demais. Mostra o atalho efetivo do keymap; o atalho
/// em si continua sendo tratado só pelo <see cref="KeyboardRouter"/> (ADR-0009).
/// </summary>
internal sealed class MenuBuilder(CommandRegistry commands, KeymapProvider keymaps, WelcomeViewModel welcome)
{
    private const int MaxRecents = 10;

    public IReadOnlyList<NativeMenuItemBase> BuildNative(IReadOnlyList<MenuNode> nodes) =>
        [.. nodes.SelectMany(NativeItems)];

    public IReadOnlyList<Control> BuildMenuItems(IReadOnlyList<MenuNode> nodes) =>
        [.. nodes.SelectMany(MenuItems)];

    private IEnumerable<NativeMenuItemBase> NativeItems(MenuNode node)
    {
        switch (node)
        {
            case MenuSeparator:
                yield return new NativeMenuItemSeparator();
                break;
            case MenuCommand item when commands.IsRegistered(item.CommandId):
                yield return new NativeMenuItem(Title(item.CommandId))
                {
                    Command = commands.Command(item.CommandId),
                    Gesture = Gesture(item.CommandId),
                };
                break;
            case MenuRecents:
                foreach (var recent in Recents())
                    yield return new NativeMenuItem(recent.Name) { Command = OpenRecent, CommandParameter = recent.Path, ToolTip = recent.Path };
                break;
            case MenuGroup group:
                var menu = new NativeMenu();
                menu.Opening += (_, _) => commands.RefreshAvailability();
                foreach (var child in group.Items.SelectMany(NativeItems))
                    menu.Items.Add(child);
                yield return new NativeMenuItem(group.Title) { Menu = menu, IsEnabled = menu.Items.Count > 0 };
                break;
        }
    }

    private IEnumerable<Control> MenuItems(MenuNode node)
    {
        switch (node)
        {
            case MenuSeparator:
                yield return new Separator();
                break;
            case MenuCommand item when commands.IsRegistered(item.CommandId):
                yield return new MenuItem
                {
                    Header = Title(item.CommandId),
                    Command = commands.Command(item.CommandId),
                    InputGesture = Gesture(item.CommandId),
                };
                break;
            case MenuRecents:
                foreach (var recent in Recents())
                {
                    var item = new MenuItem { Header = recent.Name, Command = OpenRecent, CommandParameter = recent.Path };
                    ToolTip.SetTip(item, recent.Path);
                    yield return item;
                }

                break;
            case MenuGroup group:
                var menu = new MenuItem { Header = group.Title };
                menu.SubmenuOpened += (_, _) => commands.RefreshAvailability();
                foreach (var child in group.Items.SelectMany(MenuItems))
                    menu.Items.Add(child);
                menu.IsEnabled = menu.Items.Count > 0;
                yield return menu;
                break;
        }
    }

    private ICommand OpenRecent => commands.Command(CommandIds.SolutionOpenRecent);

    private IEnumerable<RecentSolution> Recents() => welcome.Recents.Take(MaxRecents);

    private string Title(string commandId) => commands.TitleOf(commandId) ?? commandId;

    /// <summary>
    /// Atalho de uma tecla só; acordes (<c>Mod+K Mod+S</c>) não cabem no menu e ficam sem. Exceção
    /// registrada ao ADR-0009: no macOS o menu nativo usa o gesto como key equivalent quando o
    /// <see cref="KeyboardRouter"/> não consome a tecla, executando o mesmo comando pelo registro.
    /// </summary>
    private KeyGesture? Gesture(string commandId) =>
        keymaps.Current?.GestureFor(commandId) is [var stroke] ? new KeyGesture(stroke.Key, stroke.Modifiers) : null;
}
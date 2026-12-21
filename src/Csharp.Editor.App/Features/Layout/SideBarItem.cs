using System.Windows.Input;

using CommunityToolkit.Mvvm.ComponentModel;

namespace Csharp.Editor.App.Features.Layout;

/// <summary>Botão da barra lateral de janelas de ferramenta: ícone, comando e tooltip com o atalho.</summary>
internal sealed partial class SideBarItem(string commandId, string icon, ICommand command, string toolTip) : ObservableObject
{
    public string CommandId { get; } = commandId;
    public string Icon { get; } = icon;
    public ICommand Command { get; } = command;
    public string ToolTip { get; } = toolTip;

    /// <summary>Painel correspondente aberto (botão destacado).</summary>
    [ObservableProperty]
    public partial bool IsActive { get; set; }
}
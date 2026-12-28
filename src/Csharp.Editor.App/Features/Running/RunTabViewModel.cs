using CommunityToolkit.Mvvm.ComponentModel;

using Csharp.Editor.App.Features.Terminal;
using Csharp.Editor.Core.Running;

namespace Csharp.Editor.App.Features.Running;

/// <summary>
/// Uma aba do painel Executar: uma configuração e o processo dela num PTY. Executar de novo a mesma
/// configuração reaproveita a aba, como o Run do Rider.
/// </summary>
internal sealed partial class RunTabViewModel(RunConfiguration configuration, TerminalInstanceViewModel terminal) : ObservableObject
{
    [ObservableProperty]
    public partial RunConfiguration Configuration { get; set; } = configuration;

    public TerminalInstanceViewModel Terminal { get; } = terminal;

    public string Title => Configuration.DisplayName;

    [ObservableProperty]
    public partial bool IsActive { get; set; }

    /// <summary>O processo está rodando (do pedido de abrir até a saída).</summary>
    [ObservableProperty]
    public partial bool IsRunning { get; set; }

    /// <summary>Botões do chip na barra de abas (selecionar e fechar esta aba).</summary>
    public System.Windows.Input.ICommand? Select { get; init; }

    public System.Windows.Input.ICommand? Close { get; init; }

    partial void OnConfigurationChanged(RunConfiguration value) => OnPropertyChanged(nameof(Title));
}
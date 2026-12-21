using System.Globalization;

namespace Csharp.Editor.App.Features.Welcome;

/// <summary>Linha da lista de recentes. <see cref="Exists"/> é calculado fora da UI thread ao carregar.</summary>
internal sealed class RecentItemViewModel(RecentSolution recent, bool exists)
{
    private static readonly CultureInfo PtBr = CultureInfo.GetCultureInfo("pt-BR");

    public string Path => recent.Path;
    public string Name => recent.Name;
    public bool Exists => exists;
    public double Opacity => exists ? 1 : 0.45;
    public string DisplayPath => Exists ? recent.Path : $"{recent.Path} (não encontrado)";
    public string LastOpenedText => recent.LastOpened.ToLocalTime().ToString("dd/MM/yyyy HH:mm", PtBr);

    /// <summary>Pasta onde o terminal abre para este item.</summary>
    public string Directory => System.IO.Directory.Exists(recent.Path) ? recent.Path : System.IO.Path.GetDirectoryName(recent.Path) ?? recent.Path;
}
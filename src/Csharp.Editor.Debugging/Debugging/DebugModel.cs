using System.Globalization;
using System.Text.RegularExpressions;

namespace Csharp.Editor.Debugging.Debugging;

/// <summary>
/// Programa a depurar: a dll do projeto, com argumentos, ambiente e pasta como o <c>dotnet run</c> usaria.
/// Com <see cref="Command"/>, o terminal roda esse comando no lugar do que o debugger pede (o processo de
/// teste, que não é só <c>dotnet programa.dll</c>); o ambiente do debugger vai junto.
/// </summary>
public sealed record DebugLaunch(
    string Program,
    IReadOnlyList<string> Arguments,
    string WorkingDirectory,
    IReadOnlyDictionary<string, string> Environment,
    IReadOnlyList<string>? Command = null);

/// <summary>Breakpoint pedido numa linha (base 1), com condição opcional.</summary>
public sealed record BreakpointRequest(int Line, string? Condition = null);

/// <summary>Breakpoint como o debugger o aceitou: a linha pode mudar para a próxima com código.</summary>
public sealed record BreakpointState(int Line, bool Verified, string? Message);

public enum DebugStopReason
{
    Other,
    Breakpoint,
    Step,
    Exception,
    Pause,
    Entry,
}

/// <summary>O programa parou: por quê e em qual thread.</summary>
public sealed record DebugStop(DebugStopReason Reason, int? ThreadId, string? Description, string? Text, bool AllThreadsStopped);

public sealed record DebugThread(int Id, string Name);

/// <summary>Quadro da pilha; sem arquivo quando é código externo. Linha e coluna em base 1.</summary>
public sealed record DebugFrame(int Id, string Name, string? Path, int Line, int Column);

public sealed record DebugScope(string Name, int VariablesReference, bool Expensive);

/// <summary>Variável; <see cref="VariablesReference"/> maior que zero quando há filhos, pedidos sob demanda.</summary>
public sealed record DebugVariable(string Name, string Value, string? Type, int VariablesReference)
{
    public bool HasChildren => VariablesReference > 0;
}

public sealed record DebugEvaluation(string Result, string? Type, int VariablesReference);

/// <summary>Exceção onde o programa parou: tipo, mensagem e pilha como o debugger as deu.</summary>
public sealed partial record DebugException(string Id, string? Description, string? TypeName, string? Message, string? StackTrace)
{
    /// <summary>
    /// Onde a exceção foi lançada: o primeiro quadro da pilha com arquivo. Num <c>async Main</c> o debugger
    /// para no <c>Main</c> gerado, que relança a exceção, e a pilha da parada não tem código do usuário.
    /// </summary>
    public SourceLocation? ThrowSite =>
        StackTrace?.Split('\n')
            .Select(line => FrameWithSource().Match(line))
            .Where(match => match.Success)
            .Select(match => new SourceLocation(match.Groups["path"].Value, int.Parse(match.Groups["line"].Value, CultureInfo.InvariantCulture)))
            .FirstOrDefault();

    // "   at Tipo.Metodo() in /caminho/Arquivo.cs:line 19"; a palavra "line" segue a cultura do programa.
    [GeneratedRegex(@"^\s*\S+\s.+?\s\S+\s(?<path>(?:/|[A-Za-z]:[\\/]).+?):\p{L}+\s(?<line>\d+)\s*$")]
    private static partial Regex FrameWithSource();
}

/// <summary>Arquivo e linha (base 1).</summary>
public sealed record SourceLocation(string Path, int Line);

/// <summary>Texto do programa ou do debugger. <see cref="Category"/>: <c>stdout</c>, <c>stderr</c>, <c>console</c>…</summary>
public sealed record DebugOutput(string Category, string Text);
/// <summary>
/// O debugger pede para abrir o programa num terminal da IDE (<c>runInTerminal</c>): o primeiro argumento é o
/// programa. Quem abre devolve o pid, que o debugger usa para anexar.
/// </summary>
public sealed record ProgramTerminalRequest(string Title, string WorkingDirectory, IReadOnlyList<string> Arguments, IReadOnlyDictionary<string, string> Environment);
using Csharp.Editor.App.Features.Debugging;
using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.Debugging.Debugging;
using Csharp.Editor.Protocol.Lsp.Documents;

namespace Csharp.Editor.UnitTests.App.Features.Debugging;

public sealed class BreakpointsViewModelTests : IDisposable
{
    private const string Solution = "/s/Sample.slnx";

    private readonly string _directory = Directory.CreateTempSubdirectory("breakpoints-").FullName;
    private readonly InMemoryBreakpointStore _store = new();
    private readonly EditorWorkspaceViewModel _editor = new(new DocumentSyncFeature());
    private readonly BreakpointsViewModel _breakpoints;
    private readonly string _file;

    public BreakpointsViewModelTests()
    {
        _breakpoints = new BreakpointsViewModel(_store, _editor, TimeSpan.Zero);
        _file = Path.Combine(_directory, "Program.cs");
        File.WriteAllText(_file, "linha 1\nlinha 2\nlinha 3\nlinha 4\n");
    }

    public void Dispose() => Directory.Delete(_directory, recursive: true);

    [Fact(DisplayName = "Deve criar o breakpoint na linha, avisar o arquivo e gravar na solução aberta")]
    [Trait("Category", "Success")]
    public async Task Toggle_EmptyLine_ShouldAddNotifyAndSave()
    {
        // Arrange
        await _breakpoints.LoadAsync(Solution);
        var changed = new List<string>();
        _breakpoints.FileChanged += changed.Add;

        // Act
        _breakpoints.Toggle(_file, 2);
        await _breakpoints.Saving;

        // Assert
        _breakpoints.All.ShouldHaveSingleItem().Line.ShouldBe(2);
        changed.ShouldBe([_file]);
        _store.Saved.Of(Solution).ShouldBe([new SavedBreakpoint(_file, 2, null, true)]);
    }

    [Fact(DisplayName = "Deve tirar o breakpoint ao alternar de novo a mesma linha")]
    [Trait("Category", "Success")]
    public async Task Toggle_ExistingLine_ShouldRemove()
    {
        // Arrange
        await _breakpoints.LoadAsync(Solution);
        _breakpoints.Toggle(_file, 2);

        // Act
        _breakpoints.Toggle(_file, 2);
        await _breakpoints.Saving;

        // Assert
        _breakpoints.All.ShouldBeEmpty();
        _store.Saved.Of(Solution).ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve reabrir os breakpoints salvos da solução, com condição e habilitado")]
    [Trait("Category", "Success")]
    public async Task LoadAsync_SavedSolution_ShouldRestore()
    {
        // Arrange
        await _store.SaveAsync(SavedBreakpoints.Empty.With(Solution, [new SavedBreakpoint(_file, 3, "x > 1", false)]), CancellationToken.None);

        // Act
        await _breakpoints.LoadAsync(Solution);

        // Assert
        var breakpoint = _breakpoints.All.ShouldHaveSingleItem();
        breakpoint.Line.ShouldBe(3);
        breakpoint.Condition.ShouldBe("x > 1");
        breakpoint.IsEnabled.ShouldBeFalse();
    }

    [Fact(DisplayName = "Deve mandar ao debugger só os breakpoints habilitados, com a condição")]
    [Trait("Category", "Success")]
    public async Task Requests_WithDisabled_ShouldSendOnlyEnabled()
    {
        // Arrange
        await _breakpoints.LoadAsync(Solution);
        _breakpoints.Toggle(_file, 1);
        _breakpoints.Toggle(_file, 3);
        _breakpoints.At(_file, 1)!.IsEnabled = false;
        _breakpoints.At(_file, 3)!.Condition = "  value == 2 ";

        // Act
        var requests = _breakpoints.Requests();

        // Assert
        requests[_file].ShouldBe([new BreakpointRequest(3, "value == 2")]);
    }

    [Fact(DisplayName = "Deve acompanhar a linha do breakpoint quando o texto acima muda na aba aberta")]
    [Trait("Category", "Success")]
    public async Task DocumentChanged_InsertAbove_ShouldMoveLine()
    {
        // Arrange
        await _breakpoints.LoadAsync(Solution);
        var tab = (await _editor.OpenAsync(_file)).ShouldNotBeNull();
        _breakpoints.Toggle(_file, 3);

        // Act
        tab.Document.Insert(0, "nova\n");

        // Assert
        _breakpoints.All.ShouldHaveSingleItem().Line.ShouldBe(4);
    }

    [Fact(DisplayName = "Deve tirar o breakpoint quando a linha dele é apagada")]
    [Trait("Category", "Success")]
    public async Task DocumentChanged_LineDeleted_ShouldRemove()
    {
        // Arrange
        await _breakpoints.LoadAsync(Solution);
        var tab = (await _editor.OpenAsync(_file)).ShouldNotBeNull();
        _breakpoints.Toggle(_file, 2);
        var line = tab.Document.GetLineByNumber(2);

        // Act
        tab.Document.Remove(line.Offset, line.TotalLength);

        // Assert
        _breakpoints.All.ShouldBeEmpty();
    }

    [Fact(DisplayName = "Deve marcar verificado ou não pela resposta do debugger e voltar a desconhecido no fim")]
    [Trait("Category", "Success")]
    public async Task ApplyStatus_DebuggerAnswer_ShouldSetAndReset()
    {
        // Arrange
        await _breakpoints.LoadAsync(Solution);
        _breakpoints.Toggle(_file, 1);
        _breakpoints.Toggle(_file, 2);

        // Act
        _breakpoints.ApplyStatus(_file, [new BreakpointState(1, true, null), new BreakpointState(2, false, "Sem símbolos.")]);
        var statuses = _breakpoints.All.Select(breakpoint => (breakpoint.Status, breakpoint.Message)).ToList();
        _breakpoints.ResetStatus();

        // Assert
        statuses.ShouldBe([(BreakpointStatus.Verified, (string?)null), (BreakpointStatus.Unverified, "Sem símbolos.")]);
        _breakpoints.All.ShouldAllBe(breakpoint => breakpoint.Status == BreakpointStatus.Unknown);
    }

    [Fact(DisplayName = "Deve gravar e esvaziar a lista ao fechar a solução")]
    [Trait("Category", "Success")]
    public async Task CloseAsync_OpenSolution_ShouldSaveAndClear()
    {
        // Arrange
        await _breakpoints.LoadAsync(Solution);
        _breakpoints.Toggle(_file, 4);

        // Act
        await _breakpoints.CloseAsync();

        // Assert
        _breakpoints.All.ShouldBeEmpty();
        _store.Saved.Of(Solution).ShouldHaveSingleItem().Line.ShouldBe(4);
    }

    [Fact(DisplayName = "Não deve gravar breakpoint sem solução aberta")]
    [Trait("Category", "Failed")]
    public async Task Toggle_WithoutSolution_ShouldNotSave()
    {
        // Act
        _breakpoints.Toggle(_file, 1);
        await _breakpoints.Saving;

        // Assert
        _store.Saved.ShouldBe(SavedBreakpoints.Empty);
    }
}
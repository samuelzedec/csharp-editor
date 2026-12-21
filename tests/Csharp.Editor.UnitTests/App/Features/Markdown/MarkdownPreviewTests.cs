using System.Text;

using Csharp.Editor.App.Features.Editor;
using Csharp.Editor.App.Features.Markdown;
using Csharp.Editor.App.Features.Settings;
using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;
using Csharp.Editor.Protocol.Lsp.Documents;
using Csharp.Editor.UnitTests.Fakers;

using Microsoft.Extensions.Logging.Abstractions;

namespace Csharp.Editor.UnitTests.App.Features.Markdown;

/// <summary>Pré-visualização ao vivo e modo por aba das abas Markdown (Fase 1A, E8).</summary>
public sealed class MarkdownPreviewTests : IDisposable
{
    private readonly string _directory = Path.Combine(Path.GetTempPath(), $"markdown-{Guid.NewGuid():N}");
    private readonly SingleThreadDispatcher _ui = new();

    public MarkdownPreviewTests() => Directory.CreateDirectory(_directory);

    public void Dispose()
    {
        _ui.Dispose();
        Directory.Delete(_directory, recursive: true);
    }

    private string Write(string name, string text)
    {
        var path = Path.Combine(_directory, name);
        File.WriteAllText(path, text);
        return path;
    }

    [Fact(DisplayName = "Deve converter ao abrir e de novo só depois da pausa na digitação")]
    [Trait("Category", "Success")]
    public async Task Typing_ShouldDebounceAndRenderOffUiThread()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var uiThread = Environment.CurrentManagedThreadId;
            var renders = new List<(string Text, int Thread)>();
            var document = new EditorDocumentViewModel(Path.Combine(_directory, "a.md"), "# Um", Encoding.UTF8);
            var preview = new MarkdownPreviewViewModel(document, MarkdownMode.Split, text =>
            {
                lock (renders)
                    renders.Add((text, Environment.CurrentManagedThreadId));

                return MarkdownParser.Parse(text);
            })
            { Delay = TimeSpan.FromMilliseconds(80) };
            await preview.Refresh;

            // Act
            document.Document.Insert(document.Document.TextLength, "\n\nprimeiro");
            document.Document.Insert(document.Document.TextLength, " segundo");
            await preview.Refresh;

            // Assert
            renders.Select(render => render.Text).ShouldBe(["# Um", "# Um\n\nprimeiro segundo"]);
            renders.ShouldAllBe(render => render.Thread != uiThread);
            preview.Rendered.Blocks.Count.ShouldBe(2);
        });
    }

    [Fact(DisplayName = "Deve converter uma vez só ao abrir com a pré-visualização visível")]
    [Trait("Category", "Success")]
    public async Task Open_ShouldRenderOnce()
    {
        await _ui.RunAsync(async () =>
        {
            for (var attempt = 0; attempt < 200; attempt++)
            {
                // Arrange
                var renders = 0;

                // Act
                var preview = new MarkdownPreviewViewModel(
                    new EditorDocumentViewModel(Path.Combine(_directory, "c.md"), "# Um", Encoding.UTF8),
                    MarkdownMode.Split,
                    text =>
                    {
                        Interlocked.Increment(ref renders);
                        return MarkdownParser.Parse(text);
                    });
                await preview.Refresh;
                await Task.Delay(1);

                // Assert
                renders.ShouldBe(1, $"tentativa {attempt}");
            }
        });
    }

    [Fact(DisplayName = "Não deve converter no modo Editor e deve converter ao voltar a mostrar")]
    [Trait("Category", "Success")]
    public async Task EditorMode_ShouldSkipUntilPreviewIsShown()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var renders = 0;
            var document = new EditorDocumentViewModel(Path.Combine(_directory, "b.md"), "texto", Encoding.UTF8);
            var preview = new MarkdownPreviewViewModel(document, MarkdownMode.Editor, text =>
            {
                Interlocked.Increment(ref renders);
                return MarkdownParser.Parse(text);
            })
            { Delay = TimeSpan.FromMilliseconds(10) };

            // Act
            document.Document.Insert(0, "mais ");
            await preview.Refresh;
            var beforeShowing = renders;
            preview.Mode = MarkdownMode.Preview;
            await preview.Refresh;

            // Assert
            beforeShowing.ShouldBe(0);
            renders.ShouldBe(1);
            preview.Rendered.Blocks.ShouldHaveSingleItem().ShouldBeOfType<MdParagraph>().Spans[0].Text.ShouldBe("mais texto");
        });
    }

    [Fact(DisplayName = "Deve abrir .md no modo Dividido por padrão e não ligar pré-visualização em outros arquivos")]
    [Trait("Category", "Success")]
    public async Task Open_ShouldAttachPreviewOnlyToMarkdown()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var workspace = new EditorWorkspaceViewModel(new DocumentSyncFeature());

            // Act
            var markdown = await workspace.OpenAsync(Write("leia.md", "# Oi"));
            var code = await workspace.OpenAsync(Write("Program.cs", "class A;"));

            // Assert
            markdown.ShouldNotBeNull().Markdown.ShouldNotBeNull().Mode.ShouldBe(MarkdownMode.Split);
            code.ShouldNotBeNull().Markdown.ShouldBeNull();
        });
    }

    [Fact(DisplayName = "Deve alternar os três modos e lembrar o último para as próximas abas")]
    [Trait("Category", "Success")]
    public async Task CycleMode_ShouldRememberLastChoice()
    {
        await _ui.RunAsync(async () =>
        {
            // Arrange
            var settings = new SettingsService(new JsonFileStore(NullLogger<JsonFileStore>.Instance), new AppPaths { UserDataDirectory = Path.Combine(_directory, "data") });
            var workspace = new EditorWorkspaceViewModel(new DocumentSyncFeature(), settings: settings);
            var first = (await workspace.OpenAsync(Write("um.md", "# Um"))).ShouldNotBeNull();

            // Act
            workspace.CycleMarkdownMode();
            var afterFirst = first.Markdown!.Mode;
            workspace.CycleMarkdownMode();
            var afterSecond = first.Markdown.Mode;
            var second = (await workspace.OpenAsync(Write("dois.md", "# Dois"))).ShouldNotBeNull();
            await settings.FlushAsync(TestContext.Current.CancellationToken);

            // Assert
            afterFirst.ShouldBe(MarkdownMode.Preview);
            afterSecond.ShouldBe(MarkdownMode.Editor);
            settings.Current.MarkdownMode.ShouldBe(MarkdownMode.Editor);
            second.Markdown.ShouldNotBeNull().Mode.ShouldBe(MarkdownMode.Editor);
        });
    }
}
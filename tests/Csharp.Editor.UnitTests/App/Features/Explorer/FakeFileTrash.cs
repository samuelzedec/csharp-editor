using Csharp.Editor.App.Features.Explorer;
using Csharp.Editor.Core.Common;

namespace Csharp.Editor.UnitTests.App.Features.Explorer;

/// <summary>Lixeira de mentira: apaga do disco temporário do teste e registra o que recebeu, sem tocar na Lixeira do sistema.</summary>
internal sealed class FakeFileTrash : IFileTrash
{
    public List<string> Trashed { get; } = [];

    public Error? Failure { get; set; }

    public Task<Result> MoveToTrashAsync(string path, CancellationToken cancellationToken)
    {
        if (Failure is { } failure)
            return Task.FromResult(Result.Fail(failure));

        Trashed.Add(path);
        if (Directory.Exists(path))
            Directory.Delete(path, recursive: true);
        else
            File.Delete(path);

        return Task.FromResult(Result.Success());
    }
}
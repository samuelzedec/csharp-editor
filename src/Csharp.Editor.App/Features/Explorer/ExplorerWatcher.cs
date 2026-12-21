namespace Csharp.Editor.App.Features.Explorer;

/// <summary>
/// Observa as pastas do explorer e avisa, com debounce, quando algo visível pode ter mudado
/// (criação, remoção ou renomeação; mudança de conteúdo só do arquivo de solução).
/// O aviso chega numa thread de background.
/// </summary>
internal sealed class ExplorerWatcher : IDisposable
{
    private readonly List<FileSystemWatcher> _watchers = [];
    private readonly Timer _timer;
    private readonly TimeSpan _debounce;

    public ExplorerWatcher(IEnumerable<string> directories, TimeSpan debounce, Action changed)
    {
        _debounce = debounce;
        _timer = new Timer(_ => changed(), null, Timeout.Infinite, Timeout.Infinite);
        foreach (var directory in directories.Distinct(StringComparer.OrdinalIgnoreCase).Where(Directory.Exists))
        {
            var watcher = new FileSystemWatcher(directory)
            {
                IncludeSubdirectories = true,
                NotifyFilter = NotifyFilters.FileName | NotifyFilters.DirectoryName | NotifyFilters.LastWrite,
            };
            watcher.Created += OnChanged;
            watcher.Deleted += OnChanged;
            watcher.Renamed += OnChanged;
            watcher.Changed += OnContentChanged;
            watcher.Error += (_, _) => Schedule();
            watcher.EnableRaisingEvents = true;
            _watchers.Add(watcher);
        }
    }

    /// <summary>Mudanças dentro de bin/, obj/, .git/ e afins não aparecem no explorer.</summary>
    public static bool IsRelevant(string path)
    {
        foreach (var segment in path.Split(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar))
        {
            if (FileTreeLoader.IsIgnored(segment))
                return false;
        }

        return true;
    }

    private void OnChanged(object sender, FileSystemEventArgs e)
    {
        if (IsRelevant(e.FullPath) || (e is RenamedEventArgs renamed && IsRelevant(renamed.OldFullPath)))
            Schedule();
    }

    private void OnContentChanged(object sender, FileSystemEventArgs e)
    {
        if (Path.GetExtension(e.FullPath) is ".sln" or ".slnx" && IsRelevant(e.FullPath))
            Schedule();
    }

    private void Schedule() => _timer.Change(_debounce, Timeout.InfiniteTimeSpan);

    public void Dispose()
    {
        foreach (var watcher in _watchers)
            watcher.Dispose();

        _timer.Dispose();
    }
}
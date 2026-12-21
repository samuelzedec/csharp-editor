using Csharp.Editor.App.Infrastructure;
using Csharp.Editor.App.Infrastructure.Persistence;

namespace Csharp.Editor.App.Features.Settings;

/// <summary>
/// Fonte única das configurações em memória. Cada alteração vale na hora (evento <see cref="Changed"/>)
/// e é gravada de forma atômica em <c>settings.json</c>, uma gravação por vez.
/// </summary>
internal sealed class SettingsService(JsonFileStore files, AppPaths paths)
{
    private readonly SemaphoreSlim _writeLock = new(1, 1);

    public UserSettings Current { get; private set; } = UserSettings.Default;

    public string FilePath => Path.Combine(paths.UserDataDirectory, "settings.json");

    public event Action<UserSettings>? Changed;

    public async Task LoadAsync(CancellationToken cancellationToken)
    {
        var loaded = await files.ReadAsync(FilePath, UserSettingsJsonContext.Default.UserSettings, cancellationToken);
        Apply((loaded ?? UserSettings.Default).Normalize());
    }

    public async Task UpdateAsync(Func<UserSettings, UserSettings> change, CancellationToken cancellationToken)
    {
        var next = change(Current).Normalize();
        if (next == Current)
            return;

        Apply(next);
        await _writeLock.WaitAsync(cancellationToken);
        try
        {
            await files.WriteAsync(FilePath, Current, UserSettingsJsonContext.Default.UserSettings, cancellationToken);
        }
        finally
        {
            _writeLock.Release();
        }
    }

    /// <summary>Espera as gravações já pedidas terminarem.</summary>
    public async Task FlushAsync(CancellationToken cancellationToken)
    {
        await _writeLock.WaitAsync(cancellationToken);
        _writeLock.Release();
    }

    private void Apply(UserSettings settings)
    {
        Current = settings;
        Changed?.Invoke(settings);
    }
}
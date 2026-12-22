using Avalonia.Input;

namespace Csharp.Editor.App.Features.Commands;

/// <summary>
/// Reconhece <c>Shift</c> duas vezes (Search Everywhere, como no Rider): dois toques de Shift sozinho,
/// sem nenhuma outra tecla no meio, com até <see cref="Window"/> entre o fim de um e o fim do outro.
/// </summary>
internal sealed class DoubleShiftDetector(TimeProvider? time = null)
{
    public static readonly TimeSpan Window = TimeSpan.FromMilliseconds(400);

    private readonly TimeProvider _time = time ?? TimeProvider.System;
    private bool _shiftDown;
    private bool _dirty;
    private long? _lastTap;

    public void Press(Key key, KeyModifiers modifiers)
    {
        if (IsShift(key))
        {
            if (!_shiftDown)
                (_shiftDown, _dirty) = (true, (modifiers & ~KeyModifiers.Shift) != KeyModifiers.None);

            return;
        }

        _dirty = true;
        _lastTap = null;
    }

    /// <summary>Verdadeiro no fim do segundo toque.</summary>
    public bool Release(Key key)
    {
        if (!IsShift(key) || !_shiftDown)
            return false;

        var clean = !_dirty;
        (_shiftDown, _dirty) = (false, false);
        if (!clean)
        {
            _lastTap = null;
            return false;
        }

        var now = _time.GetTimestamp();
        if (_lastTap is { } last && _time.GetElapsedTime(last, now) <= Window)
        {
            _lastTap = null;
            return true;
        }

        _lastTap = now;
        return false;
    }

    private static bool IsShift(Key key) => key is Key.LeftShift or Key.RightShift;
}
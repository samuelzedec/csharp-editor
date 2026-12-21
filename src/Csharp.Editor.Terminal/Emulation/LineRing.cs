namespace Csharp.Editor.Terminal.Emulation;

/// <summary>
/// Linhas de uma tela (histórico + área visível) num buffer circular: com o histórico cheio, a linha
/// mais antiga sai e o objeto é reaproveitado para a linha nova.
/// </summary>
internal sealed class LineRing(int capacity)
{
    private TerminalLine[] _items = new TerminalLine[Math.Max(1, capacity)];
    private int _start;

    public int Count { get; private set; }

    public int Capacity => _items.Length;

    public TerminalLine this[int index]
    {
        get => _items[(_start + index) % _items.Length];
        set => _items[(_start + index) % _items.Length] = value;
    }

    /// <summary>Acrescenta no fim; devolve a linha que saiu do começo quando estava cheio.</summary>
    public TerminalLine? Add(TerminalLine line)
    {
        if (Count < _items.Length)
        {
            _items[(_start + Count) % _items.Length] = line;
            Count++;
            return null;
        }

        var evicted = _items[_start];
        _items[_start] = line;
        _start = (_start + 1) % _items.Length;
        return evicted;
    }

    public void RemoveLast()
    {
        if (Count > 0)
            Count--;
    }

    public void Clear()
    {
        _start = 0;
        Count = 0;
    }

    /// <summary>Nova capacidade mantendo as últimas linhas.</summary>
    public void Resize(int capacity)
    {
        capacity = Math.Max(1, capacity);
        if (capacity == _items.Length)
            return;

        var keep = Math.Min(Count, capacity);
        var items = new TerminalLine[capacity];
        for (var i = 0; i < keep; i++)
            items[i] = this[Count - keep + i];

        _items = items;
        _start = 0;
        Count = keep;
    }
}
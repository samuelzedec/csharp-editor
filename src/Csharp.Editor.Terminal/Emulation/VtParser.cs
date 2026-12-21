namespace Csharp.Editor.Terminal.Emulation;

/// <summary>Quem recebe as ações do parser (o emulador).</summary>
internal interface IVtHandler
{
    void Print(int rune);

    void Execute(int control);

    void EscDispatch(ReadOnlySpan<char> intermediates, char final);

    void CsiDispatch(VtParameters parameters, char privateMarker, ReadOnlySpan<char> intermediates, char final);

    void OscDispatch(string data);
}

/// <summary>Parâmetros de um CSI: valores (-1 = omitido) e se cada um veio depois de <c>:</c> (subparâmetro).</summary>
internal ref struct VtParameters(ReadOnlySpan<int> values, ReadOnlySpan<bool> isSub)
{
    private readonly ReadOnlySpan<int> _values = values;
    private readonly ReadOnlySpan<bool> _isSub = isSub;

    public readonly int Count => _values.Length;

    public readonly int this[int index] => index < _values.Length ? _values[index] : -1;

    public readonly bool IsSub(int index) => index < _isSub.Length && _isSub[index];

    /// <summary>Valor com padrão para omitido ou zero (CUU, CUP…: 0 vale 1).</summary>
    public readonly int Get(int index, int fallback) => this[index] is var value && value > 0 ? value : fallback;
}

/// <summary>
/// Máquina de estados do VT500 (modelo de Paul Williams) sobre code points já decodificados do UTF-8.
/// Sequências DCS, SOS, PM e APC são consumidas e ignoradas. OSC limitado a 4 KB.
/// </summary>
internal sealed class VtParser(IVtHandler handler)
{
    private const int MaxParameters = 32;
    private const int MaxOscLength = 4096;
    private const int MaxParameterValue = 65535;

    private readonly int[] _params = new int[MaxParameters];
    private readonly bool[] _isSub = new bool[MaxParameters];
    private readonly char[] _intermediates = new char[2];
    private readonly System.Text.StringBuilder _osc = new();
    private State _state = State.Ground;
    private int _paramCount;
    private int _intermediateCount;
    private char _privateMarker;
    private bool _stringEscape;

    private enum State
    {
        Ground,
        Escape,
        EscapeIntermediate,
        CsiEntry,
        CsiParam,
        CsiIntermediate,
        CsiIgnore,
        OscString,
        StringIgnore,
    }

    public void Advance(int c)
    {
        if (_state is State.OscString or State.StringIgnore)
        {
            AdvanceString(c);
            return;
        }

        if (c is 0x18 or 0x1A)
        {
            _state = State.Ground;
            return;
        }

        if (c == 0x1B)
        {
            EnterEscape();
            return;
        }

        if (c < 0x20)
        {
            handler.Execute(c);
            return;
        }

        switch (_state)
        {
            case State.Ground:
                if (c != 0x7F)
                    handler.Print(c);

                break;
            case State.Escape:
                if (c is >= 0x20 and <= 0x2F)
                {
                    Collect(c);
                    _state = State.EscapeIntermediate;
                }
                else if (c == '[')
                {
                    EnterCsi();
                }
                else if (c == ']')
                {
                    _osc.Clear();
                    _stringEscape = false;
                    _state = State.OscString;
                }
                else if (c is 'P' or 'X' or '^' or '_')
                {
                    _stringEscape = false;
                    _state = State.StringIgnore;
                }
                else if (c is >= 0x30 and <= 0x7E)
                {
                    handler.EscDispatch(_intermediates.AsSpan(0, _intermediateCount), (char)c);
                    _state = State.Ground;
                }

                break;
            case State.EscapeIntermediate:
                if (c is >= 0x20 and <= 0x2F)
                {
                    Collect(c);
                }
                else if (c is >= 0x30 and <= 0x7E)
                {
                    handler.EscDispatch(_intermediates.AsSpan(0, _intermediateCount), (char)c);
                    _state = State.Ground;
                }

                break;
            case State.CsiEntry:
                if (c is '<' or '=' or '>' or '?')
                {
                    _privateMarker = (char)c;
                    _state = State.CsiParam;
                }
                else
                {
                    _state = State.CsiParam;
                    AdvanceCsiParam(c);
                }

                break;
            case State.CsiParam:
                AdvanceCsiParam(c);
                break;
            case State.CsiIntermediate:
                if (c is >= 0x20 and <= 0x2F)
                    Collect(c);
                else if (c is >= 0x40 and <= 0x7E)
                    DispatchCsi((char)c);
                else
                    _state = State.CsiIgnore;

                break;
            case State.CsiIgnore:
                if (c is >= 0x40 and <= 0x7E)
                    _state = State.Ground;

                break;
        }
    }

    private void AdvanceCsiParam(int c)
    {
        if (c is >= '0' and <= '9')
        {
            if (_paramCount == 0)
                _paramCount = 1;

            ref var value = ref _params[_paramCount - 1];
            value = value < 0 ? c - '0' : Math.Min((value * 10) + (c - '0'), MaxParameterValue);
        }
        else if (c is ';' or ':')
        {
            if (_paramCount == 0)
                _paramCount = 1;

            if (_paramCount < MaxParameters)
            {
                _params[_paramCount] = -1;
                _isSub[_paramCount] = c == ':';
                _paramCount++;
            }
        }
        else if (c is >= 0x20 and <= 0x2F)
        {
            Collect(c);
            _state = State.CsiIntermediate;
        }
        else if (c is >= 0x40 and <= 0x7E)
        {
            DispatchCsi((char)c);
        }
        else
        {
            _state = State.CsiIgnore;
        }
    }

    private void DispatchCsi(char final)
    {
        handler.CsiDispatch(
            new VtParameters(_params.AsSpan(0, _paramCount), _isSub.AsSpan(0, _paramCount)),
            _privateMarker,
            _intermediates.AsSpan(0, _intermediateCount),
            final);
        _state = State.Ground;
    }

    /// <summary>Strings (OSC, DCS…): terminam em BEL ou ST (<c>ESC \</c>); outro ESC aborta e começa um escape.</summary>
    private void AdvanceString(int c)
    {
        if (_stringEscape)
        {
            _stringEscape = false;
            FinishString();
            if (c != '\\')
            {
                EnterEscape();
                Advance(c);
            }

            return;
        }

        switch (c)
        {
            case 0x1B:
                _stringEscape = true;
                return;
            case 0x07:
                FinishString();
                return;
            case 0x18 or 0x1A:
                _state = State.Ground;
                return;
        }

        if (_state == State.OscString && _osc.Length < MaxOscLength && c >= 0x20)
            _osc.Append(char.ConvertFromUtf32(c));
    }

    private void FinishString()
    {
        if (_state == State.OscString)
            handler.OscDispatch(_osc.ToString());

        _osc.Clear();
        _state = State.Ground;
    }

    private void EnterEscape()
    {
        _intermediateCount = 0;
        _state = State.Escape;
    }

    private void EnterCsi()
    {
        _paramCount = 0;
        _params[0] = -1;
        _isSub[0] = false;
        _intermediateCount = 0;
        _privateMarker = '\0';
        _state = State.CsiEntry;
    }

    private void Collect(int c)
    {
        if (_intermediateCount < _intermediates.Length)
            _intermediates[_intermediateCount++] = (char)c;
    }
}
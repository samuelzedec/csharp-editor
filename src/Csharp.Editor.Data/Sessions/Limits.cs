using Csharp.Editor.Core.Data;

namespace Csharp.Editor.Data.Sessions;

/// <summary>Limites de página e de valor, portados do OraView (decisão 0002).</summary>
internal static class Limits
{
    public const int MinPageSize = 100;
    public const int DefaultPageSize = 500;
    public const int MaxPageSize = 5_000;

    /// <summary>Teto de linhas de uma consulta do Claude (ADR-0024).</summary>
    public const int InspectRows = 50;

    /// <summary>Caracteres de um texto na grade; o resto fica para o painel de valor.</summary>
    public const int CellChars = 4_000;

    /// <summary>LOB, XML e JSON: só o começo na grade.</summary>
    public const int LargeChars = 1_000;

    /// <summary>Binário: os primeiros 64 bytes, em hexadecimal com o <c>0x</c>.</summary>
    public const int BinaryChars = 2 + (64 * 2);

    /// <summary>Teto aproximado de uma página, em bytes de texto.</summary>
    public const long PageBytes = 8L * 1024 * 1024;

    /// <summary>Teto dos valores inteiros guardados para o painel de valor, por conexão.</summary>
    public const long KeptValueChars = 32L * 1024 * 1024;

    public static int PageSize(int requested) => requested <= 0 ? DefaultPageSize : Math.Clamp(requested, MinPageSize, MaxPageSize);

    public static int CellCharsFor(ResultColumn column) => column.Type switch
    {
        ColumnType.Binary => BinaryChars,
        _ when column.DataType.Contains("BLOB", StringComparison.OrdinalIgnoreCase) => BinaryChars,
        ColumnType.Large => LargeChars,
        _ => CellChars,
    };
}
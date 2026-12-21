namespace Csharp.Editor.App.Infrastructure;

/// <summary>Contagens com plural correto em pt-br: "1 erro", "2 erros", "0 avisos".</summary>
internal static class Plural
{
    public static string Count(int count, string singular, string plural) =>
        $"{count} {(count == 1 ? singular : plural)}";

    public static string Errors(int count) => Count(count, "erro", "erros");

    public static string Warnings(int count) => Count(count, "aviso", "avisos");
}
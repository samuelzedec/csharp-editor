using Csharp.Editor.Core.Data;

namespace Csharp.Editor.App.Features.Database;

/// <summary>Ícones da árvore do banco em caminho SVG (16×16), para <c>PathIcon</c>.</summary>
internal static class DatabaseIcons
{
    public const string Connection = "M8,1C4.7,1 2,2.1 2,3.5v9C2,13.9 4.7,15 8,15s6,-1.1 6,-2.5v-9C14,2.1 11.3,1 8,1z M8,2.4c2.6,0 4.6,0.6 4.6,1.1S10.6,4.6 8,4.6S3.4,4 3.4,3.5S5.4,2.4 8,2.4z M3.4,5.4C4.6,5.9 6.2,6.1 8,6.1s3.4,-0.2 4.6,-0.7v2.1C12.6,8 10.6,8.6 8,8.6S3.4,8 3.4,7.5z M3.4,9.4C4.6,9.9 6.2,10.1 8,10.1s3.4,-0.2 4.6,-0.7v3.1c0,0.5 -2,1.1 -4.6,1.1s-4.6,-0.6 -4.6,-1.1z";
    public const string Schema = "M1,3h5l1.5,1.5H15v9.5H1z M2.5,6v6.5h11V6z";
    public const string Table = "M1,2h14v12H1z M2.5,6v2.5h4.5V6z M8.5,6v2.5h5V6z M2.5,10v2.5h4.5V10z M8.5,10v2.5h5V10z";
    public const string View = "M8,3C4.5,3 1.7,5.4 0.5,8C1.7,10.6 4.5,13 8,13C11.5,13 14.3,10.6 15.5,8C14.3,5.4 11.5,3 8,3z M8,4.5C10.6,4.5 12.8,6.1 13.9,8C12.8,9.9 10.6,11.5 8,11.5C5.4,11.5 3.2,9.9 2.1,8C3.2,6.1 5.4,4.5 8,4.5z M8,5.5A2.5,2.5 0 1 0 8,10.5A2.5,2.5 0 1 0 8,5.5z";
    public const string MaterializedView = "M1,2h14v12H1z M2.5,3.5v9h11v-9z M8,5A3,3 0 1 0 8,11A3,3 0 1 0 8,5z";
    public const string Sequence = "M2,3h12v2H2z M2,7h9v2H2z M2,11h6v2H2z";
    public const string Package = "M8,1l7,3.5v7L8,15l-7,-3.5v-7z M2.5,5.6v5l4.8,2.4v-5z M8.7,8v5l4.8,-2.4v-5z M8,2.6L3.3,4.8L8,7.1l4.7,-2.3z";
    public const string Routine = "M3,1h10v14H3z M4.5,2.5v11h7v-11z M6,4.5h4V6H6z M6,7.5h4V9H6z M6,10.5h2.5V12H6z";
    public const string Trigger = "M9.5,1L3,9h4.2L6,15l7,-8.5H8.8z";
    public const string Synonym = "M1,6h9V3l5,4.5L10,12V9H1z";
    public const string Type = "M5,2h2v1.5H6v3.5L4.5,8L6,9v3.5h1V14H5v-4L3,8l2,-2z M11,2H9v1.5h1v3.5L11.5,8L10,9v3.5H9V14h2v-4l2,-2l-2,-2z";
    public const string Message = "M8,6A2,2 0 1 0 8,10A2,2 0 1 0 8,6z";
    public const string Plan = "M1,1h6v3H1z M5,6.5h6v3H5z M9,12h6v3H9z M3,4h1.5v3.5H5V9H3z M7,9.5h1.5V13H9v1.5H7z";
    public const string Console = "M1,2h14v12H1z M2.5,5v7.5h11V5z M3.8,6.4L6.6,8.6L3.8,10.8L3,9.8L4.6,8.6L3,7.4z M7.5,10h4v1.3h-4z";

    public static string For(ObjectKind kind) => kind switch
    {
        ObjectKind.Table => Table,
        ObjectKind.View => View,
        ObjectKind.MaterializedView => MaterializedView,
        ObjectKind.Sequence => Sequence,
        ObjectKind.Package => Package,
        ObjectKind.Procedure or ObjectKind.Function => Routine,
        ObjectKind.Trigger => Trigger,
        ObjectKind.Synonym => Synonym,
        ObjectKind.Type => Type,
        _ => Message,
    };

    /// <summary>Nome do grupo na árvore, no plural.</summary>
    public static string GroupTitle(ObjectKind kind) => kind switch
    {
        ObjectKind.Table => "Tabelas",
        ObjectKind.View => "Views",
        ObjectKind.MaterializedView => "Views materializadas",
        ObjectKind.Sequence => "Sequências",
        ObjectKind.Package => "Packages",
        ObjectKind.Procedure => "Procedures",
        ObjectKind.Function => "Funções",
        ObjectKind.Trigger => "Triggers",
        ObjectKind.Synonym => "Sinônimos",
        ObjectKind.Type => "Tipos",
        _ => kind.ToString(),
    };
}
namespace Csharp.Editor.Core.Data;

/// <summary>Códigos de erro do servidor de dados, para a IDE reagir a cada caso.</summary>
public static class DataCodes
{
    public const string ServerNotFound = "data_server_not_found";
    public const string ServerStartFailed = "data_server_start_failed";
    public const string NeedsPassword = "data_needs_password";
    public const string ConnectFailed = "data_connect_failed";
    public const string QueryFailed = "data_query_failed";
    public const string WriteRefused = "data_write_refused";
    public const string ConfirmWrite = "data_confirm_write";
    public const string UnknownConnection = "data_unknown_connection";
    public const string ResultClosed = "data_result_closed";
    public const string NotSupported = "data_not_supported";
    public const string InvalidRequest = "data_invalid_request";
}
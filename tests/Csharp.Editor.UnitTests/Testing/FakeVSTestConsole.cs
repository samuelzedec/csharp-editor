using System.Text.Json;
using System.Text.Json.Nodes;

using Csharp.Editor.Testing.VSTest;

namespace Csharp.Editor.UnitTests.Testing;

/// <summary>Ponta do <c>vstest.console</c> em memória: lê e escreve mensagens com o enquadramento real.</summary>
internal sealed class FakeVSTestConsole(Stream stream)
{
    public Task SendAsync(string json) => VSTestFraming.WriteAsync(stream, json, TestContext.Current.CancellationToken);

    public async Task<JsonObject> ReceiveAsync()
    {
        var text = await VSTestFraming.ReadAsync(stream, TestContext.Current.CancellationToken).WaitAsync(TimeSpan.FromSeconds(10), TestContext.Current.CancellationToken);
        return JsonNode.Parse(text.ShouldNotBeNull())!.AsObject();
    }

    /// <summary>Faz o papel do console na conexão: confirma e responde a versão pedida (ou outra).</summary>
    public async Task HandshakeAsync(int version = VSTestSession.ClientProtocolVersion)
    {
        await SendAsync("""{"MessageType":"TestSession.Connected"}""");
        (await ReceiveAsync())["MessageType"]!.GetValue<string>().ShouldBe("ProtocolVersion");
        await SendAsync($$"""{"MessageType":"ProtocolVersion","Payload":{{version}}}""");
    }

    public static string TestCase(string id, string fullyQualifiedName, string displayName) =>
        $$"""{"Id":"{{id}}","FullyQualifiedName":"{{fullyQualifiedName}}","DisplayName":"{{displayName}}","Properties":[]}""";

    public static string Message(string type, string payload) => $$"""{"Version":7,"MessageType":"{{type}}","Payload":{{payload}}}""";

    public static JsonElement Element(string json) => JsonDocument.Parse(json).RootElement.Clone();
}
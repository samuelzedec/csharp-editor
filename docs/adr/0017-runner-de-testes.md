# ADR-0017 — Runner de testes: clientes próprios de MTP e VSTest em `Csharp.Editor.Testing`

- **Status:** Proposta
- **Data:** 2026-12-22

## Contexto
A Fase 1B pede descobrir, executar, executar um só e cancelar testes de xUnit v3 (MTP), xUnit v2,
NUnit e MSTest (VSTest). O painel precisa de árvore, estado por teste e ícones na margem. O publish
NativeAOT não pode ter warnings. O spike E1 ([relatório](../reports/fase-1b.md#e1--spike-do-runner))
mostrou:
- os modos servidor do MTP e de design do `vstest.console` cumprem tudo isso;
- o `TranslationLayer` oficial do VSTest não é compatível com AOT;
- o `textDocument/runTests` do Roslyn e o `dotnet test` + TRX não dão descoberta com localização
  nem resultado estruturado por teste.

## Decisão
- Projeto novo **`Csharp.Editor.Testing`**, sem UI e AOT-compatível, como o `Csharp.Editor.Terminal`.
  Dependências: `App → Testing → Core`. Usa o `Protocol` só pelo `JsonRpcConnection` (`Testing →
  Protocol`), sem nada de LSP.
- **MTP:** cliente próprio do modo servidor (`--server jsonrpc`). Escutamos em loopback, o
  executável de teste conecta, e o JSON-RPC com `Content-Length` reaproveita o `JsonRpcConnection`.
  Um processo por pedido enquanto o servidor anunciar `experimental_multiRequestSupport: false`.
- **VSTest:** cliente próprio do modo de design do `vstest.console.dll` do SDK, com mensagens JSON
  em System.Text.Json source-generated e negociação de `ProtocolVersion`. O botão de parar usa o
  abort, porque o cancel espera o teste em andamento.
- Qual plataforma cada projeto usa vem do MSBuild, nunca da leitura do `.csproj` (ADR-0005). O
  build antes de executar é `dotnet build` em processo filho.
- Contratos em `Core` (`TestNode`, estados, resultado) e a mesma interface `ITestRunner` para os
  dois clientes. Painel e margem não sabem qual plataforma está por trás.

## Alternativas consideradas
- `TranslationLayer` num processo auxiliar sem AOT: é a API oficial, mas exige um processo e um
  protocolo de IPC nossos só para embrulhar outro protocolo.
- `textDocument/runTests` do Roslyn: não tem descoberta, e o resultado vem em texto.
- `dotnet test` + TRX: sem localização, sem progresso, resultado só no fim.
- Só MTP: deixa de fora xUnit v2, NUnit e MSTest em VSTest, que a spec pede.

## Consequências
- Nenhum pacote novo na App: os dois protocolos são JSON sobre TCP, como o LSP (ADR-0008).
- O protocolo de design do VSTest não é documentado como contrato público. Os testes de integração
  contra os samples precisam detectar mudança quando o SDK subir de versão.
- O protocolo do MTP está na versão 1.0.0 e ainda evolui. As capacidades do `initialize` decidem o
  comportamento, e não a versão do pacote.
- Um processo por pedido no MTP: descobrir e depois executar custa dois processos, uns 80 ms cada.

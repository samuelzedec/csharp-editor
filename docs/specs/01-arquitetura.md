# 01 — Arquitetura

## Visão geral

```
┌──────────────────────────────┐   LSP (JSON-RPC, stdio)   ┌───────────────────────────────┐
│ Processo de UI (NativeAOT)   │ ◄───────────────────────► │ Servidor de linguagem (.NET)  │
│  • Shell Avalonia + Semi     │   requests canceláveis    │  Fase 0–1: roslyn-language-   │
│  • Editor (AvaloniaEdit)     │   deltas de documento     │            server oficial     │
│  • Realce imediato (TextMate)│                           │  Fase 2+:  + engine próprio   │
│  • Estado de UI / ViewModels │                           │  (índice, inspeções)          │
└──────────────┬───────────────┘                           └───────────────┬───────────────┘
               │ DAP (Fase 1+)                                             │ MSBuild / dotnet CLI
               ▼                                                           ▼
     ┌───────────────────┐                                     ┌───────────────────────┐
     │ netcoredbg        │                                     │ SDK .NET do usuário   │
     └───────────────────┘                                     └───────────────────────┘
```

## Responsabilidades

| Componente | Faz | Nunca faz |
| --- | --- | --- |
| UI (`Csharp.Editor.App`) | Desenhar, manter buffers abertos, aplicar estado vindo do servidor, realce léxico imediato | Parsing semântico, carregar projeto, I/O pesado na UI thread |
| Protocolo (`Csharp.Editor.Protocol`) | JSON-RPC, ciclo de vida do servidor, sincronização de documentos, mapear LSP → modelos do Core | Lógica de UI, decidir compilação |
| Terminal (`Csharp.Editor.Terminal`) | Emulador VT/xterm (grade, histórico, modos), teclado → bytes, sessão PTY | Desenhar, depender de Avalonia ou do Protocol |
| Core (`Csharp.Editor.Core`) | Tipos compartilhados: `Result`/`Error`, posições, ranges, diagnósticos, abstrações | Depender de Avalonia, JSON ou processo |
| Servidor de linguagem | Roslyn + MSBuild: projetos, semântica, diagnostics, completion | Qualquer coisa de UI |

## Fluxo de digitação

1. Tecla → AvaloniaEdit altera o buffer → render imediato com realce TextMate (sem esperar servidor).
2. A mudança vira `textDocument/didChange` **incremental**, com versão crescente, enviada em ordem
   (nunca agrupar fora de ordem; `didChange` não sofre debounce).
3. Requests derivados (diagnostics pull, semantic tokens, hover) sofrem **debounce** e carregam a
   versão do documento. Resposta de versão antiga é descartada.
4. Resultados voltam por um canal (`System.Threading.Channels`) e são aplicados na UI via
   `Dispatcher.UIThread.Post`, em lote.

## Carregamento de solução

1. UI pede para abrir `.sln`/`.slnx`/pasta.
2. Protocolo inicia o servidor, faz `initialize`/`initialized` e envia a notificação específica do
   Roslyn para abrir solução/projetos.
3. Servidor avalia projetos via MSBuild (respeitando `Directory.Build.props`, CPM, `global.json`).
   Se pedir restore, o cliente executa `dotnet restore` e responde.
4. Ao receber o aviso de projetos inicializados, a UI sai do estado "Carregando projetos".

Status do servidor sempre visível na status bar: `Iniciando → Carregando projetos → Pronto` ou `Erro`.

## Comandos, atalhos e configurações

- **Registro de comandos** (`App/Infrastructure/Commands`): cada comando tem id estável
  (`editor.goToDefinition`), título, condição de disponibilidade e handler. Menus, atalhos, tela
  inicial e (Fase 1) command palette chamam comandos pelo id.
- **Keymap:** JSON que liga gestos (incluindo acordes, ex.: `Ctrl+K Ctrl+C`) a ids de comando, com
  contexto (`editorFocus`, `explorerFocus`, `welcome`). Preset padrão estilo Rider embutido; presets e
  importação de outras IDEs na Fase 1 ([ADR-0009](../adr/0009-comandos-e-keymaps.md)).
- **Configurações efetivas:** padrão da IDE → `settings.json` do usuário → `.editorconfig` do arquivo
  (o último vence). Fase 1 adiciona configurações por solução entre o usuário e o `.editorconfig`.
- **Persistência do usuário:** `recent.json`, `settings.json` e (Fase 1) `keymap.json` no diretório de
  dados do usuário; configurações por solução em `.csharp-editor/settings.json` na Fase 1.
  Segredos nunca em arquivo: ssh-agent ou keychain do sistema operacional.

## Distribuição

- **UI:** NativeAOT, executável nativo por plataforma (osx-arm64, osx-x64, win-x64, linux-x64). No
  macOS, dentro do pacote `Csharp Editor.app` ([ADR-0019](../adr/0019-pacote-app-no-macos.md)).
- **Servidor:** Fase 0 usa o `roslyn-language-server` instalado como ferramenta. Fase 2+ o backend
  próprio será self-contained em .NET 11 ([ADR-0003](../adr/0003-dotnet-11-runtime-async.md)).
- **Usuário precisa do SDK .NET** para compilar os projetos dele. A IDE detecta SDKs
  (`dotnet --list-sdks`) e guia a instalação quando faltar (Fase 1).

## Componentes futuros (não implementar antes da fase)

| Componente | Fase | Base |
| --- | --- | --- |
| Debugger | 1 | netcoredbg via DAP ([ADR-0006](../adr/0006-debugger-netcoredbg.md)) |
| Decompilação | 1 (go-to-def) / 3 (IL, explorer) | ICSharpCode.Decompiler + Source Link ([ADR-0007](../adr/0007-decompilacao.md)) |
| Engine próprio / índice | 2 | Roslyn Workspaces + `Microsoft.Build.Locator` |
| Gerenciador NuGet | 2 | `NuGet.Protocol`, ciente de CPM |
| Plugins | 4 | Out-of-process, contrato versionado |

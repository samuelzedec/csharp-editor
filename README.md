# Csharp.Editor

IDE leve para .NET. A UI é feita em Avalonia 12 + Semi (NativeAOT), e a inteligência de linguagem vem
do `roslyn-language-server`, rodando **fora do processo** da UI.

- Visão e roadmap: [`docs/specs/00-visao.md`](docs/specs/00-visao.md)
- Arquitetura: [`docs/specs/01-arquitetura.md`](docs/specs/01-arquitetura.md)
- Decisões: [`docs/adr/`](docs/adr/)
- Relatório da Fase 0: [`docs/reports/fase-0.md`](docs/reports/fase-0.md)

## Pré-requisitos

- **.NET SDK 11.0.100** (fixado em [`global.json`](global.json)).
- macOS (arm64/x64), Windows ou Linux. As métricas e o publish AOT da Fase 0 foram medidos no macOS
  arm64.
- Para o publish NativeAOT, o toolchain nativo da plataforma: Xcode Command Line Tools no macOS,
  "Desenvolvimento para desktop com C++" no Windows, `clang` e `zlib` no Linux.

Opcional: a fonte JetBrains Mono instalada. Sem ela, o editor usa Cascadia Code, Menlo ou a monospace
do sistema.

## Primeira execução

```bash
git clone <url-do-repo> csharp-editor
cd csharp-editor
dotnet tool restore      # instala o roslyn-language-server (ferramenta local, dotnet-tools.json)
dotnet build
```

## Rodar

```bash
# abre na tela inicial (recentes, abrir solução/pasta)
dotnet run --project src/Csharp.Editor.App

# abre uma solução direto
dotnet run --project src/Csharp.Editor.App -- samples/SampleSolution/SampleSolution.slnx

# build Release (mais próximo do desempenho real)
dotnet run --project src/Csharp.Editor.App -c Release -- samples/SampleSolution/SampleSolution.slnx
```

Também abre `.sln`, ou uma pasta (com `project/open` quando não há solução única).

### Publish NativeAOT

```bash
dotnet publish src/Csharp.Editor.App -c Release -r osx-arm64 -o publish/osx-arm64
./publish/osx-arm64/Csharp.Editor.App samples/SampleSolution/SampleSolution.slnx
```

Use o RID da sua máquina: `osx-x64`, `win-x64`, `linux-x64` ou `linux-arm64`.

> **macOS:** o binário tem só assinatura ad-hoc e não é notarizado. O Gatekeeper pode matá-lo ao
> abrir (o processo fecha sem mensagem, com exit 137). Para liberar, vá em **Ajustes do Sistema →
> Privacidade e Segurança → Abrir Mesmo Assim**.

## Testes

```bash
dotnet test                                                   # tudo
dotnet test --project tests/Csharp.Editor.UnitTests           # só unitários
dotnet test --project tests/Csharp.Editor.IntegrationTests    # sobe o roslyn-language-server real
```

Os testes de integração precisam do `dotnet tool restore` feito antes e de acesso ao nuget.org, porque
o servidor restaura as soluções de `samples/`.

Antes de commitar:

```bash
dotnet format
dotnet format --verify-no-changes
```

## Variáveis de ambiente

| Variável | Efeito |
| --- | --- |
| `CSHARP_EDITOR_DATA` | Pasta de configurações e recentes (padrão: `~/Library/Application Support/Csharp.Editor`, `%APPDATA%\Csharp.Editor` ou `~/.config/Csharp.Editor`) |
| `CSHARP_EDITOR_LOGS` | Pasta de logs (padrão: `logs/` no diretório de trabalho) |
| `CSHARP_EDITOR_LSP_TRACE` | `1` ou `true` grava o tráfego LSP bruto em `logs/lsp-trace.log` |
| `CSHARP_EDITOR_ROSLYN_SERVER` | Caminho de um executável do `roslyn-language-server`, em vez da ferramenta local |

Em `logs/` ficam o `app.log`, os logs do servidor (`roslyn/`) e o `metrics.log`, com a inicialização,
a carga da solução, o primeiro diagnostic, a memória e a latência tecla → frame (p50/p95).

## Estrutura

```
src/
  Csharp.Editor.Core/              # sem dependências: Result/Error, modelos, abstrações
  Csharp.Editor.Protocol/          # JSON-RPC + cliente LSP próprio, integração com o Roslyn LSP
  Csharp.Editor.App/               # Avalonia: shell, editor, painéis (por feature)
tests/
  Csharp.Editor.UnitTests/
  Csharp.Editor.IntegrationTests/  # servidor LSP real contra samples/
samples/                           # soluções de teste, isoladas do build deste repositório
tools/SymbolsIcons/                # gera os ícones do explorer (dotnet run tools/SymbolsIcons/generate.cs)
docs/                              # specs, ADRs, padrões e relatórios
```

## Licenças de terceiros

Veja [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md): ícones Symbols, paleta Fleet Dark e outros.

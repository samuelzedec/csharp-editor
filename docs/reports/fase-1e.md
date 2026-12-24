# Relatório — Fase 1E: Executar, depurar e decompilar

Spec: [`08-fase-1e-executar-depurar.md`](../specs/08-fase-1e-executar-depurar.md).

## E0 — Spike do debugger

Protótipo fora do repositório: um cliente DAP mínimo em C# (script de arquivo único) que conversa
pelo stdio com o adaptador e segue um roteiro de passos. Alvos, todos `net11.0` e em Debug:

- um console com `runtime-async=on` (ADR-0003), com breakpoint condicional dentro de um método async,
  step sobre `await`, chamada para um método síncrono e uma exceção não tratada no fim;
- o mesmo console sem runtime-async, para comparar;
- uma cópia da `samples/TestSolution` (xUnit v3 e xUnit v2), sem tocar em `samples/`.

Ambiente: macOS 27 arm64, SDK 11.0.100. Windows, Linux e macOS x64 não foram testados.

### Candidatos

| | netcoredbg | SharpDbg |
|---|---|---|
| Versão testada | 3.2.0-1092 (25/06/2026) | SharpDbg.Cli 0.1.22 (NuGet) |
| Licença | MIT | MIT (dependências MIT: Roslyn, ICSharpCode.Decompiler, DbgShim, DiaSymReader, ZLinq, Ardalis.GuardClauses, AsyncLock) |
| Implementação | C++ com parte em C# | C#, sobre ICorDebug (ICorDebugSharp) |
| Binários | osx-arm64, win64, linux-x64 e linux-arm64 na 3.2.0. **osx-x64 só na 3.1.3** | um pacote `net11.0` com `dbgshim` para osx-arm64, osx-x64, win-x64/x86/arm64 e linux (glibc e musl) |
| Precisa de runtime .NET | não | sim, .NET 11 (`rollForward: Major`); o usuário já tem o SDK |
| Tamanho no `.app` (osx-arm64) | 9,2 MB | 17 MB, sem pdb, xml e os `runtimes/` de outros sistemas |

### Resultado

| Item | netcoredbg | SharpDbg |
|---|---|---|
| Iniciar (`launch`) | ok | ok |
| Breakpoint simples e condicional (`value == 2`) | ok | ok |
| Step into e step out | ok | ok |
| **Step over num `await` com runtime-async** | **falha**: para no chamador, não na linha seguinte | **ok**: 15 → 16 → 17 → 18 → chamador |
| Step over num `await` sem runtime-async | ok | não medido (o alvo é runtime-async) |
| Pilha depois de um `await` com runtime-async | só o método atual e quadros do runtime; o chamador async some | o método atual, os quadros do runtime e o chamador async no fim da lista |
| Variáveis locais | ok | ok |
| Avaliar expressão (`value * 10`, `this.Name`, `Twice(21)`) | ok | ok |
| Parar em exceção não tratada (tipo, mensagem, pilha via `exceptionInfo`) | ok | ok |
| Depurar teste xUnit v3 iniciado pelo adaptador | ok | ok |
| Anexar a um host MTP em modo servidor (`TESTINGPLATFORM_WAIT_ATTACH_DEBUGGER=1`) | ok | ok |
| Anexar ao testhost do VSTest (`VSTEST_HOST_DEBUG=1`) e parar no teste | ok | ok |
| Funciona de dentro do `.app` assinado (`codesign --deep`, verificação estrita) | ok | ok, em `Contents/Resources/sharpdbg`, rodando com o `dotnet` do usuário |

O defeito do netcoredbg já está registrado: [Samsung/netcoredbg#266](https://github.com/Samsung/netcoredbg/issues/266),
aberto em 04/12/2026, sem resposta. O stepper async dele depende da máquina de estados que o
compilador gera, e um método runtime-async não tem essa máquina. O SharpDbg tem um stepper próprio
para runtime-async.

### Diferenças de protocolo que o cliente precisa aceitar

- O SharpDbg manda `initialized` logo depois do `initialize`. O netcoredbg só manda depois do `launch`.
- Ao anexar, o SharpDbg para o processo e manda `stopped` com `reason: pause`. O netcoredbg não para.
- `pause` precisa de um `threadId` real (com `0` o netcoredbg recusa).
- Os nomes dos quadros mudam: `Worker.ComputeAsync()` no netcoredbg e
  `target.dll!Worker.ComputeAsync(int value)` no SharpDbg.

O cliente da IDE deve seguir o DAP, não a ordem de um adaptador, e não depender do formato do nome.

### Depurar testes

Os dois caminhos funcionam com qualquer dos adaptadores e não mudam o runner da 1B:

- **MTP:** o runner sobe o processo de teste com `TESTINGPLATFORM_WAIT_ATTACH_DEBUGGER=1`. O processo
  escreve o pid e espera; o debugger anexa e o runner segue com o JSON-RPC.
- **VSTest:** o `vstest.console` sobe com `VSTEST_HOST_DEBUG=1`. O testhost escreve o pid e espera
  da mesma forma.

### Riscos do SharpDbg

- Projeto novo (criado em 12/2025, versão 0.1.x, um mantenedor, 22 issues abertas).
- Issues abertas que nos afetam:
  - breakpoint não liga quando o caminho passa por um link simbólico (no macOS, `/var` → `/private/var`);
  - breakpoint de linha numa instrução com lambda para dentro da lambda.
- Precisa do runtime .NET 11. É o mesmo modelo do servidor de dados (ADR-0021).

Recomendação e decisão: [ADR-0025](../adr/0025-debugger-sharpdbg.md), proposta.

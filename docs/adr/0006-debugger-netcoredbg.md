# ADR-0006 — Debugger: netcoredbg

- **Status:** Substituída por [ADR-0025](0025-debugger-sharpdbg.md)
- **Data:** 2026-12-20

## Contexto
O debugger da Microsoft (vsdbg) é proprietário e sua licença só permite uso com Visual Studio e
VS Code.

## Decisão
Usar o **netcoredbg** (Samsung, MIT) via Debug Adapter Protocol. A UX estilo Rider (valores inline,
tracepoints, pilhas async legíveis) é construída na UI, sobre os dados do DAP.

## Alternativas consideradas
- vsdbg — proibido pela licença.
- SharpDbg (C#, DAP) — promissor, mais jovem. Plano B se o netcoredbg limitar.

## Consequências
- Verificar suporte a Runtime Async do .NET 11, edit-and-continue e set next statement.

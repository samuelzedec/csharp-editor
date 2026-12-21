# ADR-0003 — .NET 11 com Runtime Async

- **Status:** Aceita
- **Data:** 2026-12-20

## Contexto
A IDE é dominada por código assíncrono (requests LSP, I/O, análise em background). O .NET 11
(GA em novembro de 2026) traz Runtime Async: suspensão e retomada gerenciadas pelo runtime, com
menos overhead e call stacks reais no debugger.

## Decisão
- Todos os projetos em `net11.0`, com `<Features>runtime-async=on</Features>` no
  `Directory.Build.props`.
- O backend próprio (Fase 2+) será distribuído **self-contained** em .NET 11, para carregar o
  MSBuild de qualquer SDK do usuário com versão menor ou igual.

## Alternativas consideradas
- .NET 10 LTS — suporte mais longo, sem Runtime Async estável.

## Consequências
- .NET 11 é STS: migrar para o .NET 12 (LTS) quando sair.
- Runtime Async ainda está em evolução: medir ganhos em vez de assumir.
- Verificar o comportamento com NativeAOT e com o netcoredbg (Fase 1).
- O .NET 11 exige CPUs com conjuntos de instruções mais modernos.
- Regra de manutenção: o runtime do backend deve estar sempre na versão do SDK mais novo suportado.

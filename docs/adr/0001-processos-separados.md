# ADR-0001 — UI e inteligência de linguagem em processos separados

- **Status:** Aceita
- **Data:** 2026-12-20

## Contexto
Roslyn + MSBuild consomem muita memória e CPU, sofrem pausas de GC e podem travar ou cair ao
carregar projetos problemáticos. Se rodarem no processo da UI, a IDE congela.

## Decisão
A UI é um processo fino. Toda inteligência de linguagem roda em um processo servidor separado,
falando LSP (JSON-RPC sobre stdio), com extensões próprias prefixadas por `ide/` quando necessário.
O protocolo é o contrato principal do projeto e deve ser estável e versionado.

## Alternativas consideradas
- Roslyn dentro do processo da UI — mais simples, mas qualquer análise pesada trava a tela.

## Consequências
- A UI pode ser trocada no futuro (ex.: GPUI) sem tocar no engine.
- Crash do servidor não derruba a IDE; exige reinício automático e status visível.
- Toda operação vira assíncrona e precisa de cancelamento e controle de versão de documento.

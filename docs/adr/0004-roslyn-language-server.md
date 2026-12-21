# ADR-0004 — roslyn-language-server oficial como servidor inicial

- **Status:** Aceita
- **Data:** 2026-12-20

## Contexto
Escrever do zero completion, navegação, code fixes e diagnostics sobre o Roslyn levaria meses.
A Microsoft distribui o servidor LSP que alimenta a extensão C# e o C# Dev Kit.

## Decisão
Nas Fases 0 e 1, a inteligência de linguagem vem do `roslyn-language-server` oficial. O engine
próprio (Fase 2) roda ao lado, responsável pelo que o servidor oficial não oferece.

## Alternativas consideradas
- OmniSharp — legado, mais lento, depende de reflection em internals do Roslyn.
- Hospedar o Roslyn direto desde já — mais controle, muito mais trabalho antes de validar a UI.

## Consequências
- O servidor tem handshake fora do padrão LSP; precisamos acompanhar mudanças dele.
- Recursos internos do Roslyn chegam "de graça" sem usarmos APIs `internal`.

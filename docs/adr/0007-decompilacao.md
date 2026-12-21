# ADR-0007 — Decompilação com ICSharpCode.Decompiler e Source Link

- **Status:** Aceita
- **Data:** 2026-12-20

## Contexto
Go-to-definition em código de bibliotecas e inspeção de IL são recursos esperados (Rider, dotPeek).

## Decisão
- Antes de decompilar, buscar o fonte real via Source Link do PDB e servidores de símbolos
  (Microsoft, NuGet `.snupkg`).
- Sem fonte disponível, decompilar com **ICSharpCode.Decompiler** (motor do ILSpy, MIT), em
  modo somente leitura.
- Fase 3: visualização C# ↔ IL, Assembly Explorer e PDB gerado para depurar código decompilado.

## Consequências
- Exibir aviso de que decompilar assemblies de terceiros pode violar a licença deles.

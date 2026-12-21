# ADR-0002 — Avalonia + Semi.Avalonia, com NativeAOT na UI

- **Status:** Aceita
- **Data:** 2026-12-20

## Contexto
A UI precisa ser leve, cross-platform, bonita e, de preferência, escrita em .NET para manter uma
linguagem só no projeto.

## Decisão
- Shell em **Avalonia 12**, publicado com **NativeAOT**.
- Tema base **Semi.Avalonia**, porque tem temas para AvaloniaEdit, Dock, DataGrid e TreeDataGrid,
  as peças centrais de uma IDE. A identidade visual é feita sobrescrevendo tokens, não estilos soltos.
- Editor inicial: **AvaloniaEdit** com realce **TextMate**. Um editor desenhado direto com Skia
  pode substituí-lo depois, se as métricas pedirem.
- MVVM com **CommunityToolkit.Mvvm** (source generators, compatível com AOT).

## Alternativas consideradas
- Rust + GPUI — performance máxima, mas duas linguagens e curva alta. Reavaliar se a Fase 0 não
  atingir as metas.
- Tauri + Monaco / Electron — limite do webview e mais memória.

## Consequências
- Bindings compilados obrigatórios; reflection proibida na App.
- Pacotes de terceiros precisam ser verificados quanto a compatibilidade com AOT.

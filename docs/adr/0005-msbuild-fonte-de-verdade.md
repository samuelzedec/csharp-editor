# ADR-0005 — MSBuild é a fonte de verdade sobre projetos

- **Status:** Aceita
- **Data:** 2026-12-20

## Contexto
`Directory.Build.props`/`.targets`, `Directory.Packages.props` (CPM), `global.json`,
`NuGet.config`, `.editorconfig`, multi-targeting e source generators mudam como o código compila.
Se a IDE mostrar algo diferente do `dotnet build`, perde a confiança do usuário.

## Decisão
A IDE nunca interpreta arquivos de projeto por conta própria para decidir compilação. Toda
informação vem da avaliação e do design-time build do MSBuild (via servidor de linguagem).
Leitura direta desses arquivos só é permitida para **edição** (ex.: gerenciador NuGet), preservando
formatação, seguida de reavaliação pelo MSBuild.

## Consequências
- Restore é pré-requisito e precisa de estado visível na UI.
- Mudanças nesses arquivos disparam reavaliação dos projetos afetados.
- Toda fase tem teste de integração comparando a IDE com `dotnet build`.

# ADR-0011 — Tema de código, `.editorconfig` e comportamento de edição no AvaloniaEdit

- **Status:** Aceita (Fase 1A, 2026-12-21)
- **Data:** 2026-12-20

## Contexto
A Etapa 9 da Fase 0 pede um tema TextMate próprio, a precedência do `.editorconfig` sobre a
indentação do usuário (lido por uma biblioteca existente e compatível com AOT), Backspace que apaga
um nível de indentação, pontos de espaço em três modos e uma opção de ligaduras.

## Decisão
- **Tema:** `Theme/csharp-editor-dark.json`, recurso embutido, lido por um `IRegistryOptions` próprio
  (`EditorTheme`) que reaproveita as gramáticas do `TextMateSharp.Grammars`. A paleta, aprovada pelo
  usuário, vem do port MIT do Fleet Dark para VS Code (`StudioLambda/VSCodeThemes`); o mapeamento de
  escopos para C# é deste projeto. Licença registrada em `THIRD-PARTY-NOTICES.md`.
- **`.editorconfig`:** pacote `editorconfig` 0.18.0 (núcleo oficial `editorconfig-core-net`, MIT).
  Testado em publish NativeAOT sem warnings de trim. Só `indent_style`, `indent_size` e `tab_width`
  são usados, e a leitura roda fora da UI thread ao abrir o arquivo.
- **Backspace:** o binding de `EditingCommands.Backspace` do AvaloniaEdit é substituído por um
  próprio. O primeiro binding que casa com o comando consome a tecla mesmo sem marcar `Handled`, então
  o caso comum (seleção, caractere anterior, quebra de linha CRLF) é refeito com APIs públicas
  (`TextUtilities.GetNextCaretPosition`).
- **Espaços em branco:** `Always` usa `ShowSpaces`/`ShowTabs` do AvaloniaEdit; `Selection` é um
  `IBackgroundRenderer` próprio que desenha só nas linhas visíveis.

## Alternativas consideradas
- Ler `.editorconfig` com parser próprio: reinventa glob e precedência que a biblioteca oficial já cobre.
- Escrever a paleta do zero: a primeira versão "inspirada" foi rejeitada pelo usuário por não parecer o Fleet.
- Inserir um binding antes do original e cair nele quando não tratar: não funciona (ver acima).

## Consequências
- **Ligaduras não podem ser desligadas no AvaloniaEdit 12:** `VisualLineElementTextRunProperties` não
  repassa `FontFeatures`. A opção é salva e o painel avisa. Rever quando o AvaloniaEdit expuser isso.
- A gramática C# do TextMate não distingue declaração de chamada de método, nem campos de variáveis.
  O realce semântico (servidor) entra numa fase futura.
- Atualizar o AvaloniaEdit exige reconferir o binding de Backspace.
- **Fase 1A:** gramáticas que o `TextMateSharp.Grammars` não traz (HCL e Terraform) entram como
  recurso embutido (`Theme/Grammars/`, MPL-2.0, atribuição em `THIRD-PARTY-NOTICES.md`), e arquivos
  sem extensão (`Dockerfile`, `Makefile`) são mapeados pelo nome. A mensagem de origem da indentação
  aponta o `.editorconfig` mais próximo que define a regra.

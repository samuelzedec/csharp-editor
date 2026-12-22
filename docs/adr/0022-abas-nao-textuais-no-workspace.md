# ADR-0020 — Abas não textuais no workspace do editor

- **Status:** Aceita
- **Data:** 2026-12-22

## Contexto
As abas do workspace são todas `EditorDocumentViewModel`: um arquivo, um texto, um editor. A
[spec 07](../specs/07-banco-de-dados.md) pede abrir uma tabela do banco e um plano de execução como
abas, ao lado dos arquivos, como fazem o Rider e o DataGrip. Uma tabela não tem arquivo nem texto.

## Decisão
- As abas passam a ter um tipo comum, `WorkspaceTab`. `EditorDocumentViewModel` vira um caso dele, sem
  mudar o comportamento atual; as abas sem texto herdam de `ContentTab` (título, dica e ícone).
- O workspace ganha `Items` (todas as abas, na ordem da faixa) e `ActiveItem` (a aba selecionada).
  `Tabs` e `ActiveTab` continuam só com arquivos, para quem já usava não mudar: `ActiveTab` fica nulo
  quando a ativa é uma aba sem texto. `Show` abre ou reaproveita uma aba sem texto e `CloseItemAsync`
  fecha qualquer aba; fechar tudo fecha também as sem texto.
- Cada tipo de aba escolhe sua view por `DataTemplate` com `x:DataType`, sem reflection (AOT).
- Comandos que só fazem sentido em texto (salvar, desfazer, ir para linha) continuam olhando para a
  aba ativa como `EditorDocumentViewModel` e não fazem nada nas outras.
- Abas de banco não são restauradas como arquivos: a restauração do workspace continua só com arquivos.

## Alternativas consideradas
- **Tabela e plano no painel inferior:** simples, mas só uma tabela por vez e sem a navegação por
  abas que o resto da IDE tem.
- **Janela própria do banco:** separa o fluxo e duplica a faixa de abas.

## Consequências
- Mexe no editor, área do Samuel: a mudança fica isolada na faixa de abas e no workspace, com os
  testes atuais do editor valendo como rede.
- Outras abas não textuais (diagramas, resultados de teste) passam a ter onde morar.

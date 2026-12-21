# ADR-0009 — Sistema de comandos e keymaps

- **Status:** Aceita
- **Data:** 2026-12-20

## Contexto
Queremos atalhos ao nível do Rider, presets de outras IDEs, importação de keymaps (VS Code, Rider,
Visual Studio) e, depois, command palette. Se cada controle tratar teclas no próprio `KeyDown`,
nada disso é possível sem reescrever a UI.

## Decisão
- Toda ação da IDE é um **comando** registrado com id estável em inglês (`area.action`, ex.:
  `editor.goToDefinition`), título em pt-br e condição de disponibilidade.
- Atalhos ficam num **keymap** em JSON: gesto (com suporte a acordes) → id de comando, com
  **contexto** (`editorFocus`, `explorerFocus`, `welcome`). `Mod` representa `Cmd` no macOS e
  `Ctrl` nos demais sistemas.
- Keymap efetivo = preset (padrão estilo Rider) + sobrescritas do usuário.
- Importação (Fase 1) converte ids de ações externas para os nossos por **tabelas de mapeamento**
  versionadas no repositório, e mostra ao usuário o que não foi mapeado:
  - VS Code: `keybindings.json`;
  - Rider/IntelliJ: keymap `.xml` exportado das configurações;
  - Visual Studio: `.vssettings`.

## Alternativas consideradas
- Atalhos fixos no código — impede presets, importação e personalização.
- Reaproveitar o formato do VS Code como formato interno — prende o modelo de contexto ao dele.

## Consequências
- Ids de comando são contrato: renomear exige migração do keymap do usuário.
- A Fase 0 já nasce com o registro, mesmo sem tela de atalhos.
- Conflitos de atalho precisam ser detectados e exibidos (Fase 1).

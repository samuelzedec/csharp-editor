# Relatório — Fase 1D (Atalhos e barra lateral)

> Em andamento. Preenchido etapa por etapa. Spec: [`07-fase-1d-atalhos.md`](../specs/07-fase-1d-atalhos.md).

## E1 — Keymap do usuário

- **Arquivo:** `keymap.json` no diretório de dados do usuário, em formato próprio (ADR-0009, não o do
  VS Code): `preset`, `add` (tecla, comando, contexto) e `remove` (por comando; com `key`, só aquele
  atalho; com `when`, só naquele contexto). Aceita comentários e vírgula sobrando, porque é editado à
  mão.
- **Composição:** preset, menos as remoções, mais os acréscimos. Os atalhos do usuário vêm à frente,
  para serem os mostrados no menu e nas dicas. Tecla inválida, comando desconhecido e remoção que não
  acha nada são ignorados e listados; o resto do keymap continua valendo. JSON quebrado deixa só o
  preset, com aviso. Só existe o preset `rider` nesta etapa; nome desconhecido cai nele, com aviso.
- **Recarga:** o arquivo é vigiado e o keymap é recomposto fora da thread de UI 300 ms depois da
  última mudança. Menu, dicas da barra lateral e do painel Testes e o roteador de teclas passam a usar
  o keymap novo na hora. Os atalhos ignorados aparecem no aviso do editor (e na tela inicial, sem
  solução aberta) e, com detalhe, no log.
- **Comando `keymap.openUserFile`** ("Abrir keymap do usuário", no menu do app no macOS e em Arquivo
  nos demais): abre o `keymap.json` no editor, criando-o com um modelo comentado quando não existe.
  Precisa de solução aberta, porque o editor só aparece com uma.

Testes: composição (acrescentar, remover por comando, por tecla e por contexto; entradas inválidas),
arquivo ausente, JSON quebrado, preset desconhecido, recarga ao salvar, modelo criado uma vez só e o
fluxo no shell (abrir pelo comando, salvar, dicas e aviso atualizados).

Smoke no binário AOT com um `keymap.json` de rascunho: comentário e vírgula sobrando aceitos, comando
inexistente ignorado com aviso no log, remoção aplicada; salvar o arquivo com o app aberto recompôs
o keymap em menos de um segundo. Suíte completa: 926 testes; AOT sem warnings de IL.

## E2 — Presets

- **Arquivos:** `common.json` (igual em todos: Enter e Esc por contexto, salvar, desfazer, área de
  transferência, terminal e Claude) mais um arquivo por preset: `rider.json` (o keymap padrão de
  antes, sem nenhuma tecla mudada), `vscode.json` e `visualstudio.json`. Os atalhos do preset vêm à
  frente dos comuns.
- **Variante de macOS:** cada atalho pode ter `mac` ao lado de `key`. Sem tecla para o sistema, o
  atalho não existe nele (ex.: sair no VS Code só tem atalho no macOS). O Visual Studio não tem versão
  para Mac, e lá `Mod` vira `Cmd`. O mesmo campo vale no `keymap.json` do usuário.
- **Fonte das teclas:** só entrou atalho confirmado na documentação oficial, lida em 2026-12-22:
  - VS Code: `code.visualstudio.com/docs/reference/default-keybindings`. A página não lista testes,
    renomear e apagar no explorer, novo e dividir terminal, nem abrir pasta; esses ficaram sem atalho.
  - Visual Studio (perfil Geral): `learn.microsoft.com/visualstudio/ide/default-keyboard-shortcuts-in-visual-studio`.
    Sem atalho confirmado: abrir pasta, configurações, terminal, renomear no Solution Explorer,
    executar falhados e selecionados.
- **Tecla nova:** `\` (`Backslash`), para o `Ctrl+\, E` da Lista de Erros do Visual Studio.
- **Escolher:** seção **Atalhos** nas configurações, com o preset e o caminho do `keymap.json`. A
  escolha grava só o campo `preset` do arquivo, editando o texto para não perder comentários, e vale na
  hora. O seletor relê o preset ao abrir, porque o arquivo pode ter mudado à mão.
- **Conflitos:** atalho do usuário com a mesma tecla e o mesmo contexto de outro comando do preset
  continua valendo (o do usuário vem antes) e aparece no aviso como conflito. O aviso do keymap passou
  a dizer "aviso(s)", porque não lista só atalhos ignorados.

Testes: cada preset nos dois sistemas (tecla válida, só comandos existentes, sem tecla repetida no
mesmo contexto), teclas documentadas inclusive acordes e variante de macOS, `Ctrl+C` no terminal
continua do terminal, conflito avisado, edição do preset no texto e troca pelas configurações que
sobrevive a reabrir.

Smoke no binário AOT: `keymap.json` com preset `vscode` carregou 46 atalhos; trocado para
`visualstudio` com o app aberto, recompôs com 50, sem problemas. A seção Atalhos não foi vista na
tela (a ferramenta de clique não alcança a IDE). Suíte completa: 938 testes; AOT sem warnings de IL.

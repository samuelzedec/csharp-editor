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

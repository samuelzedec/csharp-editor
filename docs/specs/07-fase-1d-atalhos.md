# 07 — Fase 1D: Atalhos estilo Rider, importação de keymap e barra lateral

> **Status:** aprovada pelo autor em 2026-12-22.

## Objetivo

Quem vem do Rider, do VS Code ou do Visual Studio se sente em casa: escolhe um preset ou importa o
keymap que já usa, ajusta atalhos num editor com detecção de conflitos e acha qualquer ação pela
command palette. A barra lateral passa a aceitar reordenar os ícones arrastando.

Origem: seção "Atalhos e keymaps — Fase 1D" de [`backlog.md`](backlog.md) e pedido do autor de
2026-12-22 (importador de keymap e reordenar ícones da barra lateral).
ADRs que valem para esta fase: 0002, 0009.

## Estado atual (ponto de partida)

- Registro de comandos com id estável e keymap padrão estilo Rider em JSON embutido
  (`Features/Commands/Keymaps/default.json`), com contextos de foco e acordes (ADR-0009).
- Não existe keymap do usuário: o efetivo é só o padrão.
- Barra lateral com dois grupos fixos (Explorer em cima; Problemas, Terminal, Testes e Claude
  embaixo), montada em código.

## Entregas

### E1 — Keymap do usuário

- Keymap efetivo = **preset** + **sobrescritas do usuário** (ADR-0009).
- Sobrescritas em `keymap.json` no diretório de dados do usuário, `System.Text.Json`
  source-generated e gravação atômica, como as configurações:
  - preset escolhido;
  - atalhos acrescentados (tecla, comando, contexto);
  - atalhos removidos do preset.
- Recarrega ao salvar o arquivo à mão; atalho inválido é ignorado e listado no aviso, sem derrubar
  o keymap inteiro (como hoje no padrão).

### E2 — Presets

- **Rider** (padrão, o atual), **VS Code** e **Visual Studio**, como JSON embutido, com a variante
  de macOS de cada um (`Mod` resolve para `Cmd`; teclas que diferem no Mac ficam explícitas).
- Trocar de preset mantém as sobrescritas do usuário e mostra as que passaram a conflitar.
- Cada preset cobre os comandos que existem hoje. Comando sem atalho num preset aparece no editor de
  atalhos como "sem atalho", não é erro.

### E3 — Importar keymap de outra IDE

Converter por **tabelas de mapeamento** versionadas no repositório (id externo → nosso comando;
contexto externo → nosso contexto), como o ADR-0009 prevê. Cada importação:

- parte do preset equivalente (VS Code → preset VS Code, Rider → Rider, Visual Studio → Visual
  Studio) e grava só as diferenças como sobrescritas do usuário;
- mostra antes de aplicar um **relatório**: atalhos mapeados, não mapeados (ação sem equivalente),
  ignorados (tecla inválida) e conflitos; o usuário confirma ou cancela;
- não altera nada se for cancelada.

Formatos:

- **VS Code:** `keybindings.json` (JSON com comentários e vírgula sobrando), entradas `key`,
  `command`, `when` e remoções `-comando`. `when` é mapeado só nos contextos que temos
  (`editorTextFocus` → `editorFocus`, `terminalFocus` → `terminalFocus`…); expressão que não dá
  para mapear vai para "não mapeados".
- **Rider/IntelliJ:** keymap `.xml` (`<keymap parent="…">` com `<action id>` e
  `<keyboard-shortcut first-keystroke second-keystroke>`). O arquivo só traz as diferenças do keymap
  pai; o pai define o preset de partida.
- **Visual Studio:** `.vssettings` exportado (`UserShortcuts` com `Shortcut` e `RemoveShortcut`,
  `Scope`), também só com as diferenças do esquema.

Entrada aceita (revisão de 2026-12-22):

- arquivo escolhido pelo usuário: `keybindings.json`, keymap `.xml`, `.vssettings`, ou o **`.zip` do
  "Export Settings"** do Rider/IntelliJ (ler `keymaps/*.xml` de dentro do zip);
- **detecção automática** das IDEs instaladas, oferecida como "Importar do Rider/VS Code encontrado":
  `keybindings.json` na pasta de usuário do VS Code e keymaps nas pastas de configuração da JetBrains
  (`<config>/JetBrains/<Produto><versão>/keymaps`), por sistema operacional. Só leitura; nada é
  alterado nas outras IDEs.

**Modificadores entre sistemas:** keymap cujo pai é de Windows/Linux (ex.: `$default`, `Visual Studio`,
ou um `keybindings.json` feito no Windows) importado no macOS oferece converter `Ctrl` → `Cmd` (`Mod`),
com prévia no relatório. Atalhos **reservados pelo sistema** (no macOS: `Cmd+Q`, `Cmd+H`, `Cmd+Tab`,
`Cmd+Space`, `Ctrl+←/→` do Mission Control) nunca são aplicados; aparecem no relatório como
"reservado pelo sistema".

Amostras de cada formato (inclusive um `.zip` de export) ficam em `tests/` como fixtures, com o
resultado esperado do mapeamento.

### E4 — Editor de atalhos

Seção **Atalhos** nas configurações:

- lista de comandos com título, id, atalhos e contexto; busca por texto e por **tecla pressionada**
  (modo gravar);
- acrescentar, remover e restaurar o atalho do preset; gravar acorde (duas teclas);
- **conflitos:** mesma tecla no mesmo contexto, ou tecla que é começo de um acorde; mostrados na
  linha e num filtro "só conflitos", com as opções manter os dois (vale o de contexto mais
  específico), substituir ou cancelar;
- tudo grava nas sobrescritas do usuário (E1).

### E5 — Command palette e Search Everywhere

- **Command palette** (`Mod+Shift+P`): busca aproximada pelo título dos comandos registrados;
  mostra atalho e se está disponível agora; executa pelo registro; recentes no topo.
- **Search Everywhere** (`Shift` duas vezes, como no Rider), com abas **Tudo**, **Arquivos**,
  **Símbolos** e **Ações**:
  - arquivos da solução aberta (mesma fonte do explorer);
  - símbolos pelo `workspace/symbol` do servidor de linguagem, cancelando o pedido anterior a cada
    tecla (ADR-0001: nada de Roslyn na UI);
  - ações = a command palette.
- O duplo `Shift` é detectado pelo roteador de teclas (ADR-0009), não por `KeyDown` em controle.
- **Arquivos recentes** (`Mod+E`, como no Rider): lista dos arquivos abertos recentemente na solução,
  com busca; reaproveita a mesma janela flutuante da palette.

### E6 — Barra lateral reordenável

Pedido do autor: puxar um ícone para cima ou para baixo, principalmente no grupo do canto inferior
esquerdo (Problemas, Terminal, Testes, Claude).

- Arrastar um ícone muda a posição dele no grupo e também entre os grupos de cima e de baixo.
- Indicador de onde o ícone vai cair durante o arrasto; `Esc` cancela.
- Ordem salva em `layout.json` e restaurada ao abrir; ícone de ferramenta nova (de uma fase futura)
  entra no fim do grupo padrão dele.
- Ação "Restaurar ordem padrão" no menu de contexto da barra.

## Critérios de aceite

- [ ] `dotnet format --verify-no-changes`, `dotnet build` e `dotnet test` verdes, zero warnings.
- [ ] Publish NativeAOT sem warnings de trim/AOT.
- [ ] Trocar para o preset VS Code muda os atalhos na hora (menu, tooltips e roteador), e a escolha
      sobrevive a reabrir a IDE.
- [ ] Importar um `keybindings.json`, um keymap do Rider e um `.vssettings` reais mostra o relatório
      e, confirmado, os atalhos importados funcionam; cancelado, nada muda.
- [ ] O editor de atalhos acha um comando pela tecla pressionada e aponta conflito ao gravar uma
      tecla já usada no mesmo contexto.
- [ ] `Mod+Shift+P` executa qualquer comando pelo título; duplo `Shift` acha arquivo, classe e
      ação, e a UI não trava enquanto digita.
- [ ] Arrastar o ícone do Terminal para cima do de Problemas muda a ordem, que se mantém ao
      reabrir.
- [ ] Nenhum atalho novo rouba tecla do terminal (teste de cobertura sobre o keymap).

## Fora de escopo

Exportar para o formato de outra IDE, sincronizar keymap entre máquinas, emulação de Vim/Emacs,
macros, atalhos por solução, esconder ícones da barra lateral ou mudar a barra de lado, Search
Everywhere em texto do conteúdo dos arquivos (busca em arquivos é outra entrega). Ver
[`backlog.md`](backlog.md).

## Perguntas para o autor

1. ~~Quais ícones são arrastáveis?~~ **Autor (2026-12-22):** os do **canto inferior esquerdo**, ou
   seja, o grupo de baixo da barra lateral esquerda (Problemas, Terminal, Testes, Claude). O E6
   vale para os dois grupos, mas o critério de aceite principal é esse grupo.
2. ~~A importação do Rider deve aceitar também o `.zip`?~~ **Revisão:** sim, `.xml`, `.zip` e
   detecção automática (E3).
3. ~~O preset Visual Studio segue "Geral" ou "Visual C#"?~~ **Revisão (confirmar):** o esquema
   **Padrão ("Geral")**, que é o que a maioria usa hoje; o "Visual C#" é legado.

## Ordem de implementação

Cada etapa termina com `dotnet format`, build sem warnings, testes verdes, publish AOT e commit.

1. **Keymap do usuário** (E1).
2. **Presets** (E2).
3. **Importar keymap** (E3): VS Code, depois Rider, depois Visual Studio, cada um com fixtures.
4. **Editor de atalhos** (E4).
5. **Command palette e Search Everywhere** (E5).
6. **Barra lateral reordenável** (E6).
7. **Relatório** em `docs/reports/fase-1d.md`: o que foi feito, divergências, recomendações.

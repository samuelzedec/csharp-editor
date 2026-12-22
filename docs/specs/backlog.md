# Backlog aprovado

Funcionalidades já desejadas para fases futuras. Não implementar antes da fase indicada; cada uma
vira spec detalhada quando a fase chegar.

## Terminal integrado — Fase 1C

A Fase 0 só abre o terminal externo do sistema na pasta certa. Na Fase 1:

- Aberto pelo botão Terminal da barra lateral (`Alt+F12`, como no Rider), no painel inferior.
- Abas e divisões, shell padrão do sistema, diretório inicial na raiz da solução.
- Caminhos de arquivo e erros de build (`Arquivo.cs(12,5)`) clicáveis, abrindo no editor.
- PTY nativo: `forkpty` no macOS/Linux, ConPTY no Windows. Avaliar bibliotecas MIT existentes antes
  de escrever do zero (compatibilidade com AOT é requisito).
- Emulação VT/xterm: avaliar bibliotecas MIT (ex.: XtermSharp) versus parser próprio; renderização
  no mesmo estilo e fonte do editor.
- Levantamento de 2026-12-21 (nuget.org): `Porta.Pty` 2.2.6 é o PTY multiplataforma mais usado
  (~470 mil downloads); `XtermSharp.Net.Avalonia` 0.2.9 existe, mas tem ~900 downloads e versão 0.x.
  Começar a fase por um spike de AOT com o `Porta.Pty` e pela decisão entre o emulador pronto e um
  próprio (ADR).

## Conexões SSH salvas — depois do terminal integrado (fase a definir)

- Perfis com nome, host, porta, usuário, caminho da chave, pasta inicial e cor/etiqueta.
- Importar hosts do `~/.ssh/config`.
- Conectar abre uma aba de terminal executando o `ssh` do sistema, respeitando `ssh-agent`,
  `~/.ssh/config` e `known_hosts`.
- **Nunca salvar senha ou passphrase em arquivo.** Usar `ssh-agent` ou o cofre do sistema
  (Keychain no macOS, Credential Manager no Windows, libsecret no Linux).
- Futuro: abrir solução remota (ver arquivos e editar via SSH) — avaliar só depois do terminal estável.

## Atalhos e keymaps — Fase 1D

- Editor de atalhos: busca por comando e por tecla pressionada, detecção e resolução de conflitos.
- Presets: Rider/ReSharper (padrão), Visual Studio, VS Code.
- Importar keymap de outra IDE (ADR-0009): VS Code `keybindings.json`, Rider/IntelliJ `.xml`,
  Visual Studio `.vssettings`, com relatório do que não foi mapeado.
- Command palette (`Mod+Shift+P`) e "Search Everywhere" com duplo `Shift`, como no Rider.

## Testes estilo Rider — Fase 1B

- Ícones de executar na margem do editor em classes e métodos de teste, mostrando o resultado da
  última execução (passou, falhou, não executado), com menu Executar / Depurar.
- Painel **Testes** na barra lateral: árvore projeto → namespace → classe → teste, casos de `Theory`
  como filhos, busca, filtros (falhou, passou, ignorado) e por trait (ex.: `Category=Success`),
  duração, saída padrão, mensagem e stack trace com linhas clicáveis.
- Ações: executar tudo, executar selecionados, executar falhados, executar o teste do cursor,
  cancelar, repetir última execução. Depurar teste depende do debugger (1E).
- Frameworks: xUnit v2/v3, NUnit, MSTest, em duas plataformas de execução:
  - **Microsoft.Testing.Platform** (o padrão do autor): integrar pelo modo servidor para IDEs da
    plataforma (JSON-RPC), em vez de interpretar a saída de texto. Confirmar o protocolo na
    documentação e no código da extensão C# antes de implementar.
  - **VSTest**: `Microsoft.TestPlatform.TranslationLayer` (vstest.console em modo de design), como
    Visual Studio e Rider.
  - Fallback: `dotnet test` com relatório TRX.
- Descoberta vem do runner, não de regex. Antes do primeiro build, a margem usa os símbolos do
  Roslyn (atributos `[Fact]`, `[Theory]`, `[Test]`, `[TestMethod]`) como pista, corrigida pelo runner.
- Nome exibido respeita `DisplayName`.

## Configurações — Fase 1

A Fase 0 entrega um painel básico (indentação, espaços em branco, fonte). Na Fase 1:

- Configurações por solução (`.csharp-editor/settings.json`) além das do usuário, recarregadas ao salvar.
- Painel gerado a partir de um schema, com busca e seções (Editor, Aparência, Atalhos, Terminal, SSH).
- Detectar indentação de arquivos sem `.editorconfig` (o que já predomina no arquivo).

## Tema e realce — Fase 1

- Semantic tokens do Roslyn por cima do TextMate, para diferenciar tipos, métodos, campos, parâmetros
  e variáveis locais (boa parte do visual estilo Fleet depende disso).
- Tema claro equivalente ao escuro.
- Espaços em branco: modo `Boundary` (só início e fim de linha), além de `Off`/`Always`/`Selection`.

## Explorer de solução fiel ao MSBuild — Fase 2

- Conteúdo de cada projeto vindo da avaliação do MSBuild (backend próprio): itens linkados,
  `Compile Remove`/`Include`, arquivos gerados, `DependentUpon`.
- Nó **Dependencies**: pacotes NuGet (com versão efetiva do CPM), referências de projeto,
  frameworks e analyzers/source generators.
- Ações do Rider no modo Solução: adicionar projeto, adicionar referência, "Show in File System".

## Tela inicial — Fase 1

- Fixar soluções, agrupar por pasta, clonar repositório git, mostrar branch atual de cada solução.

## Barra de execução — Fase 1E

Detalhada em [`08-fase-1e-executar-depurar.md`](08-fase-1e-executar-depurar.md) (E1).

Pedido do autor durante a Fase 1C (2026-12-21):

- Botões de executar, depurar (e parar) no canto superior direito, onde hoje fica a engrenagem de
  configurações, com a escolha do projeto/configuração de execução ao lado, como no Rider.
- A engrenagem de configurações desce para a barra lateral, logo abaixo do botão do terminal.

## Comentários de documentação renderizados — fase a definir

Pedido do autor durante a Fase 1B (2026-12-22):

- Mostrar os comentários XML (`/// <summary>`, `<param>`, `<returns>`, `<see cref>`) já formatados
  dentro do editor, no lugar do texto cru, como o "Render doc comments" do Rider. O texto cru volta
  ao editar ou com um atalho para alternar.

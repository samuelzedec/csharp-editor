# Backlog aprovado

Funcionalidades já desejadas para fases futuras. Não implementar antes da fase indicada; cada uma
vira spec detalhada quando a fase chegar.

## Terminal integrado — Fase 1

A Fase 0 só abre o terminal externo do sistema na pasta certa. Na Fase 1:

- Abas e divisões, shell padrão do sistema, diretório inicial na raiz da solução.
- Caminhos de arquivo e erros de build (`Arquivo.cs(12,5)`) clicáveis, abrindo no editor.
- PTY nativo: `forkpty` no macOS/Linux, ConPTY no Windows. Avaliar bibliotecas MIT existentes antes
  de escrever do zero (compatibilidade com AOT é requisito).
- Emulação VT/xterm: avaliar bibliotecas MIT (ex.: XtermSharp) versus parser próprio; renderização
  no mesmo estilo e fonte do editor.

## Conexões SSH salvas — Fase 1/2

- Perfis com nome, host, porta, usuário, caminho da chave, pasta inicial e cor/etiqueta.
- Importar hosts do `~/.ssh/config`.
- Conectar abre uma aba de terminal executando o `ssh` do sistema, respeitando `ssh-agent`,
  `~/.ssh/config` e `known_hosts`.
- **Nunca salvar senha ou passphrase em arquivo.** Usar `ssh-agent` ou o cofre do sistema
  (Keychain no macOS, Credential Manager no Windows, libsecret no Linux).
- Futuro: abrir solução remota (ver arquivos e editar via SSH) — avaliar só depois do terminal estável.

## Atalhos e keymaps — Fase 1

- Editor de atalhos: busca por comando e por tecla pressionada, detecção e resolução de conflitos.
- Presets: Rider/ReSharper (padrão), Visual Studio, VS Code.
- Importar keymap de outra IDE (ADR-0009): VS Code `keybindings.json`, Rider/IntelliJ `.xml`,
  Visual Studio `.vssettings`, com relatório do que não foi mapeado.
- Command palette (`Mod+Shift+P`) e "Search Everywhere" com duplo `Shift`, como no Rider.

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

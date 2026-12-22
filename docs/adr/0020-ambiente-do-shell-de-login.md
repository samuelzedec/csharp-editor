# ADR-0020 — Adotar o ambiente do shell de login ao abrir fora do terminal

- **Status:** Aceita
- **Data:** 2026-12-22

## Contexto
Aberto pelo Finder (ou pelo menu de apps no Linux), o app herda um `PATH` mínimo
(`/usr/bin:/bin:/usr/sbin:/sbin`). O `dotnet` fica fora dele, e o servidor Roslyn, o runner de testes
e o MSBuild não sobem: a janela abre, mas nenhuma solução carrega. O mesmo vale para o que o usuário
configura no perfil do shell (`DOTNET_ROOT`, Homebrew, gerenciadores de versão). Pelo terminal tudo
funciona, porque o app herda o ambiente do shell.

## Decisão
Na inicialização, fora da thread de UI, o app roda uma vez o shell do usuário (`$SHELL`, ou `/bin/zsh`
no macOS) com `-l -i -c` e lê o ambiente com `env -0` entre marcadores (`ShellEnvironment`):
- o `PATH` do shell substitui o do processo; as demais variáveis só entram se o processo não as tem;
- `PWD`, `OLDPWD`, `SHLVL` e `_` são ignoradas;
- limite de 10 s; em falha, registra aviso e segue com o ambiente herdado;
- não roda no Windows nem quando o app foi aberto por um terminal (variável `TERM` presente);
- a abertura da solução espera essa leitura; a janela e a tela inicial não.

## Alternativas consideradas
- Localizador só para o `dotnet` (`DOTNET_ROOT`, `PATH`, pastas padrão) — previsível, mas não cobre o
  resto do perfil do usuário, e cada ferramenta nova precisaria do seu.
- Ler os arquivos de perfil (`.zprofile`, `.zshrc`) sem rodar o shell — não reproduz o que o shell
  faz de verdade.

## Consequências
- Mesma solução de VS Code e Rider no macOS; resolve `dotnet`, `git` e ferramentas do perfil de uma vez.
- Os scripts do perfil do usuário rodam uma vez por abertura, em segundo plano (cerca de 300 ms aqui).
- Perfil que trava ou demora mais de 10 s fica sem o ambiente; o log registra.

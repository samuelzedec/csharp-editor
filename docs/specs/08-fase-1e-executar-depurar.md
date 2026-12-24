# 08 — Fase 1E: Executar, depurar e decompilar

> **Status:** aprovada pelo autor em 2026-12-22.

## Objetivo

Usar a IDE no dia a dia sem voltar para outra: compilar e executar o projeto, depurar com
breakpoints (inclusive testes) e ir para a definição de código de bibliotecas. O git básico saiu
desta fase na revisão de 2026-12-22 e virou a Fase 1G ([`10-fase-1g-git.md`](10-fase-1g-git.md)),
que é independente e pode andar em paralelo.

Gate de saída (roadmap): o autor usa a IDE no dia a dia?

Origem: roadmap em [`00-visao.md`](00-visao.md), seção "Barra de execução — Fase 1E" de
[`backlog.md`](backlog.md) e o **Depurar** desabilitado da 1B.
ADRs que valem para esta fase: 0001, 0005, 0006, 0007, 0008, 0009, 0014, 0017, 0019, 0020
(o programa executado e o debugger herdam o ambiente do shell de login).

## Entregas

### E0 — Spike do debugger (decisão antes do código)

Provar, com um protótipo fora do repositório contra `samples/`, que o **netcoredbg** (ADR-0006)
atende:

- binário para **osx-arm64**, osx-x64, win-x64 e linux-x64 (se não houver para algum, medir o
  plano B **SharpDbg**);
- Debug Adapter Protocol: iniciar e anexar, breakpoints (simples e condicionais), step over/into/out,
  pilha de chamadas, variáveis locais, avaliação de expressão, parar em exceção;
- programa com `runtime-async=on` (.NET 11): pilha e step em métodos async legíveis;
- depurar um teste: MTP (processo de teste iniciado pelo runner da 1B) e VSTest;
- licença (MIT, aviso em `THIRD-PARTY-NOTICES.md`).

**Distribuição (revisão):** o netcoredbg vai **dentro do pacote** do app (`.app` no macOS, ADR-0019),
assinado junto com ele. Baixar sob demanda deixaria um binário com quarentena que o Gatekeeper mata,
o mesmo problema que a ADR-0019 resolveu para a própria IDE. O spike mede o tamanho que isso acrescenta.

Saída: resultado no relatório e **ADR** com a escolha, o formato do cliente DAP (DAP não é
JSON-RPC: só o enquadramento `Content-Length` é igual ao da ADR-0008) e onde o código fica
(projeto novo `Csharp.Editor.Debugging`, sem UI, se o spike confirmar). Parar para decisão do autor.

**Resultado (2026-12-23):** o netcoredbg falha no step sobre `await` com runtime-async; a escolha virou
o **SharpDbg** ([ADR-0025](../adr/0025-debugger-sharpdbg.md)). Detalhes no relatório da fase.

### E1 — Configurações de execução e barra de execução

- Projetos executáveis da solução descobertos pelo MSBuild (`OutputType`, `IsTestProject`,
  `TargetFramework(s)`; ADR-0005), reaproveitando a consulta ao MSBuild que o `Csharp.Editor.Testing`
  já faz na 1B (ex.: `dotnet msbuild -getProperty`), sem ler o `.csproj`. Projeto multi-target ganha
  escolha de framework no seletor. Os perfis do `Properties/launchSettings.json` de cada projeto (argumentos,
  variáveis de ambiente, URL, perfil `Project`).
- **Barra de execução** no canto superior direito, onde hoje fica a engrenagem (backlog): escolha de
  projeto/perfil, botões **Executar**, **Depurar** e **Parar**. A engrenagem desce para a barra
  lateral, logo abaixo do Terminal.
- Última escolha salva por solução.

### E2 — Compilar e executar

- **Compilar** solução ou projeto com `dotnet build`, progresso na status bar, cancelável.
- Erros e avisos do build no painel **Problemas**, separados dos do servidor de linguagem, inclusive
  os `NU*` de restore e auditoria (ex.: `NU1903`), com clique abrindo o arquivo.
- A mesma fonte "Build" recebe a saída do build que o runner de testes faz antes de executar
  (recomendação 1 do relatório da 1B): hoje esses erros só aparecem no aviso do painel Testes.
- **Executar** abre a saída numa aba do painel **Executar**, num PTY (ADR-0014) para manter cores e
  aceitar entrada; links de arquivo clicáveis como no terminal. **Parar** encerra a árvore de
  processos; **Repetir** executa de novo.
- Comandos com id e atalho no keymap: `run.build`, `run.start`, `run.debug`, `run.stop`, `run.rerun`.

### E3 — Depurar

- **Breakpoints** na margem do editor (clique e comando), condicionais, habilitar/desabilitar,
  painel com a lista; presos ao texto com âncora, como os marcadores da 1B; salvos por solução no
  diretório de dados do usuário (não no repositório da solução).
- Sessão: pausa na linha com destaque; **continuar**, **step over**, **step into**, **step out**,
  **parar**; atalhos estilo Rider no keymap.
- Painel **Depurar** no painel inferior: pilha de chamadas por thread (clique navega), variáveis
  locais com expansão preguiçosa, expressões observadas, saída do programa e do debugger; parar em
  exceção não tratada mostrando tipo, mensagem e onde.
- **Depurar teste** pela margem e pelo painel Testes (habilita o item desabilitado da 1B).
- Tudo fora da UI thread; atualizações via `Dispatcher.UIThread.Post`.

### E4 — Ir para definição em bibliotecas

- Go-to-definition num símbolo de pacote ou do framework abre o código em aba **somente leitura**,
  marcada como externa.
- Ordem (ADR-0007): fonte real pelo Source Link do PDB; sem ele, código decompilado.
- **Começar pelo servidor de linguagem:** a extensão C# do VS Code navega para fonte decompilado e
  Source Link pelo próprio Roslyn, ligado por opções de configuração. Conferir no código do
  `vscode-csharp` quais opções o `workspace/configuration` precisa responder e como o servidor devolve
  o documento (arquivo temporário ou URI própria). Se funcionar, **não** embutir o
  ICSharpCode.Decompiler na App (ADR-0001). Só se não funcionar, propor alternativa e ADR.
- Aviso de que decompilar código de terceiros pode violar a licença deles.

## Critérios de aceite

- [ ] `dotnet format --verify-no-changes`, `dotnet build` e `dotnet test` verdes, zero warnings.
- [ ] Publish NativeAOT sem warnings de trim/AOT, com o debugger funcionando no binário AOT.
- [ ] Escolher um projeto web da amostra, executar, ver a saída colorida, parar.
- [ ] Erro de build e `NU1903` aparecem em Problemas e abrem o arquivo ao clicar.
- [ ] Breakpoint numa linha de um método async para; step over, pilha e variáveis corretas.
- [ ] Depurar um teste xUnit v3 (MTP) e um em VSTest pela margem.
- [ ] Go-to-definition em `List<T>` abre fonte (Source Link) ou decompilado, somente leitura.
- [ ] A UI não trava durante build, execução ou sessão de depuração.

## Fora de escopo

Edit and Continue e Hot Reload, valores inline durante a depuração e visualização C# ↔ IL (Fase 3),
depurar processo remoto ou em container, anexar a processo arbitrário, compound launch (vários
projetos juntos), perfis de publish. Git: ver Fase 1G.

## Perguntas para o autor

1. ~~Saída de Executar em painel próprio ou aba do Terminal?~~ **Revisão (confirmar):** painel
   próprio **Executar**, como o Run do Rider, com o PTY por baixo.
2. ~~netcoredbg junto do pacote ou baixado?~~ **Revisão:** junto do pacote, assinado (ver E0).
3. ~~Git nesta fase?~~ **Revisão:** fase própria, 1G.

## Ordem de implementação

Cada etapa termina com `dotnet format`, build sem warnings, testes verdes, publish AOT e commit.

1. **Spike do debugger** (E0) + ADR. Parar para decisão do autor.
2. **Configurações e barra de execução** (E1).
3. **Compilar e executar** (E2), com amostra executável em `samples/` (console e web).
4. **Depurar** (E3): cliente DAP sem UI com testes de integração contra `samples/`, depois a UI,
   depois depurar teste.
5. **Ir para definição em bibliotecas** (E4).
6. **Relatório** em `docs/reports/fase-1e.md`: o que foi feito, divergências, recomendações.

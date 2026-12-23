# 00 — Visão do produto

## O que é

Uma IDE para .NET que **abre rápido, consome pouca memória e entende o ecossistema .NET** melhor
que um editor genérico. Leve como o Zed, inteligente como o Rider no que importa para quem trabalha
com ASP.NET Core, EF Core, DI, mensageria e Clean Architecture/DDD.

## Por que alguém trocaria de ferramenta

"Rider mais leve" não basta — a JetBrains descontinuou o Fleet em dezembro de 2025 justamente por
não oferecer motivo forte para sair do Rider/IntelliJ. O diferencial precisa ser concreto:

1. **Leveza mensurável:** janela visível em menos de 1 s, digitação sem engasgo, pouca RAM na UI.
2. **Fidelidade ao compilador:** o que a IDE mostra é exatamente o que `dotnet build` faz —
   respeitando `Directory.Build.props`, CPM, `global.json`, `.editorconfig`.
3. **Inteligência de ecossistema:** navegar rota ↔ endpoint, request ↔ handler, mensagem ↔ consumer,
   `appsettings` ↔ `IOptions<T>`; inspeções de arquitetura, DI e EF Core.

## Princípios

- **Não reescrever o compilador.** O Roslyn é o modelo semântico; o valor está no que vem por cima.
- **UI fina, backend fora do processo.** A UI nunca congela por causa de análise.
- **Medir antes de afirmar.** Toda fase registra métricas de startup, latência e memória.
- **Escopo pequeno, bem feito.** Só C# até a Fase 3.

## Roadmap

Cada fase só começa quando o *gate* da anterior passa. Só a fase atual tem spec detalhada; as
próximas são escritas quando chegarmos nelas, com o que aprendemos.

| Fase | Objetivo | Gate de saída |
| --- | --- | --- |
| 0 — Spike | Avalonia + roslyn-language-server: abrir solução, realce, diagnostics, completion, hover, definição | As metas de startup e latência são atingíveis? |
| 1A — Polimento | Menu, barra lateral, fechar solução, erros no explorer, formatar, `Alt+Enter`, rename, visualizador de Markdown | Editar e navegar sem sair da IDE |
| 1C — Terminal | Terminal integrado com abas e divisões, ajustes de layout (antes da 1B, por decisão do autor) | Não precisar do terminal externo |
| 1B — Testes | Painel de testes e execução pela margem, estilo Rider (xUnit, NUnit, MSTest; MTP e VSTest) | Rodar e depurar falhas sem terminal |
| 1D — Atalhos | Presets e importação de keymap (Rider, VS Code, Visual Studio), editor de atalhos, command palette | Quem vem de outra IDE se sente em casa |
| 1E — Executar e depurar | Barra de execução, build/run, debugger (netcoredbg), depurar testes, decompilação em go-to-definition | O autor usa a IDE no dia a dia? |
| 1F — Pacotes NuGet | Instalados, busca, instalar/atualizar/remover com CPM, vulnerabilidades (antecipado da Fase 2) | Gerenciar pacotes sem terminal |
| 1G — Git básico | Status no explorer e na margem, commit, branches, pull/push (pode andar em paralelo à 1E) | Commitar sem sair da IDE |
| 2 — Engine próprio | Backend próprio com índice persistente, find usages rápido, análise da solução, nó Dependencies fiel ao MSBuild | Find usages mais rápido que o do servidor oficial |
| 3 — Diferencial | Inspeções de arquitetura, DI, EF Core e mensageria; valores inline no debug; IL ↔ C#; Assembly Explorer | Usuários beta trocariam de IDE por isso? |
| 4 — Plataforma | API de plugins out-of-process; IA usando o índice semântico como contexto | Produto aberto a extensões de terceiros |

**Trilha paralela — Claude integrado** ([spec](06-claude-integrado.md)): conversa com o Claude Code, diff no
editor, contexto do Roslyn e o Claude Code numa aba do terminal da 1C. Antecipa parte da Fase 4 para uso dos autores.

**Trilha paralela — Banco de dados** ([spec](07-banco-de-dados.md)): conexões, objetos, dados, console SQL e
plano em Oracle e PostgreSQL, no Windows, macOS e Linux, com o Claude enxergando o schema. Servidor de
dados próprio fora do processo da UI (ADR-0021).

## Fora do produto (por enquanto)

- Razor, XAML, F#, Blazor como linguagens de primeira classe
- Fork do VS Code ou qualquer base Electron
- Suporte a .NET Framework / projetos não SDK-style

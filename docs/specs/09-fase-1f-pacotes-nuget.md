# 09 — Fase 1F: Pacotes NuGet

> **Status:** aprovada pelo autor em 2026-12-22.

## Objetivo

Buscar, instalar, atualizar e remover pacotes NuGet sem sair da IDE, como o gerenciador do Rider:
ver o que cada projeto usa, o que está desatualizado e o que tem vulnerabilidade, com respeito ao
Central Package Management.

Antecipa, a pedido do autor (2026-12-22), o "gerenciador NuGet com CPM" que o roadmap põe na
Fase 2. Sem o engine próprio, tudo passa pelo `dotnet` CLI, que avalia pelo MSBuild (ADR-0005).
ADRs que valem para esta fase: 0001, 0005, 0010, 0012, 0020.

## Entregas

### E0 — Spike (decisão antes do código)

Confirmar, contra `samples/` e uma solução com CPM:

- **Instalados:** `dotnet list package --format json` (com `--outdated`, `--vulnerable`,
  `--include-transitive`) dá projeto, pacote, versão pedida e resolvida, e as vulnerabilidades com
  gravidade e link do aviso.
- **Alterar:** `dotnet add package` e `dotnet remove package` em projeto com e sem CPM: onde a
  versão é gravada (`Directory.Packages.props` × `.csproj`), como fica `VersionOverride`, e o que
  acontece com o restore.
- **Busca:** comparar `dotnet package search --format json` (já respeita o `nuget.config` e os
  credential providers, inclusive fontes privadas) com a API v3 do NuGet (`SearchQueryService`,
  `RegistrationsBaseUrl`) via `HttpClient` e JSON source-generated. Provável divisão: o CLI para a
  lista de resultados, a API v3 só para o detalhe que o CLI não traz (README, ícone, downloads,
  deprecated), com degradação elegante em fontes privadas.
- **Comandos do SDK 11:** conferir as formas `dotnet package add/list/remove` (substantivo primeiro,
  introduzidas no SDK 10) e preferi-las às antigas `dotnet add/list package`, se equivalentes.
- **Fontes privadas** (ex.: Azure Artifacts com token em variável de ambiente no `nuget.config`,
  como em `reservou-platform`): o que funciona com credential providers e variáveis de ambiente do
  shell de login (ADR-0020), e o que fica de fora.
- **Plano B de edição:** se o CLI não cobrir um caso (ex.: `VersionOverride`), a ADR-0005 permite
  editar o `.csproj`/`Directory.Packages.props` preservando a formatação, seguido de restore. Registrar
  qual caso precisou disso.
- AOT sem warnings.

Saída: resultado no relatório e **ADR** (CLI do `dotnet` para ler e alterar, API v3 para buscar;
onde o código fica, ex.: projeto novo `Csharp.Editor.Packages`, sem UI). Parar para decisão do autor.

### E1 — Pacotes instalados

- Painel **Pacotes** na barra lateral (grupo de baixo) e comando `view.togglePackages`.
- Por solução e por projeto: pacotes diretos (e transitivos, opcional), versão pedida e resolvida,
  marca de **desatualizado** e de **vulnerável** com gravidade; com CPM, mostra que a versão vem do
  `Directory.Packages.props`.
- Atualiza depois de restore, de alteração de pacote e ao salvar `.csproj`/`Directory.Packages.props`.

### E2 — Busca

- Busca por nome com debounce e cancelamento do pedido anterior; filtros: pré-release, fonte.
- Detalhe do pacote: descrição, autores, downloads, licença, link do projeto, versões, frameworks
  suportados, dependências, README renderizado (visualizador de Markdown da 1A), aviso de pacote
  deprecated ou vulnerável.
- Ícone do pacote baixado fora da UI thread, com cache em disco.

### E3 — Instalar, atualizar e remover

- Instalar em um ou mais projetos escolhendo a versão; atualizar um pacote ou todos os
  desatualizados de um projeto; remover.
- Executa pelo `dotnet add/remove package`, com progresso e saída visíveis; erro vira mensagem
  clara (ex.: versão incompatível com o framework do projeto).
- Com CPM, a versão muda no `Directory.Packages.props` e vale para todos os projetos que usam o
  pacote; a tela avisa quais projetos são afetados antes de confirmar.
- Depois de alterar: restore, e o servidor de linguagem recarrega o projeto (ADR-0010).

### E4 — Vulnerabilidades em Problemas

Se a 1E vier antes, os `NU*` do build já chegam a Problemas por ela; esta entrega acrescenta a
ação de atualizar. Se a 1F vier antes, ela traz os `NU1901`–`NU1904` para Problemas.


- Pacote vulnerável (ex.: `NU1903`) aparece no painel **Problemas** com gravidade, link do aviso e
  ação "Atualizar para versão corrigida" quando existir.

## Critérios de aceite

- [ ] `dotnet format --verify-no-changes`, `dotnet build` e `dotnet test` verdes, zero warnings.
- [ ] Publish NativeAOT sem warnings de trim/AOT.
- [ ] O painel mostra os pacotes de cada projeto da `SampleSolution` com versão e desatualizados.
- [ ] Buscar `Shouldly`, ver o detalhe com README e instalar num projeto de testes; o código
      reconhece o pacote sem reabrir a solução.
- [ ] Numa solução com CPM, atualizar um pacote muda só o `Directory.Packages.props` e avisa os
      projetos afetados.
- [ ] Um pacote com vulnerabilidade conhecida aparece marcado no painel e em Problemas.
- [ ] A UI não trava durante busca, restore ou alteração de pacote.

## Fora de escopo

Publicar pacote, editar `nuget.config` pela tela, guardar credenciais de fontes privadas (ficam com
os credential providers), `packages.config`, pacotes de ferramenta (`dotnet tool`), workloads,
nó **Dependencies** no explorer fiel ao MSBuild (Fase 2), consolidar versões diferentes entre
projetos sem CPM.

## Perguntas para o autor

1. ~~Painel inferior ou aba do editor?~~ **Revisão (confirmar):** painel inferior com ícone na
   barra lateral, como o NuGet do Rider; o README do detalhe pode abrir numa aba do editor.
2. ~~Fontes privadas?~~ **Revisão:** sim, pelo CLI e pelos credential providers (o autor usa Azure
   Artifacts); a IDE não guarda credenciais.
3. A fase vem antes ou depois da 1E? **Revisão (confirmar):** depois da 1E.

## Ordem de implementação

Cada etapa termina com `dotnet format`, build sem warnings, testes verdes, publish AOT e commit.

1. **Spike** (E0) + ADR. Parar para decisão do autor.
2. **Amostra com CPM** em `samples/`, com um pacote desatualizado e um vulnerável conhecido.
3. **Pacotes instalados** (E1).
4. **Busca** (E2).
5. **Instalar, atualizar e remover** (E3).
6. **Vulnerabilidades em Problemas** (E4).
7. **Relatório** em `docs/reports/fase-1f.md`: o que foi feito, divergências, recomendações.

---
name: dotnet-integration-tests
description: >
  Use esta skill ao criar ou ajustar testes em tests/Csharp.Editor.IntegrationTests: testes que
  sobem o roslyn-language-server real, abrem soluções de samples/ ou comparam a IDE com dotnet build.
---

# Testes de integração

Mesmas convenções da skill `dotnet-unit-tests` (nomenclatura, `DisplayName` em pt-br, trait único,
AAA, Shouldly), com estas diferenças:

- **Nada é mockado.** Servidor real, processo real, soluções reais de `samples/`.
- O servidor sobe **uma vez por coleção** (`ICollectionFixture`), não por teste.
- Cada teste trabalha numa **cópia temporária** da solução de amostra (nunca alterar `samples/`).
- Todo `await` tem tempo limite explícito (ex.: 60 s para carregar projetos) para o teste falhar
  com mensagem clara em vez de travar o CI.
- Ligue o trace do protocolo (`CSHARP_EDITOR_LSP_TRACE=1`) e anexe o arquivo à mensagem de falha.
- Testes de fidelidade comparam com `dotnet build` executado na mesma cópia: mesmos códigos de
  diagnóstico, arquivos e linhas.

```
tests/Csharp.Editor.IntegrationTests/
  Fixtures/      LanguageServerFixture.cs, SampleWorkspace.cs (cópia temporária)
  Roslyn/        HandshakeTests.cs, RestoreTests.cs
  Fidelity/      DiagnosticsMatchBuildTests.cs
  Language/      CompletionTests.cs, HoverTests.cs, DefinitionTests.cs
```

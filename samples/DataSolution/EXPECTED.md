# DataSolution

Solução de amostra da ponte com o C# (spec 07, etapa 5). Isolada do build do repositório.

- `appsettings.json` e `appsettings.Development.json` têm três connection strings de banco
  (`Shop` e `Reports` em PostgreSQL, `Legacy` em Oracle) e uma que não é de banco (`Cache`), que a IDE
  ignora. As senhas são de desenvolvimento.
- `CustomerQueries.cs` usa as tabelas `customer` e `orders` do schema dos testes de integração, em
  string comum, verbatim (`@"…"`) e raw (`"""…"""`), com parâmetros `@nome` do Dapper.

# ADR-0021 — Senhas de banco no cofre do sistema operacional

- **Status:** Aceita
- **Data:** 2026-12-22

## Contexto
As conexões de banco ([spec 07](../specs/07-banco-de-dados.md)) precisam lembrar senha. A regra do
repositório é nunca gravar segredo em arquivo. O OraView usa o Keychain do macOS; a IDE também roda
em Windows e Linux.

## Decisão
- Interface `ISecretStore` em `Csharp.Editor.Data`, com uma implementação por sistema:
  - **macOS:** Keychain, pela API C do `Security.framework` em P/Invoke (`SecItemAdd`,
    `SecItemCopyMatching`, `SecItemDelete`);
  - **Windows:** Credential Manager (`CredWriteW`, `CredReadW`, `CredDeleteW` do `advapi32`);
  - **Linux:** `secret-tool` do libsecret, com a senha pela entrada padrão, nunca na linha de comando.
    Sem `secret-tool`, a senha não é lembrada e a IDE pede a cada conexão.
- A chave de cada senha é o id do perfil, num serviço próprio da IDE. Senhas do OraView não são lidas.
- **Quem lê a senha é o servidor de dados**, pelo id do perfil. A App só a vê quando pede ao usuário,
  e a envia uma vez por `connection/unlock`, com a opção de lembrar.
- Perfis de conexão ficam em JSON no diretório de dados do usuário, sem senha. Ao criar um perfil a
  partir de uma connection string com senha, a senha vai para o cofre e sai do texto.

## Alternativas consideradas
- **Pacote multiplataforma de cofre:** os que existem usam reflection ou dependem de serviços nativos
  que não controlamos; o P/Invoke direto é pequeno e testável.
- **Arquivo cifrado com chave local:** a chave teria de ficar em algum lugar da mesma máquina.

## Consequências
- Código nativo por sistema, testado nos três só onde houver máquina; no Windows, por enquanto, só a
  build `win-x64` é conferida aqui.
- O Keychain pode pedir permissão na primeira leitura de cada item, quando o executável muda.

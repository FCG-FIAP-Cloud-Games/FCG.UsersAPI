# Roteiros locais

Execute os scripts na raiz do UsersAPI. Para executar a aplicação isoladamente com PostgreSQL e SNS local, siga o [README principal](../README.md) e use `docker compose up --build -d`. Os testes de integração usam LocalStack descartável e não precisam de uma conta AWS.

| Roteiro | Ação |
|---|---|
| [Verificar-PassagemE14.ps1](Verificar-PassagemE14.ps1) | Copia a fonte sem saídas/segredos, compila/publica e executa os testes com a prova do artefato publicado. |
| [Gerar-ChavesJwtLocal.ps1](Gerar-ChavesJwtLocal.ps1) | Gera explicitamente RSA 2048 em `.local/jwt`; recusa substituição e não altera outro par de chaves. |
| [Configurar-AmbienteE11Local.ps1](Configurar-AmbienteE11Local.ps1) | Reutiliza `.env.usersdb` e o container PostgreSQL esperado; carrega conexão e par RSA existente. |
| [Aplicar-MigrationOutboxLocal.ps1](Aplicar-MigrationOutboxLocal.ps1) | Configura o banco local, restaura EF e aplica as migrations atuais em Release. |
| [Verificar-OutboxLocal.ps1](Verificar-OutboxLocal.ps1) | Inicia Kestrel oculto com publicação desabilitada, cria conta sintética, consulta usuário/auditoria/Outbox e encerra o processo iniciado. |

## Validar o transporte SNS

Com Docker disponível, execute:

```powershell
dotnet test tests/FCG.Users.IntegrationTests -c Release --filter "FullyQualifiedName~TestesConfiguracaoSns|FullyQualifiedName~TestesTransporteSns|FullyQualifiedName~TestesRecuperacaoOutboxE13"
```

O Testcontainers inicia LocalStack e PostgreSQL descartáveis. Os casos cobrem publicação do contrato JSON em SNS, cadastro HTTP real, entrega por assinatura SQS, falha/recriação de tópico, recuperação após reinício, concorrência de instâncias e rollback do cadastro. Não usam conta AWS, NotificationsAPI ou Lambda.

## Reproduzir a E14

```powershell
.\scripts\Verificar-PassagemE14.ps1
```

Exige Git na fonte original, SDK .NET 8, PowerShell 7.4+ e Docker Linux. Usa uma cópia em `TestResults/E14/fonte-<UUID>`, incluindo alterações não commitadas e excluindo `.git`, `bin`, `obj`, `.env`, `.local` e chaves. Não altera banco de desenvolvimento. A prova executa a DLL publicada, PostgreSQL e LocalStack com tópico SNS e fila SQS temporários.

Para estudo manual, [seguir o guia do zero](../docs/operacao/EXECUTAR-USERSAPI-DO-ZERO.md). A geração das chaves deve ser explícita; `.local/` é ignorada pelo Git.

[Guia E14](../docs/aprendizado/E14-CONSOLIDACAO-E-PASSAGEM-PARA-O-GRUPO.md) · [Matriz dos cards](../docs/planejamento/MATRIZ-PASSAGEM-CARDS-52-55-E14.md).

## Banco de desenvolvimento E11

Os roteiros de banco reutilizam o ambiente existente; não substituem credenciais, chaves ou containers. Verificam o binding PostgreSQL `127.0.0.1:55432` antes de iniciar o container esperado. A demonstração deixa a conta sintética e sua Outbox no banco, com publicação desabilitada. Reexecutar cria outra conta; não apaga registros anteriores.

[Reprodução E11](../docs/aprendizado/E11-CADASTRO-E-OUTBOX-ATOMICA.md).

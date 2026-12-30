# Testes de integração do UsersAPI

Os testes cobrem hash/JWT/configuração, HTTP, PostgreSQL, AWS SNS e execução da API publicada. O conjunto de mensageria usa LocalStack e nenhuma conta AWS. Na última validação, 380 testes passaram e dois testes de links simbólicos foram ignorados. Foi excluído um teste Swagger preexistente cuja contagem de rotas espera 8 em vez das 9 atuais.

Testcontainers cria PostgreSQL 16-alpine descartável com migration própria, porta aleatória e dados sintéticos. O transporte SNS usa LocalStack descartável e tópicos/fila assinante com nomes únicos; não usa conta AWS. Não usa monólito, volume de desenvolvimento ou PEMs do usuário. Factories têm chaves temporárias de teste. Controllers __testes/e07 são carregados apenas nas factories que os solicitam; ausência no host normal continua verificada.

TestesAdministracaoHttp verifica titular/admin, 401/403/404/400/409, DTO seguro, campos extras ignorados, cadastro administrativo, perfil novo no refresh, inativação idempotente e rollback de três auditorias. Falhas são induzidas apenas nos bancos descartáveis e restrições temporárias removidas em finally.

TestesConcorrenciaAdministracao cobre dados atuais na emissão: perfil/inativação × login/refresh × duas ordens. Interceptadores pausam comandos com o lock retido; pg_stat_activity comprova espera no bloqueio FOR UPDATE. Depois confirma status, role, banco e auditoria.

TestesInicializacaoAdministrador verifica guardas de ambiente/banco, duas inicializações concorrentes, senha preservada e rollback de cadastro/log/Outbox. O subprocesso também executa o Program real duas vezes sem JWT/HTTP. Há nove casos nesta classe.

Regressões E07/E08 preservadas: hashes PBKDF2/Identity, JWT somente RS256, kid/issuer/audience/prazo/identidade, públicas coexistentes/reinício/skew, refresh por hash, rotação/replay/logout, falha de persistência e duas ordens de logout/refresh. Access anterior conserva validade conforme contrato.

Na raiz, após Release e com Docker funcionando:

```powershell
dotnet test tests/FCG.Users.IntegrationTests -c Release --no-build --no-restore --filter "FullyQualifiedName!~SwaggerDocumentaRotasPublicasELogoutProtegidoEmDesenvolvimento" --logger 'trx;LogFileName=e14-integracao.trx' --results-directory TestResults/E14
```

As provas SNS exercitam a Outbox com o AWS SDK e simulador LocalStack; uma fila SQS temporária permite verificar a entrega do tópico. Os casos de recuperação E13 cobrem indisponibilidade/recriação do tópico, reinício com pendência, reenvio após crash, concorrência de instâncias e rollback do cadastro.

A nova cobertura inclui falha na Outbox/commit, rollback da transação externa, correlação, snapshot preservado, EventId repetido, guards do banco e reuso do contexto após cancelamento antes do SQL. A presença explicitamente vazia de X-Correlation-ID é injetada no pipeline TestServer porque HttpClient omite esse valor.

[Guia E11](../../docs/aprendizado/E11-CADASTRO-E-OUTBOX-ATOMICA.md) e [evidências históricas E11](../../docs/evidencias/E11/README.md) conservam o resultado daquela entrega. Os resultados históricos E13/E14 pertencem às versões anteriores; a suíte atual inclui as adaptações SNS descritas nesta página.

## Recuperação E13

Cinco provas com processos reais dotnet/Program em Kestrel, HTTP por socket, PostgreSQL e LocalStack/SNS com filas assinantes. Usam recursos exclusivos e um container de teste isolado.

TestesRecuperacaoOutboxE13 cobre recuperação da fila na mesma API, reinício com pendência, crash após publicação antes da baixa, duas instâncias e cadastro revertido. Trigger/advisory lock existem apenas no banco descartável para pausar a atualização e observar a janela de queda/concorrência. Nenhum gancho foi acrescentado na API.

O contador pode continuar zero depois de um envio cuja transação não confirmou. A prova de crash observa duas cópias do mesmo EventId com payload igual e apenas uma tentativa final confirmada no banco. Não demonstra idempotência ou envio de e-mail em Notifications.

Os cinco casos podem ser executados com o filtro `FullyQualifiedName~TestesRecuperacaoOutboxE13`. Eles também podem ser exercitados junto às provas de configuração e publicação SNS descritas no [README dos roteiros](../../scripts/README.md).

As provas E13 foram adaptadas para SNS/LocalStack; use o filtro de teste informado acima para executá-las.

## Passagem E14

Um novo caso de aceitação em Acceptance/TestesPassagemE14 executa a DLL publicada com seus próprios .deps.json/.runtimeconfig.json, banco/tópico SNS/fila assinante/chaves novos e os três caminhos de criação. Valida sessão/permissões, pública RSA, quatro ações auditadas, snapshot e três mensagens reais. Não executa Notifications ou envia e-mail.

O runner Verificar-PassagemE14.ps1 faz restore/build/publish em cópia de fonte sem bin/obj/segredos e executa unitários + toda integração. O auxiliar ArtefatoUsersApiE14 também pode publicar localmente para a execução isolada do novo caso. O auxiliar de processos E13 recebeu uma opção explícita para o artefato, conservando a inicialização das provas anteriores.

[Guia E14](../../docs/aprendizado/E14-CONSOLIDACAO-E-PASSAGEM-PARA-O-GRUPO.md) · [Evidências E14](../../docs/evidencias/E14/README.md).

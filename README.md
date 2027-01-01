# FCG.UsersAPI

Microsserviço de usuários e autenticação do FIAP Cloud Games, em .NET 8. Possui banco PostgreSQL próprio, JWT RS256, auditoria e publicação de `UserCreatedEvent` com Outbox e AWS SNS.

## Executar junto com as quatro APIs

A composição oficial fica no repositório [FCG-FIAP-Repo-Infra](https://github.com/FCG-FIAP-Cloud-Games/FCG-FIAP-Repo-Infra). Consulte o README desse repositório e execute `docker compose up -d` na pasta `docker-compose` dele.

Esta alteração está preparada para **teste local**, sem publicação das imagens novas. A imagem do Users é `fcg/users-api:simplificado-local`; ela acrescenta a exportação automática da chave pública. A versão `fgcprojetofiap/users-api:1.3` já publicada mantém o bootstrap anterior, mas não contém essa exportação nova. O build local é:

```powershell
docker build -t fcg/users-api:simplificado-local .
```

Não há uma segunda imagem nem um container preparador. O entrypoint da imagem executa a preparação interna apenas quando `DemonstracaoLocal__Habilitada=true`; depois, a API assume o processo principal.

## UsersAPI pelo API Gateway

O contrato de integração usa o mesmo caminho da API após a URL base do Gateway. A configuração fica em `FCG-FIAP-Repo-Infra/terraform/modules/gateway-users`. A integração precisa de um listener privado que alcance `usersapi:8080`. O listener de prova do EP03-01 atende apenas ao serviço de teste. O estágio `$default` dispensa o prefixo `/dev`.

| Método | Caminho | Acesso |
|---|---|---|
| POST | `/api/v1/usuarios` | Público, sempre cria usuário comum |
| POST | `/api/v1/auth/login` | Público, com e-mail e senha |
| POST | `/api/v1/auth/refresh` | Refresh token no JSON, sem exigir access token |
| POST | `/api/v1/auth/logout` | Autenticado |
| GET e PUT | `/api/v1/usuarios/{id}` | Titular ou administrador |
| POST | `/api/v1/usuarios/administradores` | Administrador |
| PUT | `/api/v1/usuarios/{id}/perfil` | Administrador |
| DELETE | `/api/v1/usuarios/{id}` | Administrador |

Nas rotas protegidas, encaminhe `Authorization: Bearer <accessToken>`. A API valida o JWT RS256 novamente e usa `sub` e `role` para autorizar. No Kubernetes, mantenha `Jwt__Issuer=FIAP.CloudGames` e `Jwt__Audience=FIAP.CloudGames.Api` em acordo com Catalog e o autorizador. As chaves públicas ficam em `http://usersapi:8080/.well-known/jwks.json` na rede interna. Health, Swagger e JWKS ficam fora das rotas deste módulo.

### Exemplo de conferência no ambiente integrado

Use PowerShell 7 e uma conta fictícia de teste. Defina `FCG_GATEWAY_URL` com a URL HTTPS, incluindo o stage quando houver e sem `/api/v1`. Para criar a conta, use o cadastro do [arquivo HTTP](src/FCG.Users.Api/FCG.Users.Api.http) com essa mesma base. Envie um UUID em `X-Correlation-ID` e confira na resposta 201 o mesmo valor e o `Location` com caminho `/api/v1/usuarios/{id}`. Preserve o stage ao concatenar esse caminho à base.

```powershell
$base = $env:FCG_GATEWAY_URL.TrimEnd('/')
$dados = @{ email = 'pessoa.e06@example.test'; senha = 'ExemploDidatico#2026' }
$sessao = Invoke-RestMethod -Method Post -Uri "$base/api/v1/auth/login" -ContentType 'application/json' -Body ($dados | ConvertTo-Json)
$headers = @{ Authorization = "Bearer $($sessao.accessToken)" }
$usuario = "$base/api/v1/usuarios/$($sessao.usuario.id)"
(Invoke-WebRequest -Uri $usuario -Headers $headers -SkipHttpErrorCheck).StatusCode
(Invoke-WebRequest -Uri $usuario -SkipHttpErrorCheck).StatusCode
(Invoke-WebRequest -Uri "$base/api/v1/usuarios/$([guid]::NewGuid())" -Headers $headers -SkipHttpErrorCheck).StatusCode
```

Para o perfil comum, espere **200, 401 e 403**, nessa ordem. A API verifica a titularidade antes de consultar o ID solicitado. Erros gerados no Gateway podem ter corpo diferente do `application/problem+json` devolvido pela API. Não registre os tokens.

### Testar localmente sem Gateway implantado

Com Docker em execução e o SDK do `global.json`, rode na raiz deste repositório.

```powershell
dotnet test tests/FCG.Users.IntegrationTests --filter FullyQualifiedName~TestesContratoGatewayHttp
```

O TestServer exercita o host real com as requisições que o listener deve entregar, PostgreSQL descartável e chaves de teste. Cobre cadastro e Outbox, sessão, permissões e erros. O encaminhamento pela rede e o autorizador compartilhado precisam de validação no ambiente integrado.

## Como a chave chega ao Catalog

1. Users gera ou valida seu par RSA persistente em `/data/jwt`.
2. No modo de demonstração, `Jwt__PublicKeyExport__Path=/data/jwt-publica/public.pem` ativa a exportação somente da pública para outro volume.
3. Catalog monta `jwt-publica` como somente leitura e lê `Jwt__PublicKeys__0__PublicKeyPath=/data/jwt-publica/public.pem` depois do Users saudável.
4. Catalog valida os tokens localmente. Não consulta Users em cada operação.

O volume privado `/data/jwt` pertence exclusivamente ao Users. O arquivo exportado é reconstituído a partir dos componentes públicos RSA, gravado de forma atômica e conservado quando seu conteúdo não mudou. No Linux, o diretório público usa `0755` e o arquivo `0644`; a privada permanece `0600`, dentro de diretório `0700`, com usuário `app`/1654.

Sem a configuração de exportação, o comportamento anterior permanece. Trocar uma chave intencionalmente exige reiniciar Catalog para ele carregar a nova pública. A inicialização normal preserva o par existente.

## Preparação local

A ferramenta interna em `tools/FCG.Users.DemoSetup` prepara chaves, aplica as migrations Users e cria o primeiro administrador sintético antes do HTTP. O banco e seu usuário já precisam existir; sua criação pertence à infraestrutura.

O modo exige container Linux, `Development`, `DemonstracaoLocal__Habilitada=true`, servidor `postgres` e banco `fcg_users_demo`. A configuração é explícita: fora desse modo, a aplicação exige banco, tabelas e chaves previamente preparados. [Detalhes do bootstrap](tools/FCG.Users.DemoSetup/README.md).

Configurações principais da composição:

| Configuração | Finalidade |
|---|---|
| `ConnectionStrings__UsersDatabase` | Conexão ao banco exclusivo de Users. |
| `Jwt__Issuer` / `Jwt__Audience` | Emissor e destinatário reconhecidos pelo Catalog. |
| `Jwt__Signing__ActiveKeyId=users-demo-v1` | Identificador da chave de assinatura local. |
| `Jwt__Signing__PrivateKeyPath=/data/jwt/private.pem` | Privada exclusiva do Users. |
| `Jwt__Validation__Keys__0__KeyId=users-demo-v1` | Identificador da pública correspondente. |
| `Jwt__Validation__Keys__0__PublicKeyPath=/data/jwt/public.pem` | Pública usada pelo Users para verificar tokens. |
| `Jwt__PublicKeyExport__Path=/data/jwt-publica/public.pem` | Exportação opcional para o Catalog. |
| `Outbox__Enabled=true` | Ativa o publicador das intenções persistidas. |
| `AWS__Messaging__UserCreatedTopicArn` | ARN do tópico SNS de eventos de cadastro. |
| `AWS__Region` | Região AWS usada pelo SDK .NET. |
| `AWS__ServiceURL` | Opcional; endpoint local (por exemplo, LocalStack), não configurar na AWS. |

O SDK usa a cadeia padrão de credenciais da AWS (perfil local, variáveis de ambiente ou IAM Role). Não grave chaves AWS na configuração da aplicação. Configure `AWS__Messaging__UserCreatedTopicArn` e `AWS__Region`; em ambiente local, `AWS__ServiceURL` direciona para o LocalStack. A identidade IAM do Users precisa de `sns:Publish` nesse tópico. O ARN e a região são lidos da configuração do processo em tempo de execução; nenhum endereço do laboratório é incorporado ao código ou à imagem. Users publica somente via SNS; RabbitMQ não faz parte deste projeto.

Admin local de um banco novo: `admin@fcg.local` / `Admin_Demo_2026!`. Credenciais exclusivamente de demonstração.

## Desenvolvimento isolado do Users

O `compose.yaml` deste repositório é uma alternativa para desenvolver apenas Users e suas dependências. Ele não substitui a composição dos quatro microsserviços:

```powershell
docker compose up --build -d
docker compose ps -a
```

Swagger padrão: http://localhost:5088/swagger. Esse ambiente isolado tem seu próprio nome de projeto e volumes; inclui PostgreSQL e LocalStack com um tópico SNS local.

## Arquitetura e comunicação

- `Api`: HTTP, autenticação, autorização e contratos de entrada/saída.
- `Application`: casos de uso, interfaces e contrato de integração.
- `Domain`: regras de usuário, perfil, sessão e auditoria.
- `Infrastructure`: PostgreSQL, migrations, RSA, transações, Outbox e AWS SNS.
- `tools/FCG.Users.DemoSetup`: preparação interna explícita de demonstração.

Cadastro público, administrativo e primeiro administrador persistem usuário, auditoria e evento na mesma transação. O worker publica o JSON do contrato `UserCreatedEvent` no tópico SNS configurado, que pode distribuir a mensagem às filas SQS inscritas. A comunicação não utiliza chamada HTTP direta nem dependência da DLL Notifications. A confirmação de envio ao SNS não comprova processamento ou envio de e-mail; o consumidor deve tratar possíveis repetições por `EventId`.

Access tokens duram 15 minutos; refresh tokens são persistidos como hash e duram sete dias. A renovação gira o refresh, e o logout revoga os refreshs ativos. Um access token já emitido pode continuar válido até expirar. Alterações de dados, perfil e inativação são auditadas.

Rotas principais: cadastro em `POST /api/v1/usuarios`, login/refresh/logout em `/api/v1/auth`, consulta e edição do próprio cadastro ou por administrador, criação administrativa e alteração de perfil/inativação por administrador. Os exemplos estão em [FCG.Users.Api.http](src/FCG.Users.Api/FCG.Users.Api.http).

## Testes

```powershell
dotnet test FCG.Users.sln -c Release --filter "FullyQualifiedName!~SwaggerDocumentaRotasPublicasELogoutProtegidoEmDesenvolvimento"
```

O filtro exclui um teste Swagger preexistente cuja contagem esperada de rotas (8) está desatualizada; o endpoint JWKS faz o resultado atual ser 9. Os testes de integração usam Docker para PostgreSQL ou LocalStack. A prova SNS cria um tópico temporário inscrito em uma fila SQS de teste, exercita um cadastro HTTP real no host de teste e valida a entrega sem NotificationsAPI ou Lambda. Os testes de exportação cobrem PEM público, rejeição de privada/configurações indevidas, gravação atômica, preservação, permissões e links simbólicos.

As evidências temporárias ficam em `TestResults`, ignorado pelo Git.

## Chaves públicas por JWKS

O endpoint anônimo `GET /.well-known/jwks.json` publica somente os componentes públicos RSA configurados e seus identificadores. A chave privada permanece na aplicação. O Catalog pode obter as chaves por HTTP interno em Development e validar os tokens localmente com cache. A imagem Kubernetes desta alteração é Users 1.5, publicada no Docker Hub em 27/10/2026. O modo anterior de arquivos permanece compatível.

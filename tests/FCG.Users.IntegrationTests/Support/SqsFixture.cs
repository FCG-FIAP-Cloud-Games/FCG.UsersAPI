using Amazon.Runtime;
using Amazon.SQS;
using Amazon.SQS.Model;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;

namespace FCG.Users.IntegrationTests.Support;

[CollectionDefinition(Nome, DisableParallelization = true)]
public sealed class ColecaoSqs : ICollectionFixture<SqsFixture>, ICollectionFixture<BancoUsersFixture>
{
    public const string Nome = "SQS LocalStack";
}

public sealed class SqsFixture : IAsyncLifetime
{
    private readonly IContainer _container;
    private AmazonSQSClient? _sqs;
    
    public SqsFixture()
    {
        _container = new ContainerBuilder("localstack/localstack:4.0.3")
            .WithEnvironment("SERVICES", "sqs")
            .WithEnvironment("AWS_DEFAULT_REGION", "us-east-1")
            .WithEnvironment("AWS_ACCESS_KEY_ID", "test")
            .WithEnvironment("AWS_SECRET_ACCESS_KEY", "test")
            .WithPortBinding(4566, true)
            .WithWaitStrategy(Wait.ForUnixContainer().UntilHttpRequestIsSucceeded(request =>
                request.ForPort(4566).ForPath("/_localstack/health")))
            .Build();
    }

    internal string ServiceUrl => new UriBuilder("http", _container.Hostname, _container.GetMappedPublicPort(4566)).Uri.AbsoluteUri.TrimEnd('/');
    internal IAmazonSQS Client => _sqs ?? throw new InvalidOperationException("O fixture SQS ainda não foi inicializado.");

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync(TestContext.Current.CancellationToken);
        _sqs = new AmazonSQSClient(new BasicAWSCredentials("test", "test"), new AmazonSQSConfig
        {
            ServiceURL = ServiceUrl,
            AuthenticationRegion = "us-east-1"
        });
    }

    internal async Task<CenarioSqs> NovaFilaAsync(bool fifo = false)
    {
        var nome = "users-created-" + Guid.NewGuid().ToString("N") + (fifo ? ".fifo" : string.Empty);
        var requisicao = new CreateQueueRequest { QueueName = nome };
        if (fifo)
            requisicao.Attributes = new Dictionary<string, string> { [QueueAttributeName.FifoQueue] = "true" };
        var resposta = await Client.CreateQueueAsync(requisicao, TestContext.Current.CancellationToken);
        var urlRetornada = new Uri(resposta.QueueUrl);
        var endpoint = new Uri(ServiceUrl);
        var urlLocal = new UriBuilder(urlRetornada) { Host = endpoint.Host, Port = endpoint.Port }.Uri.AbsoluteUri;
        return new CenarioSqs(this, nome, urlLocal);
    }

    public async ValueTask DisposeAsync()
    {
        _sqs?.Dispose();
        await _container.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    internal sealed class CenarioSqs(SqsFixture fixture, string nome, string url) : IAsyncDisposable
    {
        private bool _excluida;
        internal string QueueUrl { get; } = url;
        internal string QueueName { get; } = nome;
        internal Dictionary<string, string?> Configuracao => new(StringComparer.Ordinal)
        {
            ["Outbox:Enabled"] = "true", ["Outbox:PollIntervalSeconds"] = "0.1",
            ["Outbox:PublishTimeoutSeconds"] = "2", ["Outbox:InitialRetrySeconds"] = "0.2",
            ["Outbox:MaxRetrySeconds"] = "1", ["Outbox:BatchSize"] = "20",
            ["Messaging:Sqs:QueueUrl"] = QueueUrl,
            ["AWS:Region"] = "us-east-1", ["AWS:ServiceURL"] = fixture.ServiceUrl,
            ["AWS:AccessKey"] = "test", ["AWS:SecretKey"] = "test"
        };

        internal Task<ReceiveMessageResponse> ReceberAsync(CancellationToken cancellationToken, int quantidade = 1,
            int visibilityTimeout = 0) =>
            fixture.Client.ReceiveMessageAsync(new ReceiveMessageRequest
            {
                QueueUrl = QueueUrl,
                MaxNumberOfMessages = quantidade,
                MessageAttributeNames = ["All"],
                WaitTimeSeconds = 1,
                VisibilityTimeout = visibilityTimeout
            }, cancellationToken);

        internal async Task ExcluirFilaAsync(CancellationToken cancelamento)
        {
            await fixture.Client.DeleteQueueAsync(QueueUrl, cancelamento);
            _excluida = true;
        }

        internal async Task RecriarFilaAsync(CancellationToken cancelamento)
        {
            await fixture.Client.CreateQueueAsync(new CreateQueueRequest { QueueName = QueueName }, cancelamento);
            _excluida = false;
        }

        internal Task<ReceiveMessageResponse> MensagensAsync(CancellationToken cancelamento, int quantidade = 10) =>
            ReceberAsync(cancelamento, quantidade);

        public async ValueTask DisposeAsync()
        {
            if (!_excluida)
                await fixture.Client.DeleteQueueAsync(QueueUrl, TestContext.Current.CancellationToken);
        }
    }
}

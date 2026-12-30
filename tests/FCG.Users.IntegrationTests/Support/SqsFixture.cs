using Amazon.Runtime;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using Amazon.SQS;
using Amazon.SQS.Model;
using DotNet.Testcontainers.Builders;
using DotNet.Testcontainers.Containers;
using System.Text.Json;

namespace FCG.Users.IntegrationTests.Support;

[CollectionDefinition(Nome, DisableParallelization = true)]
public sealed class ColecaoSns : ICollectionFixture<SqsFixture>, ICollectionFixture<BancoUsersFixture>
{
    public const string Nome = "SNS LocalStack";
}

public sealed class SqsFixture : IAsyncLifetime
{
    private readonly IContainer _container;
    private AmazonSQSClient? _sqs;
    private AmazonSimpleNotificationServiceClient? _sns;
    
    public SqsFixture()
    {
        _container = new ContainerBuilder("localstack/localstack:4.0.3")
            .WithEnvironment("SERVICES", "sns,sqs")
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
    internal IAmazonSimpleNotificationService SnsClient => _sns ?? throw new InvalidOperationException("O fixture SNS ainda não foi inicializado.");

    public async ValueTask InitializeAsync()
    {
        await _container.StartAsync(TestContext.Current.CancellationToken);
        _sqs = new AmazonSQSClient(new BasicAWSCredentials("test", "test"), new AmazonSQSConfig
        {
            ServiceURL = ServiceUrl,
            AuthenticationRegion = "us-east-1"
        });
        _sns = new AmazonSimpleNotificationServiceClient(new BasicAWSCredentials("test", "test"), new AmazonSimpleNotificationServiceConfig
        {
            ServiceURL = ServiceUrl,
            AuthenticationRegion = "us-east-1"
        });
    }

    internal async Task<CenarioSqs> NovaFilaAsync()
    {
        var nome = "users-created-" + Guid.NewGuid().ToString("N");
        var topicName = "users-created-topic-" + Guid.NewGuid().ToString("N");
        var topic = await SnsClient.CreateTopicAsync(new CreateTopicRequest { Name = topicName }, TestContext.Current.CancellationToken);
        var resposta = await Client.CreateQueueAsync(new CreateQueueRequest { QueueName = nome }, TestContext.Current.CancellationToken);
        var urlRetornada = new Uri(resposta.QueueUrl);
        var endpoint = new Uri(ServiceUrl);
        var urlLocal = new UriBuilder(urlRetornada) { Host = endpoint.Host, Port = endpoint.Port }.Uri.AbsoluteUri;
        var atributos = await Client.GetQueueAttributesAsync(new GetQueueAttributesRequest
        {
            QueueUrl = urlLocal,
            AttributeNames = ["QueueArn"]
        }, TestContext.Current.CancellationToken);
        var queueArn = atributos.Attributes["QueueArn"];
        var policy = JsonSerializer.Serialize(new
        {
            Version = "2012-10-17",
            Statement = new[]
            {
                new
                {
                    Sid = "AllowSnsPublish",
                    Effect = "Allow",
                    Principal = new { Service = "sns.amazonaws.com" },
                    Action = "sqs:SendMessage",
                    Resource = queueArn,
                    Condition = new { ArnEquals = new Dictionary<string, string> { ["aws:SourceArn"] = topic.TopicArn } }
                }
            }
        });
        await Client.SetQueueAttributesAsync(new SetQueueAttributesRequest
        {
            QueueUrl = urlLocal,
            Attributes = new Dictionary<string, string> { [QueueAttributeName.Policy] = policy }
        }, TestContext.Current.CancellationToken);
        var cenario = new CenarioSqs(this, nome, urlLocal, topicName, topic.TopicArn);
        await cenario.InicializarInscricaoAsync(TestContext.Current.CancellationToken);
        return cenario;
    }

    public async ValueTask DisposeAsync()
    {
        _sqs?.Dispose();
        _sns?.Dispose();
        await _container.DisposeAsync();
        GC.SuppressFinalize(this);
    }

    internal sealed class CenarioSqs(SqsFixture fixture, string nome, string url, string topicName, string topicArn) : IAsyncDisposable
    {
        private bool _excluida;
        internal string QueueUrl { get; } = url;
        internal string QueueName { get; } = nome;
        internal string TopicName { get; } = topicName;
        internal string TopicArn { get; private set; } = topicArn;
        internal Dictionary<string, string?> Configuracao => new(StringComparer.Ordinal)
        {
            ["Outbox:Enabled"] = "true", ["Outbox:PollIntervalSeconds"] = "0.1",
            ["Outbox:PublishTimeoutSeconds"] = "2", ["Outbox:InitialRetrySeconds"] = "0.2",
            ["Outbox:MaxRetrySeconds"] = "1", ["Outbox:BatchSize"] = "20",
            ["AWS:Messaging:UserCreatedTopicArn"] = TopicArn,
            ["AWS:Region"] = "us-east-1", ["AWS:ServiceURL"] = fixture.ServiceUrl,
            ["AWS:AccessKey"] = "test", ["AWS:SecretKey"] = "test"
        };

        internal async Task InscreverFilaAsync(CancellationToken cancelamento)
        {
            await fixture.SnsClient.SubscribeAsync(new SubscribeRequest
            {
                TopicArn = TopicArn,
                Protocol = "sqs",
                Endpoint = QueueArn,
                Attributes = new Dictionary<string, string> { ["RawMessageDelivery"] = "true" }
            }, cancelamento);
        }

        private string QueueArn { get; set; } = string.Empty;

        internal async Task InicializarInscricaoAsync(CancellationToken cancelamento)
        {
            var atributos = await fixture.Client.GetQueueAttributesAsync(new GetQueueAttributesRequest
            {
                QueueUrl = QueueUrl,
                AttributeNames = ["QueueArn"]
            }, cancelamento);
            QueueArn = atributos.Attributes["QueueArn"];
            await InscreverFilaAsync(cancelamento);
        }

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
            await fixture.Client.PurgeQueueAsync(QueueUrl, cancelamento);
            await fixture.SnsClient.DeleteTopicAsync(TopicArn, cancelamento);
            _excluida = true;
        }

        internal async Task RecriarFilaAsync(CancellationToken cancelamento)
        {
            var topic = await fixture.SnsClient.CreateTopicAsync(new CreateTopicRequest { Name = TopicName }, cancelamento);
            TopicArn = topic.TopicArn;
            await InicializarInscricaoAsync(cancelamento);
            _excluida = false;
        }

        internal Task<ReceiveMessageResponse> MensagensAsync(CancellationToken cancelamento, int quantidade = 10) =>
            ReceberAsync(cancelamento, quantidade);

        public async ValueTask DisposeAsync()
        {
            if (!_excluida)
                await fixture.SnsClient.DeleteTopicAsync(TopicArn, TestContext.Current.CancellationToken);
            await fixture.Client.DeleteQueueAsync(QueueUrl, TestContext.Current.CancellationToken);
        }
    }
}

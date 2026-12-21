using Amazon.SQS;
using FCG.Users.Infrastructure.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FCG.Users.IntegrationTests.Configuration;

public sealed class TestesConfiguracaoSqs
{
    [Fact]
    public void SqsRegistraClienteAwsSemFazerConexaoDuranteRegistro()
    {
        var servicos = new ServiceCollection();

        servicos.AdicionarTransporteOutbox(Configurar());

        Assert.Contains(servicos, item => item.ServiceType == typeof(IAmazonSQS));
        Assert.Contains(servicos, item => item.ServiceType == typeof(IPublicadorEventos));
        Assert.DoesNotContain(servicos, item => item.ServiceType.Name.Contains("Bus", StringComparison.Ordinal));
    }

    [Theory]
    [InlineData("Messaging:Sqs:QueueUrl", "")]
    [InlineData("Messaging:Sqs:QueueUrl", "ftp://sqs.example.test/queue")]
    [InlineData("Messaging:Sqs:QueueUrl", "http://localhost:4566/queue")]
    [InlineData("AWS:Region", "")]
    [InlineData("AWS:Region", " us-east-1")]
    [InlineData("AWS:ServiceURL", "ftp://localhost:4566")]
    [InlineData("AWS:AccessKey", "")]
    public void SqsRecusaConfiguracaoInvalida(string chave, string valor)
    {
        var dados = ConfiguracaoPadrao();
        dados[chave] = valor;

        var erro = Assert.Throws<InvalidOperationException>(() =>
            new ServiceCollection().AdicionarTransporteOutbox(Configurar(dados)));

        Assert.Contains(chave, erro.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void OutboxDesabilitadaNaoExigeConfiguracaoAws()
    {
        var servicos = new ServiceCollection();

        servicos.AdicionarTransporteOutbox(Configurar(new Dictionary<string, string?>
        {
            ["Outbox:Enabled"] = "false"
        }));

        Assert.DoesNotContain(servicos, item => item.ServiceType == typeof(IAmazonSQS));
    }

    private static IConfiguration Configurar(Dictionary<string, string?>? dados = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(dados ?? ConfiguracaoPadrao()).Build();

    private static Dictionary<string, string?> ConfiguracaoPadrao() => new(StringComparer.Ordinal)
    {
        ["Outbox:Enabled"] = "true",
        ["Messaging:Sqs:QueueUrl"] = "https://sqs.us-east-1.amazonaws.com/123456789012/users-created",
        ["AWS:Region"] = "us-east-1",
        ["AWS:AccessKey"] = "access-test",
        ["AWS:SecretKey"] = "secret-test"
    };
}

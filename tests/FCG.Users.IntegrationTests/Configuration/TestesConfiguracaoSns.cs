using Amazon.SimpleNotificationService;
using FCG.Users.Infrastructure.Messaging;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FCG.Users.IntegrationTests.Configuration;

public sealed class TestesConfiguracaoSns
{
    [Fact]
    public void SnsRegistraClienteAwsSemFazerConexaoDuranteRegistro()
    {
        var servicos = new ServiceCollection();

        servicos.AdicionarTransporteOutbox(Configurar());

        Assert.Contains(servicos, item => item.ServiceType == typeof(IAmazonSimpleNotificationService));
        Assert.Contains(servicos, item => item.ServiceType == typeof(IPublicadorEventos));
    }

    [Theory]
    [InlineData("AWS:Messaging:UserCreatedTopicArn", "")]
    [InlineData("AWS:Messaging:UserCreatedTopicArn", "https://sns.us-east-1.amazonaws.com/topic")]
    [InlineData("AWS:Messaging:UserCreatedTopicArn", "arn:aws:sqs:us-east-1:123456789012:queue")]
    [InlineData("AWS:Messaging:UserCreatedTopicArn", "arn:aws:sns:us-west-2:123456789012:topic")]
    [InlineData("AWS:Messaging:UserCreatedTopicArn", "arn:aws:sns:us-east-1:account:topic")]
    [InlineData("AWS:Region", "")]
    [InlineData("AWS:Region", " us-east-1")]
    [InlineData("AWS:ServiceURL", "ftp://localhost:4566")]
    [InlineData("AWS:AccessKey", "")]
    public void SnsRecusaConfiguracaoInvalida(string chave, string valor)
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

        Assert.DoesNotContain(servicos, item => item.ServiceType == typeof(IAmazonSimpleNotificationService));
    }

    private static IConfiguration Configurar(Dictionary<string, string?>? dados = null) =>
        new ConfigurationBuilder().AddInMemoryCollection(dados ?? ConfiguracaoPadrao()).Build();

    private static Dictionary<string, string?> ConfiguracaoPadrao() => new(StringComparer.Ordinal)
    {
        ["Outbox:Enabled"] = "true",
        ["AWS:Messaging:UserCreatedTopicArn"] = "arn:aws:sns:us-east-1:123456789012:users-created",
        ["AWS:Region"] = "us-east-1",
        ["AWS:AccessKey"] = "access-test",
        ["AWS:SecretKey"] = "secret-test"
    };
}

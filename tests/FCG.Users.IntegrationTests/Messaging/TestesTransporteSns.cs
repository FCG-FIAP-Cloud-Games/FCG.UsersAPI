using System.Net;
using System.Net.Http.Json;
using System.Text.Json;
using Amazon.SQS.Model;
using FCG.Notifications.Application.Messaging.Contracts;
using FCG.Users.Application.Messaging;
using FCG.Users.Infrastructure.Messaging;
using FCG.Users.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FCG.Users.IntegrationTests.Messaging;

[Collection(ColecaoSns.Nome)]
public sealed class TestesTransporteSns(SqsFixture sqs, BancoUsersFixture banco)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static CancellationToken Cancelamento => TestContext.Current.CancellationToken;

    [Fact]
    public async Task PublicadorEnviaContratoJsonEIdentificadoresComoAtributosSns()
    {
        await using var fila = await sqs.NovaFilaAsync();
        await using var servicos = CriarServicos(fila.TopicArn);
        var evento = Evento();

        await servicos.GetRequiredService<IPublicadorEventos>().PublicarAsync(evento, Cancelamento);

        var resposta = await fila.ReceberAsync(Cancelamento);
        var mensagem = Assert.Single(resposta.Messages);
        var enviado = JsonSerializer.Deserialize<UserCreatedEvent>(mensagem.Body, JsonOptions);
        Assert.Equal(evento, enviado);
        Assert.Equal(DefinicaoUserCreatedEvent.Tipo, mensagem.MessageAttributes["eventType"].StringValue);
        Assert.Equal("1", mensagem.MessageAttributes["eventVersion"].StringValue);
        Assert.Equal(evento.EventId.ToString("D"), mensagem.MessageAttributes["eventId"].StringValue);
        Assert.Equal(evento.CorrelationId.ToString("D"), mensagem.MessageAttributes["correlationId"].StringValue);
    }

    [Fact]
    public async Task CadastroHttpPublicaEventoNoTopicoSnsConfigurado()
    {
        await using var fila = await sqs.NovaFilaAsync();
        var configuracao = Configuracao(fila.TopicArn);
        await using var fabrica = new FabricaUsersApi(conexao: banco.Conexao, sobrescreverConfiguracao: configuracao);
        using var cliente = fabrica.CreateClient();
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(Cancelamento);
        prazo.CancelAfter(TimeSpan.FromSeconds(20));
        var correlacao = Guid.NewGuid();
        cliente.DefaultRequestHeaders.Add("X-Correlation-ID", correlacao.ToString("D"));

        using var resposta = await cliente.PostAsJsonAsync("/api/v1/usuarios", new
        {
            nome = "Pessoa Sintética SNS",
            cpf = DadosPersistencia.ProximoCpf(),
            email = $"sns-{Guid.NewGuid():N}@exemplo.test",
            dataNascimento = "2000-01-01",
            senha = "SenhaSintetica#SNS42"
        }, prazo.Token);

        Assert.True(resposta.StatusCode == HttpStatusCode.Created,
            await resposta.Content.ReadAsStringAsync(prazo.Token));
        var id = (await resposta.Content.ReadFromJsonAsync<JsonElement>(prazo.Token)).GetProperty("id").GetGuid();
        var mensagem = await ReceberAteAsync(fila, prazo.Token);
        var evento = JsonSerializer.Deserialize<UserCreatedEvent>(mensagem.Body, JsonOptions);
        Assert.NotNull(evento);
        Assert.Equal(id, evento.UserId);
        Assert.Equal(correlacao, evento.CorrelationId);
        Assert.Equal(DefinicaoUserCreatedEvent.Versao, evento.Version);
        await EsperarAsync(async () =>
        {
            await using var contexto = banco.CriarContexto();
            return await contexto.MensagensOutbox.AnyAsync(item => item.UserId == id && item.PublishedAt != null, prazo.Token);
        }, prazo.Token);
        await using var contexto = banco.CriarContexto();
        var outbox = await contexto.MensagensOutbox.SingleAsync(item => item.UserId == id, prazo.Token);
        Assert.Equal(evento.EventId, outbox.EventId);
        Assert.NotNull(outbox.PublishedAt);
    }

    private ServiceProvider CriarServicos(string topicArn)
    {
        var servicos = new ServiceCollection();
        servicos.AdicionarTransporteOutbox(Configurar(Configuracao(topicArn)));
        return servicos.BuildServiceProvider(validateScopes: true);
    }

    private Dictionary<string, string?> Configuracao(string topicArn) => new(StringComparer.Ordinal)
    {
        ["Outbox:Enabled"] = "true",
        ["AWS:Messaging:UserCreatedTopicArn"] = topicArn,
        ["AWS:Region"] = "us-east-1",
        ["AWS:ServiceURL"] = sqs.ServiceUrl,
        ["AWS:AccessKey"] = "test",
        ["AWS:SecretKey"] = "test",
        ["Outbox:PollIntervalSeconds"] = "0.1",
        ["Outbox:PublishTimeoutSeconds"] = "2",
        ["Outbox:InitialRetrySeconds"] = "0.2",
        ["Outbox:MaxRetrySeconds"] = "1"
    };

    private static IConfiguration Configurar(Dictionary<string, string?> dados) =>
        new ConfigurationBuilder().AddInMemoryCollection(dados).Build();

    private static UserCreatedEvent Evento() => new(Guid.NewGuid(), Guid.NewGuid(), DateTimeOffset.UtcNow, 1,
        Guid.NewGuid(), "Pessoa Sintética SNS", "sns@exemplo.test");

    private static async Task<Message> ReceberAteAsync(SqsFixture.CenarioSqs fila, CancellationToken cancelamento)
    {
        while (true)
        {
            var resposta = await fila.ReceberAsync(cancelamento);
            if (resposta.Messages.Count > 0) return Assert.Single(resposta.Messages);
        }
    }

    private static async Task EsperarAsync(Func<Task<bool>> condicao, CancellationToken cancelamento)
    {
        while (!await condicao()) await Task.Delay(50, cancelamento);
    }
}

using System.Text.Json;
using Amazon.SimpleNotificationService;
using Amazon.SimpleNotificationService.Model;
using FCG.Notifications.Application.Messaging.Contracts;
using FCG.Users.Application.Messaging;

namespace FCG.Users.Infrastructure.Messaging;

public sealed class PublicadorSns(IAmazonSimpleNotificationService sns, ConfiguracaoSns configuracao) : IPublicadorEventos
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task PublicarAsync(UserCreatedEvent evento, CancellationToken tokenCancelamento = default)
    {
        ArgumentNullException.ThrowIfNull(evento);
        var requisicao = new PublishRequest
        {
            TopicArn = configuracao.TopicArn,
            Message = JsonSerializer.Serialize(evento, JsonOptions),
            MessageAttributes = new Dictionary<string, MessageAttributeValue>
            {
                ["eventType"] = Atributo(DefinicaoUserCreatedEvent.Tipo),
                ["eventVersion"] = Atributo(DefinicaoUserCreatedEvent.Versao.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ["eventId"] = Atributo(evento.EventId.ToString("D")),
                ["correlationId"] = Atributo(evento.CorrelationId.ToString("D"))
            }
        };

        await sns.PublishAsync(requisicao, tokenCancelamento);
    }

    private static MessageAttributeValue Atributo(string valor) =>
        new() { DataType = "String", StringValue = valor };
}

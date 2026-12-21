using System.Text.Json;
using Amazon.SQS;
using Amazon.SQS.Model;
using FCG.Notifications.Application.Messaging.Contracts;
using FCG.Users.Application.Messaging;

namespace FCG.Users.Infrastructure.Messaging;

public sealed class PublicadorSqs(IAmazonSQS sqs, ConfiguracaoSqs configuracao) : IPublicadorEventos
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    public async Task PublicarAsync(UserCreatedEvent evento, CancellationToken tokenCancelamento = default)
    {
        ArgumentNullException.ThrowIfNull(evento);
        var requisicao = new SendMessageRequest
        {
            QueueUrl = configuracao.QueueUrl,
            MessageBody = JsonSerializer.Serialize(evento, JsonOptions),
            MessageAttributes = new Dictionary<string, MessageAttributeValue>
            {
                ["eventType"] = Atributo(DefinicaoUserCreatedEvent.Tipo),
                ["eventVersion"] = Atributo(DefinicaoUserCreatedEvent.Versao.ToString(System.Globalization.CultureInfo.InvariantCulture)),
                ["eventId"] = Atributo(evento.EventId.ToString("D")),
                ["correlationId"] = Atributo(evento.CorrelationId.ToString("D"))
            }
        };
        if (configuracao.IsFifo)
        {
            requisicao.MessageGroupId = evento.UserId.ToString("N");
            requisicao.MessageDeduplicationId = evento.EventId.ToString("N");
        }

        await sqs.SendMessageAsync(requisicao, tokenCancelamento);
    }

    private static MessageAttributeValue Atributo(string valor) =>
        new() { DataType = "String", StringValue = valor };
}

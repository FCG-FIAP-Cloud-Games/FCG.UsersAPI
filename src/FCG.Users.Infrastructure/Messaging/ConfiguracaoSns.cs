using Microsoft.Extensions.Configuration;

namespace FCG.Users.Infrastructure.Messaging;

public sealed class ConfiguracaoSns
{
    private ConfiguracaoSns(string topicArn) => TopicArn = topicArn;

    public string TopicArn { get; }

    public static ConfiguracaoSns Criar(IConfiguration configuracao)
    {
        ArgumentNullException.ThrowIfNull(configuracao);
        var topicArn = configuracao["AWS:Messaging:UserCreatedTopicArn"];
        var region = configuracao["AWS:Region"];
        if (string.IsNullOrWhiteSpace(region) || !string.Equals(region, region.Trim(), StringComparison.Ordinal))
            throw new InvalidOperationException("AWS:Region deve conter uma região AWS.");

        var partes = topicArn?.Split(':', 6, StringSplitOptions.None);
        if (partes is not { Length: 6 }
            || partes[0] != "arn"
            || string.IsNullOrWhiteSpace(partes[1])
            || partes[2] != "sns"
            || !string.Equals(partes[3], region, StringComparison.Ordinal)
            || partes[4].Length != 12
            || !partes[4].All(char.IsAsciiDigit)
            || string.IsNullOrWhiteSpace(partes[5])
            || partes[5].Contains('/'))
            throw new InvalidOperationException("AWS:Messaging:UserCreatedTopicArn deve ser um ARN de tópico SNS na região configurada.");

        var serviceUrl = configuracao["AWS:ServiceURL"];
        if (serviceUrl is not null
            && (!Uri.TryCreate(serviceUrl, UriKind.Absolute, out var serviceUri)
                || (serviceUri.Scheme != Uri.UriSchemeHttps && serviceUri.Scheme != Uri.UriSchemeHttp)
                || !string.IsNullOrEmpty(serviceUri.UserInfo)
                || !string.IsNullOrEmpty(serviceUri.Query)
                || !string.IsNullOrEmpty(serviceUri.Fragment)))
            throw new InvalidOperationException("AWS:ServiceURL deve ser uma URL HTTP(S) absoluta, sem credenciais, query ou fragmento.");

        return new(topicArn!);
    }
}

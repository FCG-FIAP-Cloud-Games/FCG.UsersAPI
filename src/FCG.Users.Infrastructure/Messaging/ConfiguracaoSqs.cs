using Microsoft.Extensions.Configuration;

namespace FCG.Users.Infrastructure.Messaging;

public sealed class ConfiguracaoSqs
{
    private ConfiguracaoSqs(string queueUrl)
    {
        QueueUrl = queueUrl;
        IsFifo = new Uri(queueUrl).AbsolutePath.EndsWith(".fifo", StringComparison.Ordinal);
    }

    public string QueueUrl { get; }
    public bool IsFifo { get; }

    public static ConfiguracaoSqs Criar(IConfiguration configuracao)
    {
        ArgumentNullException.ThrowIfNull(configuracao);
        var queueUrl = configuracao["Messaging:Sqs:QueueUrl"];
        if (!Uri.TryCreate(queueUrl, UriKind.Absolute, out var queueUri)
            || (queueUri.Scheme != Uri.UriSchemeHttps && queueUri.Scheme != Uri.UriSchemeHttp)
            || !string.IsNullOrEmpty(queueUri.UserInfo) || !string.IsNullOrEmpty(queueUri.Query)
            || !string.IsNullOrEmpty(queueUri.Fragment))
            throw new InvalidOperationException("Messaging:Sqs:QueueUrl deve ser uma URL HTTP(S) absoluta, sem credenciais, query ou fragmento.");

        var region = configuracao["AWS:Region"] ?? configuracao["AWS:RegionEndpoint"];
        if (string.IsNullOrWhiteSpace(region) || !string.Equals(region, region.Trim(), StringComparison.Ordinal))
            throw new InvalidOperationException("AWS:Region deve conter uma região AWS.");

        var serviceUrl = configuracao["AWS:ServiceURL"];
        if (serviceUrl is not null
            && (!Uri.TryCreate(serviceUrl, UriKind.Absolute, out var serviceUri)
                || (serviceUri.Scheme != Uri.UriSchemeHttps && serviceUri.Scheme != Uri.UriSchemeHttp)
                || !string.IsNullOrEmpty(serviceUri.UserInfo)
                || !string.IsNullOrEmpty(serviceUri.Query)
                || !string.IsNullOrEmpty(serviceUri.Fragment)))
            throw new InvalidOperationException("AWS:ServiceURL deve ser uma URL HTTP(S) absoluta, sem credenciais, query ou fragmento.");
        if (queueUri.Scheme == Uri.UriSchemeHttp && serviceUrl is null)
            throw new InvalidOperationException("Messaging:Sqs:QueueUrl em HTTP só é permitido com AWS:ServiceURL para um endpoint local de teste.");

        return new(queueUri.AbsoluteUri);
    }
}

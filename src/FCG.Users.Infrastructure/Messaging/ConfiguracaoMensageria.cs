using FCG.Users.Application.Messaging;
using Amazon.Extensions.NETCore.Setup;
using Amazon.Runtime;
using Amazon.SQS;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;

namespace FCG.Users.Infrastructure.Messaging;

public static class ConfiguracaoMensageria
{
    public static IServiceCollection AdicionarPublicadorOutbox(this IServiceCollection servicos, IConfiguration configuracao)
    {
        servicos.AdicionarTransporteOutbox(configuracao);
        if (!ConfiguracaoPublicadorOutbox.Criar(configuracao).Habilitado) return servicos;
        Microsoft.Extensions.DependencyInjection.Extensions.ServiceCollectionDescriptorExtensions.TryAddSingleton(servicos, TimeProvider.System);
        servicos.AddScoped<ProcessadorOutbox>();
        servicos.AddHostedService<PublicadorOutboxEmSegundoPlano>();
        return servicos;
    }
    public static IServiceCollection AdicionarTransporteOutbox(this IServiceCollection servicos, IConfiguration configuracao)
    {
        ArgumentNullException.ThrowIfNull(servicos);
        var outbox = ConfiguracaoPublicadorOutbox.Criar(configuracao);
        servicos.AddSingleton(outbox);
        if (!outbox.Habilitado) return servicos;

        AdicionarTransporteSqs(servicos, configuracao);
        return servicos;
    }

    private static void AdicionarTransporteSqs(IServiceCollection servicos, IConfiguration configuracao)
    {
        var sqs = ConfiguracaoSqs.Criar(configuracao);
        var aws = configuracao.GetAWSOptions();
        var accessKey = configuracao["AWS:AccessKey"];
        var secretKey = configuracao["AWS:SecretKey"];
        if (string.IsNullOrWhiteSpace(accessKey) != string.IsNullOrWhiteSpace(secretKey))
            throw new InvalidOperationException("AWS:AccessKey e AWS:SecretKey devem ser configurados juntos.");
        if (!string.IsNullOrWhiteSpace(accessKey))
            aws.Credentials = new BasicAWSCredentials(accessKey, secretKey);

        servicos.AddSingleton(sqs);
        servicos.AddDefaultAWSOptions(aws);
        servicos.AddAWSService<IAmazonSQS>();
        servicos.AddSingleton<IPublicadorEventos, PublicadorSqs>();
    }
}

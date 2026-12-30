using System.Net;
using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Amazon.SQS.Model;
using FCG.Users.Infrastructure.Data.Outbox;
using FCG.Users.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace FCG.Users.IntegrationTests.Recovery;

[CollectionDefinition(Nome, DisableParallelization = true)]
public sealed class ColecaoRecuperacaoE13 : ICollectionFixture<SqsFixture>
{
    public const string Nome = "Recuperacao Outbox e SNS";
}

[Collection(ColecaoRecuperacaoE13.Nome)]
public sealed class TestesRecuperacaoOutboxE13(SqsFixture sqs, ITestOutputHelper saida)
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private static CancellationToken Cancelamento => TestContext.Current.CancellationToken;

    [Fact]
    public async Task TopicoIndisponivelAceitaCadastroERetomaSemReiniciarApi()
    {
        await using var banco = new BancoUsersFixture();
        await banco.InitializeAsync();
        await using var cenario = await sqs.NovaFilaAsync();
        using var chaves = new ChavesJwtTeste();
        await using var api = await IniciarAsync(banco, chaves, cenario);
        var primeiroUsuario = await CadastrarAsync(api);
        var primeiroEvento = await EsperarPublicacaoAsync(banco, primeiroUsuario);
        var primeiraMensagem = Assert.Single(await LerMensagensAsync(cenario, 1));
        ExigirEnvelope(primeiraMensagem, primeiroEvento);

        await cenario.ExcluirFilaAsync(Cancelamento);
        var usuarioPendente = await CadastrarAsync(api);
        await EsperarAsync(async () => (await LerAsync(banco, usuarioPendente)).Attempts > 0);
        var pendente = await LerAsync(banco, usuarioPendente);
        Assert.Null(pendente.PublishedAt);
        await ExigirCadastroAtomicoAsync(banco, usuarioPendente);

        await cenario.RecriarFilaAsync(Cancelamento);
        var publicado = await EsperarPublicacaoAsync(banco, usuarioPendente);
        Preservado(pendente, publicado);
        Assert.True(publicado.Attempts > pendente.Attempts);
        Assert.False(api.Encerrado);
        var mensagens = await LerMensagensAsync(cenario, 1);
        ExigirEnvelope(Assert.Single(mensagens), publicado);
        Evidencia("topico-recuperado", new
        {
            processoApi = api.Id, mesmoProcessoApi = true, mensagensLidasAposRecriacao = mensagens.Length,
            pendente = Estado(pendente), publicado = Estado(publicado)
        });
    }

    [Fact]
    public async Task ReinicioEntregaPendenciaEEventoConcluidoNaoEReenviado()
    {
        await using var banco = new BancoUsersFixture();
        await banco.InitializeAsync();
        await using var cenario = await sqs.NovaFilaAsync();
        using var chaves = new ChavesJwtTeste();
        await cenario.ExcluirFilaAsync(Cancelamento);
        await using var primeiro = await IniciarAsync(banco, chaves, cenario);
        var usuario = await CadastrarAsync(primeiro);
        await EsperarAsync(async () => (await LerAsync(banco, usuario)).Attempts > 0);
        var pendente = await LerAsync(banco, usuario);
        Assert.Null(pendente.PublishedAt);
        await primeiro.DerrubarAsync();
        var depoisDaQueda = await LerAsync(banco, usuario);
        Preservado(pendente, depoisDaQueda);
        await cenario.RecriarFilaAsync(Cancelamento);
        await using var segundo = await IniciarAsync(banco, chaves, cenario);
        var publicado = await EsperarPublicacaoAsync(banco, usuario);
        Preservado(pendente, publicado);
        Assert.NotEqual(primeiro.Id, segundo.Id);
        await segundo.DerrubarAsync();
        await using var terceiro = await IniciarAsync(banco, chaves, cenario);
        var sonda = await CadastrarAsync(terceiro);
        var sondaPublicada = await EsperarPublicacaoAsync(banco, sonda);
        var mensagens = await LerMensagensAsync(cenario, 2);
        Assert.Equal(2, mensagens.Length);
        ExigirMensagemUnica(mensagens, publicado);
        ExigirMensagemUnica(mensagens, sondaPublicada);
        var concluido = await LerAsync(banco, usuario);
        Assert.Equal(publicado.Attempts, concluido.Attempts);
        Assert.Equal(publicado.PublishedAt, concluido.PublishedAt);
        Evidencia("reinicio-com-pendencia", new
        {
            processos = new[] { primeiro.Id, segundo.Id, terceiro.Id }, pendente = Estado(pendente),
            publicado = Estado(publicado), eventoConcluidoReenviado = false, mensagensNaFila = mensagens.Length
        });
    }

    [Fact]
    public async Task CrashDepoisDoEnvioAntesDaBaixaRepublicaMesmoEventoNoSns()
    {
        await using var banco = new BancoUsersFixture();
        await banco.InitializeAsync();
        await using var cenario = await sqs.NovaFilaAsync();
        using var chaves = new ChavesJwtTeste();
        await using var preparacao = await IniciarAsync(banco, chaves, cenario, habilitado: false);
        var usuario = await CadastrarAsync(preparacao);
        var original = await LerAsync(banco, usuario);
        await preparacao.DerrubarAsync();
        await using var barreira = await BarreiraPublicacaoE13.CriarAsync(banco.Conexao, original.EventId, Cancelamento);
        await using var primeiro = await IniciarAsync(banco, chaves, cenario);
        await EsperarAsync(() => barreira.HostEsperandoAsync(primeiro.NomeAplicacaoBanco, Cancelamento));
        var emVoo = await LerAsync(banco, usuario);
        Assert.Null(emVoo.PublishedAt);
        Assert.Equal(0, emVoo.Attempts);
        ExigirMensagemUnica(await LerMensagensAsync(cenario, 1), original);
        await primeiro.DerrubarAsync();
        await barreira.LiberarAsync(Cancelamento);
        await EsperarAsync(() => barreira.HostDesconectadoAsync(primeiro.NomeAplicacaoBanco, Cancelamento));
        await barreira.RemoverAsync(Cancelamento);
        var aposCrash = await LerAsync(banco, usuario);
        Preservado(original, aposCrash);
        Assert.Null(aposCrash.PublishedAt);
        Assert.Equal(0, aposCrash.Attempts);
        await using var segundo = await IniciarAsync(banco, chaves, cenario);
        var publicado = await EsperarPublicacaoAsync(banco, usuario);
        Preservado(original, publicado);
        var mensagens = await LerMensagensAsync(cenario, 2);
        Assert.Equal(2, mensagens.Length);
        foreach (var mensagem in mensagens) ExigirEnvelope(mensagem, original);
        Assert.Equal(1, publicado.Attempts);
        Evidencia("crash-apos-envio", new
        {
            processosPublicadores = new[] { primeiro.Id, segundo.Id }, bancoAntesDaQueda = Estado(emVoo),
            bancoAposQueda = Estado(aposCrash), publicado = Estado(publicado), copiasMesmoEventoNaFila = mensagens.Length,
            idsEConteudoPreservados = true, barreiraDeBancoObservada = true
        });
    }

    [Fact]
    public async Task DuasApisCoordenamLinhaReservadaEOutraInstanciaEntregaProximaMensagem()
    {
        await using var banco = new BancoUsersFixture();
        await banco.InitializeAsync();
        await using var cenario = await sqs.NovaFilaAsync();
        using var chaves = new ChavesJwtTeste();
        await using var preparacao = await IniciarAsync(banco, chaves, cenario, habilitado: false);
        var usuarioA = await CadastrarAsync(preparacao);
        var usuarioB = await CadastrarAsync(preparacao);
        var originalA = await LerAsync(banco, usuarioA);
        var originalB = await LerAsync(banco, usuarioB);
        await preparacao.DerrubarAsync();
        await using var barreira = await BarreiraPublicacaoE13.CriarAsync(banco.Conexao, originalA.EventId, Cancelamento);
        await using var apiA = await IniciarAsync(banco, chaves, cenario);
        await EsperarAsync(() => barreira.HostEsperandoAsync(apiA.NomeAplicacaoBanco, Cancelamento));
        await using var apiB = await IniciarAsync(banco, chaves, cenario);
        var publicadoB = await EsperarPublicacaoAsync(banco, usuarioB);
        Assert.False(apiA.Encerrado);
        Assert.False(apiB.Encerrado);
        Assert.NotEqual(apiA.Id, apiB.Id);
        var reservadoA = await LerAsync(banco, usuarioA);
        Assert.Null(reservadoA.PublishedAt);
        Assert.Equal(0, reservadoA.Attempts);
        var durante = await LerMensagensAsync(cenario, 2);
        Assert.Equal(2, durante.Length);
        ExigirMensagemUnica(durante, originalA);
        ExigirMensagemUnica(durante, originalB);
        Assert.Equal(1, publicadoB.Attempts);
        await barreira.LiberarAsync(Cancelamento);
        var publicadoA = await EsperarPublicacaoAsync(banco, usuarioA);
        await barreira.RemoverAsync(Cancelamento);
        Assert.Equal(1, publicadoA.Attempts);
        var usuarioC = await CadastrarAsync(apiB);
        var publicadoC = await EsperarPublicacaoAsync(banco, usuarioC);
        var mensagens = await LerMensagensAsync(cenario, 3);
        Assert.Equal(3, mensagens.Length);
        ExigirMensagemUnica(mensagens, originalA);
        ExigirMensagemUnica(mensagens, originalB);
        ExigirMensagemUnica(mensagens, publicadoC);
        Evidencia("duas-instancias", new
        {
            processosSimultaneos = new[] { apiA.Id, apiB.Id }, reservado = Estado(reservadoA),
            entreguePelaOutraInstancia = Estado(publicadoB), reservadoConcluido = Estado(publicadoA),
            mensagensNaFila = mensagens.Length, umaCopiaPorEventoNesteCenario = true
        });
    }

    [Fact]
    public async Task CadastroRevertidoNaoGeraMensagemMesmoComWorkerESnsAtivos()
    {
        await using var banco = new BancoUsersFixture();
        await banco.InitializeAsync();
        await using var cenario = await sqs.NovaFilaAsync();
        using var chaves = new ChavesJwtTeste();
        await using var api = await IniciarAsync(banco, chaves, cenario);
        await using var contexto = banco.CriarContexto();
        await contexto.Database.ExecuteSqlRawAsync("ALTER TABLE \"tb_LogUsuarios\" ADD CONSTRAINT \"CK_E13_FalhaCadastro\" CHECK (false)", Cancelamento);
        try
        {
            using var resposta = await api.Cliente.PostAsJsonAsync("/api/v1/usuarios", Cadastro(), Cancelamento);
            Assert.Equal(HttpStatusCode.InternalServerError, resposta.StatusCode);
            Assert.False(await contexto.Usuarios.AnyAsync(Cancelamento));
            Assert.False(await contexto.LogsUsuarios.AnyAsync(Cancelamento));
            Assert.False(await contexto.MensagensOutbox.AnyAsync(Cancelamento));
            Assert.Empty(await LerMensagensAsync(cenario, 0));
        }
        finally
        {
            await contexto.Database.ExecuteSqlRawAsync("ALTER TABLE \"tb_LogUsuarios\" DROP CONSTRAINT IF EXISTS \"CK_E13_FalhaCadastro\"", CancellationToken.None);
        }
        var valido = await CadastrarAsync(api);
        var publicado = await EsperarPublicacaoAsync(banco, valido);
        var mensagens = await LerMensagensAsync(cenario, 1);
        Assert.Single(mensagens);
        ExigirMensagemUnica(mensagens, publicado);
        Evidencia("cadastro-revertido", new
        {
            statusCadastroRevertido = 500, registrosDoCadastroRevertido = 0, mensagensDoCadastroRevertido = 0,
            recuperacaoDoFluxo = Estado(publicado), mensagensNaFila = mensagens.Length
        });
    }

    private static Task<ProcessoUsersApiE13> IniciarAsync(BancoUsersFixture banco, ChavesJwtTeste chaves,
        SqsFixture.CenarioSqs cenario, bool habilitado = true)
    {
        var configuracao = cenario.Configuracao;
        configuracao["Outbox:Enabled"] = habilitado ? "true" : "false";
        return ProcessoUsersApiE13.IniciarAsync(banco.Conexao, chaves, configuracao, Cancelamento);
    }

    private static object Cadastro() => new
    {
        nome = "Pessoa Sintética E13", cpf = DadosPersistencia.ProximoCpf(),
        email = $"e13-{Guid.NewGuid():N}@exemplo.test", dataNascimento = "2000-01-01", senha = "SenhaSintetica#E13"
    };

    private static async Task<Guid> CadastrarAsync(ProcessoUsersApiE13 api)
    {
        using var resposta = await api.Cliente.PostAsJsonAsync("/api/v1/usuarios", Cadastro(), Cancelamento);
        Assert.Equal(HttpStatusCode.Created, resposta.StatusCode);
        return (await resposta.Content.ReadFromJsonAsync<JsonElement>(Cancelamento)).GetProperty("id").GetGuid();
    }

    private static async Task<MensagemOutbox> LerAsync(BancoUsersFixture banco, Guid usuario)
    {
        await using var contexto = banco.CriarContexto();
        return await contexto.MensagensOutbox.AsNoTracking().SingleAsync(item => item.UserId == usuario, Cancelamento);
    }

    private static async Task<MensagemOutbox> EsperarPublicacaoAsync(BancoUsersFixture banco, Guid usuario)
    {
        await EsperarAsync(async () => (await LerAsync(banco, usuario)).PublishedAt.HasValue);
        return await LerAsync(banco, usuario);
    }

    private static async Task EsperarAsync(Func<Task<bool>> condicao)
    {
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(Cancelamento);
        prazo.CancelAfter(TimeSpan.FromSeconds(45));
        while (!await condicao()) await Task.Delay(75, prazo.Token);
    }

    private static async Task ExigirCadastroAtomicoAsync(BancoUsersFixture banco, Guid usuario)
    {
        await using var contexto = banco.CriarContexto();
        Assert.True(await contexto.Usuarios.AnyAsync(item => item.Id == usuario, Cancelamento));
        Assert.Equal(1, await contexto.LogsUsuarios.CountAsync(item => item.UsuarioId == usuario, Cancelamento));
        Assert.Equal(1, await contexto.MensagensOutbox.CountAsync(item => item.UserId == usuario, Cancelamento));
    }

    private static void Preservado(MensagemOutbox original, MensagemOutbox atual)
    {
        Assert.Equal(original.Id, atual.Id);
        Assert.Equal(original.EventId, atual.EventId);
        Assert.Equal(original.CorrelationId, atual.CorrelationId);
        Assert.Equal(original.UserId, atual.UserId);
        Assert.Equal(original.EventType, atual.EventType);
        Assert.Equal(original.OccurredAt, atual.OccurredAt);
        Assert.Equal(original.Payload, atual.Payload);
    }

    private static async Task<Message[]> LerMensagensAsync(SqsFixture.CenarioSqs cenario, int minimo)
    {
        using var prazo = CancellationTokenSource.CreateLinkedTokenSource(Cancelamento);
        prazo.CancelAfter(TimeSpan.FromSeconds(15));
        while (true)
        {
            var resposta = await cenario.MensagensAsync(prazo.Token, 10);
            var mensagens = resposta.Messages?.ToArray() ?? [];
            if (mensagens.Length >= minimo)
                return mensagens;
        }
    }

    private static void ExigirMensagemUnica(Message[] mensagens, MensagemOutbox evento)
    {
        var correspondentes = mensagens.Where(mensagem => EventId(mensagem) == evento.EventId).ToArray();
        ExigirEnvelope(Assert.Single(correspondentes), evento);
    }

    private static Guid EventId(Message mensagem)
    {
        using var payload = JsonDocument.Parse(mensagem.Body);
        return payload.RootElement.GetProperty("eventId").GetGuid();
    }

    private static void ExigirEnvelope(Message mensagem, MensagemOutbox evento)
    {
        using var payload = JsonDocument.Parse(mensagem.Body);
        Assert.Equal(evento.EventId, payload.RootElement.GetProperty("eventId").GetGuid());
        Assert.Equal(evento.CorrelationId, payload.RootElement.GetProperty("correlationId").GetGuid());
        Assert.True(JsonNode.DeepEquals(JsonNode.Parse(evento.Payload), JsonNode.Parse(payload.RootElement.GetRawText())));
        Assert.Equal(evento.EventId.ToString("D"), mensagem.MessageAttributes["eventId"].StringValue);
        Assert.Equal(evento.CorrelationId.ToString("D"), mensagem.MessageAttributes["correlationId"].StringValue);
    }

    private static object Estado(MensagemOutbox evento) => new
    {
        evento.Id, evento.EventId, evento.CorrelationId, evento.UserId, evento.OccurredAt, evento.PublishedAt, evento.Attempts,
        payloadSha256 = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(evento.Payload)))
    };

    private void Evidencia(string cenario, object dados) =>
        saida.WriteLine("E13-EVIDENCIA:" + JsonSerializer.Serialize(new { cenario, transporte = "LocalStack SNS com entrega SQS", dados }, JsonOptions));
}

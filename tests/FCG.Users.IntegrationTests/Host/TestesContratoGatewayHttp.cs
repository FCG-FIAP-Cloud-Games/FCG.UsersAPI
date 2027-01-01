using System.Net;
using System.Net.Http.Json;
using FCG.Users.Api.Contracts.Auth;
using FCG.Users.Domain.Entities;
using FCG.Users.IntegrationTests.Support;
using Microsoft.EntityFrameworkCore;

namespace FCG.Users.IntegrationTests.Host;

[Collection(ColecaoBancoUsers.Nome)]
public sealed class TestesContratoGatewayHttp(BancoUsersFixture banco)
{
    private const string Usuarios = "/api/v1/usuarios";
    private static CancellationToken Cancelamento => TestContext.Current.CancellationToken;

    // TestServer recebe a requisição como ela chega do listener privado, sem o stage.
    // Mantemos a autenticação real do host, inclusive quando um cabeçalho declara outra identidade.
    private static HttpClient CriarCliente(FabricaUsersApi fabrica)
    {
        var cliente = fabrica.CreateDefaultClient(new Uri("http://usersapi:8080"));
        cliente.DefaultRequestHeaders.Add("Forwarded", "for=192.0.2.10;proto=https;host=api.example.test");
        return cliente;
    }

    [Fact]
    public async Task CadastroMantemLocationCorrelacaoEUmUnicoEventoMesmoAoRepetirRequisicao()
    {
        await using var fabrica = new FabricaUsersApi(conexao: banco.Conexao);
        using var cliente = CriarCliente(fabrica);
        var correlacao = Guid.NewGuid();
        cliente.DefaultRequestHeaders.Add("X-Correlation-ID", correlacao.ToString("D"));
        cliente.DefaultRequestHeaders.Add("X-User-Role", "Administrador");
        var cadastro = DadosE09.Cadastro();

        using var criado = await cliente.PostAsJsonAsync(Usuarios, cadastro, Cancelamento);
        Assert.Equal(HttpStatusCode.Created, criado.StatusCode);
        Assert.Equal(correlacao.ToString("D"), Assert.Single(criado.Headers.GetValues("X-Correlation-ID")));
        using var json = await DadosE09.JsonAsync(criado);
        var id = json.RootElement.GetProperty("id").GetGuid();
        Assert.Equal($"{Usuarios}/{id}", criado.Headers.Location?.OriginalString);
        Assert.Equal(PerfisSistema.UsuarioId, json.RootElement.GetProperty("perfilId").GetGuid());

        using var duplicado = await cliente.PostAsJsonAsync(Usuarios, cadastro, Cancelamento);
        await DadosE09.ProblemaAsync(duplicado, HttpStatusCode.Conflict);

        await using var contexto = banco.CriarContexto();
        var evento = await contexto.MensagensOutbox.SingleAsync(item => item.UserId == id, Cancelamento);
        Assert.Equal(correlacao, evento.CorrelationId);
    }

    [Fact]
    public async Task LoginRenovacaoConsultaELogoutUsamOsTokensEmitidosPelaApi()
    {
        var usuario = await DadosE09.GravarUsuarioAsync(banco);
        await using var fabrica = new FabricaUsersApi(conexao: banco.Conexao);
        using var cliente = CriarCliente(fabrica);
        var login = await DadosE09.LoginAsync(cliente, usuario);

        using var renovacao = await cliente.PostAsJsonAsync("/api/v1/auth/refresh",
            new { refreshToken = login.RefreshToken }, Cancelamento);
        Assert.Equal(HttpStatusCode.OK, renovacao.StatusCode);
        Assert.True(renovacao.Headers.CacheControl?.NoStore);
        var sessao = await renovacao.Content.ReadFromJsonAsync<RespostaLogin>(Cancelamento);
        Assert.NotNull(sessao);

        using var consulta = await DadosE09.EnviarAsync(cliente, "GET", $"{Usuarios}/{usuario.Id}", sessao.AccessToken);
        Assert.Equal(HttpStatusCode.OK, consulta.StatusCode);
        using var json = await DadosE09.JsonAsync(consulta);
        Assert.Equal(usuario.Id, json.RootElement.GetProperty("id").GetGuid());

        using var logout = await DadosE09.EnviarAsync(cliente, "POST", "/api/v1/auth/logout", sessao.AccessToken);
        Assert.Equal(HttpStatusCode.NoContent, logout.StatusCode);
        using var revogado = await cliente.PostAsJsonAsync("/api/v1/auth/refresh",
            new { refreshToken = sessao.RefreshToken }, Cancelamento);
        await DadosE09.ProblemaAsync(revogado, HttpStatusCode.Unauthorized);
    }

    [Theory]
    [InlineData("ausente")]
    [InlineData("expirado")]
    [InlineData("invalido")]
    public async Task CabecalhosDeIdentidadeNaoSubstituemBearerValido(string caso)
    {
        await using var fabrica = new FabricaUsersApi();
        using var cliente = CriarCliente(fabrica);
        var id = Guid.NewGuid();
        cliente.DefaultRequestHeaders.Add("X-User-Id", id.ToString());
        cliente.DefaultRequestHeaders.Add("X-User-Role", "Administrador");
        var token = caso switch
        {
            "ausente" => null,
            "expirado" => JwtTeste.Criar(fabrica.Chaves, claims =>
            {
                claims["sub"] = id.ToString();
                claims["iat"] = claims["nbf"] = DateTimeOffset.UtcNow.AddHours(-1).ToUnixTimeSeconds();
                claims["exp"] = DateTimeOffset.UtcNow.AddMinutes(-5).ToUnixTimeSeconds();
            }),
            _ => "token-invalido"
        };

        using var resposta = await DadosE09.EnviarAsync(cliente, "GET", $"{Usuarios}/{id}", token);
        await DadosE09.ProblemaAsync(resposta, HttpStatusCode.Unauthorized);
        Assert.Contains(resposta.Headers.WwwAuthenticate, valor => valor.Scheme == "Bearer");
    }

    [Fact]
    public async Task TitularEAdministradorSaoDeterminadosPeloTokenMesmoComCabecalhosForjados()
    {
        var outro = await DadosE09.GravarUsuarioAsync(banco);
        await using var fabrica = new FabricaUsersApi(conexao: banco.Conexao);
        using var cliente = CriarCliente(fabrica);
        cliente.DefaultRequestHeaders.Add("X-User-Id", outro.Id.ToString());
        cliente.DefaultRequestHeaders.Add("X-User-Role", "Administrador");
        var comum = DadosE09.Jwt(fabrica, Guid.NewGuid());
        var rota = $"{Usuarios}/{outro.Id}";

        using var leitura = await DadosE09.EnviarAsync(cliente, "GET", rota, comum);
        await DadosE09.ProblemaAsync(leitura, HttpStatusCode.Forbidden);
        using var edicao = await DadosE09.EnviarAsync(cliente, "PUT", rota, comum, DadosE09.Edicao());
        await DadosE09.ProblemaAsync(edicao, HttpStatusCode.Forbidden);
        using var criacao = await DadosE09.EnviarAsync(cliente, "POST", $"{Usuarios}/administradores", comum, DadosE09.Cadastro());
        await DadosE09.ProblemaAsync(criacao, HttpStatusCode.Forbidden);

        var admin = DadosE09.Jwt(fabrica, Guid.NewGuid(), administrador: true);
        using var perfil = await DadosE09.EnviarAsync(cliente, "PUT", $"{rota}/perfil", admin,
            new { perfilId = PerfisSistema.AdministradorId });
        Assert.Equal(HttpStatusCode.OK, perfil.StatusCode);
        using var exclusao = await DadosE09.EnviarAsync(cliente, "DELETE", rota, admin);
        Assert.Equal(HttpStatusCode.NoContent, exclusao.StatusCode);
    }

    [Fact]
    public async Task CorrelacaoInvalidaMantemErroDeValidacaoDaApi()
    {
        await using var fabrica = new FabricaUsersApi();
        using var cliente = CriarCliente(fabrica);
        cliente.DefaultRequestHeaders.Add("X-Correlation-ID", "invalido");
        using var resposta = await cliente.PostAsJsonAsync(Usuarios, DadosE09.Cadastro(), Cancelamento);
        await DadosE09.ProblemaAsync(resposta, HttpStatusCode.BadRequest);
        using var json = await DadosE09.JsonAsync(resposta);
        Assert.True(json.RootElement.GetProperty("errors").TryGetProperty("correlationId", out _));
    }
}

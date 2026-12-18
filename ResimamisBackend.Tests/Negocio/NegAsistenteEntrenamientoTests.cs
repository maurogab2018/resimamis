using System.Net;
using System.Text;
using Microsoft.Extensions.Configuration;
using Moq;
using ResimamisBackend.Datos;
using ResimamisBackend.Negocio;
using ResimamisBackend.Negocio.Interfaces;
using ResimamisBackend.Tests.Infra;

namespace ResimamisBackend.Tests.Negocio;

/// <summary>Entrenamiento (fine-tuning) del asistente: apagado por defecto y solo con respuestas 👍.</summary>
public class NegAsistenteEntrenamientoTests
{
    private const int Dni = 46110009;

    /// <summary>Simula OpenAI: anota cada llamada y contesta lo justo para subir archivo y crear el trabajo.</summary>
    private sealed class OpenAiEntrenamiento : HttpMessageHandler
    {
        public List<string> Rutas { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            var ruta = request.RequestUri!.AbsolutePath;
            Rutas.Add(request.Method + " " + ruta);
            var json = ruta.EndsWith("/files")
                ? "{\"id\":\"file-1\"}"
                : ruta.EndsWith("/fine_tuning/jobs")
                    ? "{\"id\":\"ftjob-1\",\"status\":\"queued\"}"
                    : "{\"id\":\"ftjob-1\",\"status\":\"succeeded\",\"fine_tuned_model\":\"ft:gpt-4o-mini-2024-07-18:resimamis\"}";
            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new StringContent(json, Encoding.UTF8, "application/json")
            });
        }
    }

    private sealed class FabricaHttp(HttpMessageHandler handler) : IHttpClientFactory
    {
        public HttpClient CreateClient(string name) =>
            new(handler, disposeHandler: false) { BaseAddress = new Uri("http://openai-falso/v1/") };
    }

    private static NegAsistente Crear(ApplicationDbContext db, HttpMessageHandler handler)
    {
        var config = new ConfigurationBuilder().AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Asistente:Enabled"] = "true",
            ["Asistente:ApiKey"] = "sk-test",
        }).Build();

        return new NegAsistente(config, Mock.Of<INegUsuarios>(), Mock.Of<INegDashboard>(), Mock.Of<INegBebes>(),
            Mock.Of<INegInsumos>(), Mock.Of<INegAsistencia>(), Mock.Of<INegVoluntaria>(), Mock.Of<INegAsignacion>(),
            Mock.Of<INegVisitas>(), Mock.Of<INegMadres>(), Mock.Of<INegSalas>(), Mock.Of<INegTareas>(),
            Mock.Of<INegProveedores>(), Mock.Of<INegGenericos>(), Mock.Of<INegRegistroActividad>(),
            Mock.Of<INegNotificaciones>(), db, new FabricaHttp(handler));
    }

    private static void CargarRegistros(ApplicationDbContext db, int buenos)
    {
        for (var i = 0; i < buenos; i++)
            db.ASISTENTEREGISTRO.Add(new ASISTENTEREGISTRO { fecha = DateTime.UtcNow, dni = Dni, pregunta = $"pregunta {i}", respuesta = $"respuesta {i}", resultado = "ok", calificacion = 1 });
        db.ASISTENTEREGISTRO.Add(new ASISTENTEREGISTRO { fecha = DateTime.UtcNow, dni = Dni, pregunta = "mala", respuesta = "respuesta mala", resultado = "ok", calificacion = -1 });
        db.ASISTENTEREGISTRO.Add(new ASISTENTEREGISTRO { fecha = DateTime.UtcNow, dni = Dni, pregunta = "sin votar", respuesta = "x", resultado = "ok" });
        db.ASISTENTEREGISTRO.Add(new ASISTENTEREGISTRO { fecha = DateTime.UtcNow, dni = Dni, pregunta = "respaldo", respuesta = "y", resultado = "respaldo", calificacion = 1 });
        db.SaveChanges();
    }

    private static void Habilitar(ApplicationDbContext db)
    {
        db.PARAMETRO.Add(new PARAMETRO { clave = NegAsistente.ClaveEntrenamientoHabilitado, valor = "1" });
        db.SaveChanges();
    }

    [Fact]
    public async Task ApagadoPorDefecto_NoLlamaAOpenAi()
    {
        var db = TestDb.Crear();
        CargarRegistros(db, 12);
        var openAi = new OpenAiEntrenamiento();
        var neg = Crear(db, openAi);

        Assert.False(neg.ObtenerEstadoEntrenamiento(Dni).Habilitado);
        var ex = await Assert.ThrowsAsync<ApplicationException>(() => neg.IniciarEntrenamiento(Dni));
        Assert.Contains("deshabilitado", ex.Message);
        Assert.Empty(openAi.Rutas);
    }

    [Fact]
    public void ArchivoDeEntrenamiento_SoloUsaRespuestasBuenas()
    {
        var db = TestDb.Crear();
        CargarRegistros(db, 3);
        var neg = Crear(db, new OpenAiEntrenamiento());

        var lineas = neg.ArmarArchivoEntrenamiento().Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal(3, lineas.Length);
        Assert.All(lineas, l => Assert.Contains("\"role\":\"system\"", l));
        Assert.DoesNotContain(lineas, l => l.Contains("respuesta mala") || l.Contains("sin votar") || l.Contains("respaldo"));
    }

    [Fact]
    public async Task ConPocosEjemplos_NoEntrena()
    {
        var db = TestDb.Crear();
        Habilitar(db);
        CargarRegistros(db, 5);
        var openAi = new OpenAiEntrenamiento();

        await Assert.ThrowsAsync<ApplicationException>(() => Crear(db, openAi).IniciarEntrenamiento(Dni));
        Assert.Empty(openAi.Rutas);
    }

    [Fact]
    public async Task Habilitado_SubeArchivo_LanzaTrabajo_YUsaElModeloEntrenado()
    {
        var db = TestDb.Crear();
        Habilitar(db);
        CargarRegistros(db, 12);
        var openAi = new OpenAiEntrenamiento();
        var neg = Crear(db, openAi);

        var inicio = await neg.IniciarEntrenamiento(Dni);
        Assert.Equal("ftjob-1", inicio.TrabajoId);
        Assert.Equal("queued", inicio.EstadoTrabajo);
        Assert.Equal(new[] { "POST /v1/files", "POST /v1/fine_tuning/jobs" }, openAi.Rutas);

        var fin = await neg.ActualizarEntrenamiento(Dni);
        Assert.Equal("ft:gpt-4o-mini-2024-07-18:resimamis", fin.ModeloEntrenado);
        Assert.Equal("ft:gpt-4o-mini-2024-07-18:resimamis", neg.ObtenerEstado().Modelo);
    }
}

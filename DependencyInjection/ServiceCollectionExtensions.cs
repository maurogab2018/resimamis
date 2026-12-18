using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using ResimamisBackend.Datos;
using ResimamisBackend.Datos.Interfaces;
using ResimamisBackend.Negocio;
using ResimamisBackend.Negocio.Interfaces;

namespace ResimamisBackend.DependencyInjection;

public static class ServiceCollectionExtensions
{
    public static IServiceCollection AddResimamisServices(this IServiceCollection services)
    {
        // Repositorios (Estado primero; luego sin deps anidadas; luego con deps)
        services.AddScoped<IEstadoRepositorio, EstadoRepositorio>();
        services.AddScoped<IGenericosRepositorio, GenericosRepositorio>();
        services.AddScoped<IProveedorRepositorio, ProveedorRepositorio>();
        services.AddScoped<IHorarioRepositorio, HorarioRepositorio>();
        services.AddScoped<ISalaRepositorio, SalaRepositorio>();
        services.AddScoped<ITareaRepositorio, TareaRepositorio>();
        services.AddScoped<IMadreRepositorio, MadreRepositorio>();
        services.AddScoped<IVoluntariaRepositorio, VoluntariaRepositorio>();
        services.AddScoped<IBebeRepositorio, BebeRepositorio>();
        services.AddScoped<IAsistenciaRepositorio, AsistenciaRepositorio>();
        services.AddScoped<IUsuarioRepositorio, UsuarioRepositorio>();
        services.AddScoped<IInsumoRepositorio, InsumoRepositorio>();
        services.AddScoped<IAsignacionRepositorio, AsignacionRepositorio>();
        services.AddScoped<IVisitaRepositorio, VisitaRepositorio>();
        services.AddScoped<IDashboardRepositorio, DashboardRepositorio>();
        services.AddScoped<IEstadisticasAvanzadasRepositorio, EstadisticasAvanzadasRepositorio>();

        // Servicios de negocio
        services.AddHttpContextAccessor();
        services.AddScoped<INegRegistroActividad, NegRegistroActividad>();
        services.AddScoped<INegGenericos, NegGenericos>();
        services.AddScoped<INegProveedores, NegProveedores>();
        services.AddScoped<INegSalas, NegSalas>();
        services.AddScoped<INegTareas, NegTareas>();
        services.AddScoped<INegUsuarios, NegUsuarios>();
        services.AddScoped<INegBebes, NegBebes>();
        services.AddScoped<INegMadres, NegMadres>();
        services.AddScoped<INegHorariosVoluntaria, NegHorariosVoluntaria>();
        services.AddScoped<INegAsistencia, NegAsistencia>();
        services.AddScoped<INegVoluntaria, NegVoluntaria>();
        services.AddScoped<INegVisitas, NegVisitas>();
        services.AddScoped<INegInsumos, NegInsumos>();
        services.AddScoped<INegAsignacion, NegAsignacion>();
        services.AddScoped<INegEnvioMail, NegEnvioMail>();
        services.AddScoped<INegNotificaciones, NegNotificaciones>();
        services.AddScoped<INegDashboard, NegDashboard>();
        services.AddScoped<INegEstadisticasAvanzadas, NegEstadisticasAvanzadas>();
        services.AddScoped<INegAsistente, NegAsistente>();
        services.AddScoped<INegConsentimiento, NegConsentimiento>();
        services.AddHostedService<CierreAbrazosDiarioServicio>();
        services.AddHostedService<RecordatorioTurnoServicio>();
        services.AddHttpClient("OpenAI", (sp, client) =>
        {
            var config = sp.GetRequiredService<IConfiguration>();
            var timeoutSeconds = config.GetValue("Asistente:HttpTimeoutSeconds", 180);
            if (timeoutSeconds < 30)
                timeoutSeconds = 30;
            var baseUrl = config["Asistente:BaseUrl"];
            if (string.IsNullOrWhiteSpace(baseUrl))
                baseUrl = "https://api.openai.com/v1/";
            client.BaseAddress = new Uri(baseUrl.TrimEnd('/') + "/");
            client.Timeout = TimeSpan.FromSeconds(timeoutSeconds);
        });

        return services;
    }
}

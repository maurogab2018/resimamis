using Microsoft.AspNetCore.Mvc.Filters;
using Microsoft.EntityFrameworkCore;
using ResimamisBackend.Datos;
using ResimamisBackend.Entidades;
using ResimamisBackend.Negocio;
using ResimamisBackend.Negocio.Interfaces;
using System.Security.Claims;

namespace ResimamisBackend.Controllers
{
    /// <summary>Quién es la usuaria autenticada y qué puede tocar.</summary>
    internal static class Permisos
    {
        public const string SinPermiso = "No tiene permisos para esta operación.";

        public static int Dni(ClaimsPrincipal user)
        {
            var claim = user.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? user.FindFirst(ClaimTypes.Name)?.Value;
            return int.TryParse(claim, out var dni) ? dni : 0;
        }

        public static bool EsCoordinadora(HttpContext http) =>
            http.RequestServices.GetRequiredService<INegUsuarios>().EsCoordinadoraPorDni(Dni(http.User));

        public static int? IdVoluntaria(HttpContext http) =>
            http.RequestServices.GetRequiredService<INegUsuarios>().IdVoluntariaPorDni(Dni(http.User));
    }

    /// <summary>Solo coordinadoras: una voluntaria recibe 403 aunque llame a la API por fuera de la app.</summary>
    [AttributeUsage(AttributeTargets.Class | AttributeTargets.Method)]
    public sealed class SoloCoordinadoraAttribute : Attribute, IAuthorizationFilter
    {
        public void OnAuthorization(AuthorizationFilterContext context)
        {
            if (context.HttpContext.User.Identity?.IsAuthenticated == true && !Permisos.EsCoordinadora(context.HttpContext))
                context.Result = ApiResults.Forbidden(Permisos.SinPermiso);
        }
    }

    /// <summary>
    /// La propia voluntaria o una coordinadora. Mira los argumentos de la acción: ids de voluntaria,
    /// ids de asignación (que tiene que ser suya) o las filas de horario / insumos del body.
    /// </summary>
    [AttributeUsage(AttributeTargets.Method)]
    public sealed class PropiaOCoordinadoraAttribute : ActionFilterAttribute
    {
        /// <summary>Nombre del parámetro con el id de la voluntaria (si la acción lo recibe suelto).</summary>
        public string? Voluntaria { get; set; }

        /// <summary>Nombre del parámetro con el id de la asignación (si la acción lo recibe suelto).</summary>
        public string? Asignacion { get; set; }

        public override void OnActionExecuting(ActionExecutingContext context)
        {
            var http = context.HttpContext;
            if (Permisos.EsCoordinadora(http))
                return;

            var idPropio = Permisos.IdVoluntaria(http);
            var idsVoluntarias = new List<int>();
            var idsAsignaciones = new List<int>();
            foreach (var (nombre, valor) in context.ActionArguments)
            {
                switch (valor)
                {
                    case int id when nombre == Voluntaria: idsVoluntarias.Add(id); break;
                    case int id when nombre == Asignacion: idsAsignaciones.Add(id); break;
                    case ResquestFinalizarAbrazo fin: idsAsignaciones.Add(fin.idAsignacion); break;
                    case List<RequestDetalleAsignacion> filas:
                        idsAsignaciones.AddRange(filas.Where(f => f?.idAsignacion != null).Select(f => f.idAsignacion!.Value));
                        break;
                    case List<HorarioVoluntaria> horarios:
                        idsVoluntarias.AddRange(horarios.Where(h => h != null && h.IdVoluntaria > 0).Select(h => h.IdVoluntaria));
                        break;
                }
            }

            var ajena = idPropio == null || idsVoluntarias.Any(id => id != idPropio);
            if (!ajena && idsAsignaciones.Count > 0)
            {
                // Las que no existen siguen de largo: la acción responde 404 como siempre.
                var db = http.RequestServices.GetRequiredService<ApplicationDbContext>();
                ajena = db.ASIGNACION.AsNoTracking()
                    .Any(a => idsAsignaciones.Contains(a.idAsignacion) && a.idVoluntaria != idPropio);
            }

            if (ajena)
                context.Result = ApiResults.Forbidden(Permisos.SinPermiso);
        }
    }
}

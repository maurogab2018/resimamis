using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ResimamisBackend.Datos;
using ResimamisBackend.Entidades;
using ResimamisBackend.Negocio;
using ResimamisBackend.Negocio.Interfaces;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;

namespace ResimamisBackend.Controllers
{
    [Authorize]
    [Route("api/[controller]")]
    [ApiController]
    public class VoluntariaController(INegVoluntaria negVoluntaria, INegNotificaciones negNotificaciones) : ControllerBase
    {
        /// <summary>La coordinadora le manda un mail a la voluntaria (botón "Enviar mail" del listado).</summary>
        [HttpPost("id/{Id}/mail")]
        public IActionResult EnviarMail(int Id, [FromBody] RequestMailVoluntaria body)
        {
            try
            {
                var claim = User.FindFirst(System.Security.Claims.ClaimTypes.NameIdentifier)?.Value
                    ?? User.FindFirst(System.Security.Claims.ClaimTypes.Name)?.Value;
                if (!int.TryParse(claim, out var dni))
                    return ApiResults.Unauthorized();
                var resultado = negNotificaciones.EnviarMailAVoluntaria(dni, Id, body?.asunto ?? "", body?.mensaje ?? "");
                return ApiResults.Success(resultado);
            }
            catch (ForbiddenException ex) { return ApiResults.Forbidden(ex.Message); }
            catch (NotFoundException ex) { return ApiResults.NotFound(ex.Message); }
            catch (ApplicationException ex) { return ApiResults.BadRequest(ex.Message); }
            catch (Exception ex)
            {
                Console.WriteLine($"[mail voluntaria] error: {ex.Message}");
                return ApiResults.InternalServerError();
            }
        }

        private static readonly JsonSerializerOptions VoluntariaJsonOptions = new()
        {
            PropertyNameCaseInsensitive = true,
            PropertyNamingPolicy = JsonNamingPolicy.CamelCase,
            NumberHandling = JsonNumberHandling.AllowReadingFromString
        };

        private static readonly HashSet<string> PropsIgnorarEnBody = new(StringComparer.OrdinalIgnoreCase)
        {
            "horarios", "rol", "estado", "estadoDetalle", "rolInfo", "asignaciones", "asistencias"
        };

        private static (VOLUNTARIA voluntaria, List<HorarioVoluntaria>? horarios) LeerVoluntariaDesdeBody(
            JsonElement body, bool esAlta)
        {
            var payload = body.ValueKind == JsonValueKind.Object && body.TryGetProperty("data", out var data)
                ? data
                : body;

            using var stream = new MemoryStream();
            using (var writer = new Utf8JsonWriter(stream))
            {
                writer.WriteStartObject();
                foreach (var prop in payload.EnumerateObject())
                {
                    if (PropsIgnorarEnBody.Contains(prop.Name))
                        continue;

                    if (esAlta && prop.Name.Equals("idVoluntaria", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (esAlta && prop.Name.Equals("idEstado", StringComparison.OrdinalIgnoreCase))
                        continue;

                    if (esAlta && prop.Name.Equals("idRol", StringComparison.OrdinalIgnoreCase))
                        continue;

                    prop.WriteTo(writer);
                }

                writer.WriteEndObject();
            }

            var json = Encoding.UTF8.GetString(stream.ToArray());
            var voluntaria = JsonSerializer.Deserialize<VOLUNTARIA>(json, VoluntariaJsonOptions)
                ?? throw new ApplicationException("Voluntaria inválida.");

            return (voluntaria, LeerHorariosDesdeBody(payload));
        }

        private static List<HorarioVoluntaria>? LeerHorariosDesdeBody(JsonElement payload)
        {
            if (!payload.TryGetProperty("horarios", out var horariosEl)
                || horariosEl.ValueKind != JsonValueKind.Array)
                return null;

            var list = new List<HorarioVoluntaria>();
            foreach (var item in horariosEl.EnumerateArray())
            {
                if (item.ValueKind != JsonValueKind.Object)
                    continue;

                var h = new HorarioVoluntaria();

                if (item.TryGetProperty("idDia", out var idDia) && idDia.ValueKind == JsonValueKind.Number)
                    h.IdDia = idDia.GetInt32();

                if (item.TryGetProperty("idHorario", out var idHorario) && idHorario.ValueKind == JsonValueKind.Number)
                    h.IdHorario = idHorario.GetInt32();

                if (item.TryGetProperty("turno", out var turno) && turno.ValueKind == JsonValueKind.String)
                    h.Turno = turno.GetString() ?? string.Empty;

                if (h.IdDia > 0 || h.IdHorario > 0 || !string.IsNullOrWhiteSpace(h.Turno))
                    list.Add(h);
            }

            return list.Count > 0 ? list : null;
        }

        [HttpGet]
        public IActionResult Get()
        {
            try
            {
                var listadoVoluntaria = negVoluntaria.listarVoluntarias();
                return ApiResults.Success(listadoVoluntaria);
            }
            catch (NotFoundException ex)
            {
                return ApiResults.NotFound(ex.Message);
            }
            catch (ApplicationException exa)
            {
                return ApiResults.BadRequest(exa.Message);
            }
            catch (Exception ex)
            {
                return ApiResults.InternalServerError();
            }

        }

        [HttpGet("libres")]
        public IActionResult GetLibres()
        {
            try
            {
                var listadoVoluntariasLibres = negVoluntaria.listarVoluntariasLibres1();
                return ApiResults.Success(listadoVoluntariasLibres);
            }
            catch (NotFoundException ex)
            {
                return ApiResults.NotFound(ex.Message);
            }
            catch (ApplicationException exa)
            {
                return ApiResults.BadRequest(exa.Message);
            }
            catch (Exception ex)
            {
                return ApiResults.InternalServerError();
            }

        }
        [HttpGet("estados")]
        public IActionResult GetEstados()
        {
            try
            {
                var listadoEstadosVoluntarias = negVoluntaria.devolverEstadosVoluntarias();
                return ApiResults.Success(listadoEstadosVoluntarias.Select(e=> new {idEstado=e.idEstado,nombre=e.nombre,descripcion=e.descripcion,idAmbito=e.idAmbito}).ToList());
            }
            catch (NotFoundException ex)
            {
                return ApiResults.NotFound(ex.Message);
            }
            catch (ApplicationException exa)
            {
                return ApiResults.BadRequest(exa.Message);
            }
            catch (Exception ex)
            {
                return ApiResults.InternalServerError();
            }

        }

        [HttpGet("id/{Id}")]
        public IActionResult GetVoluntaria(int Id)
        {
            try
            {
                var voluntariaDni = negVoluntaria.consultarVoluntariaDetalle(Id);
                return ApiResults.Success(voluntariaDni);
            }
            catch (NotFoundException ex)
            {
                return ApiResults.NotFound(ex.Message);
            }
            catch (ApplicationException exa)
            {
                return ApiResults.BadRequest(exa.Message);
            }
            catch (Exception ex)
            {
                return ApiResults.InternalServerError();
            }

        }

        [PropiaOCoordinadora(Voluntaria = "Id")]
        [HttpPut("id/{Id}")]
        public IActionResult Put(VOLUNTARIA voluntaria, int Id)
        {
            try
            {
                // El estado lo maneja coordinación: desde el propio perfil no se cambia (ni para salir de
                // una licencia ni para darse de baja).
                if (voluntaria != null && Permisos.IdVoluntaria(HttpContext) == Id)
                    voluntaria.IdEstado = null;
                var resultado = negVoluntaria.modificarVoluntaria(voluntaria!, Id);
                return ApiResults.Success(resultado);
            }
            catch (NotFoundException ex)
            {
                return ApiResults.NotFound(ex.Message);
            }
            catch (ConflictException ex)
            {
                return ApiResults.Conflict(ex.Message);
            }
            catch (ApplicationException exa)
            {
                return ApiResults.BadRequest(exa.Message);
            }
            catch (Exception ex)
            {
                return ApiResults.InternalServerError();
            }

        }


        [SoloCoordinadora]
        [HttpPost("delete")]
        public IActionResult Delete(int idVoluntaria)
        {
            try
            {
                // Quien se da de baja pierde el acceso: que no se deje afuera sola.
                if (Permisos.IdVoluntaria(HttpContext) == idVoluntaria)
                    return ApiResults.BadRequest("No podés darte de baja a vos misma.");
                var registroVoluntaria = negVoluntaria.eliminarVoluntaria(idVoluntaria);
                return ApiResults.Success(registroVoluntaria);
            }
            catch (NotFoundException ex)
            {
                return ApiResults.NotFound(ex.Message);
            }
            catch (ConflictException ex)
            {
                return ApiResults.Conflict(ex.Message);
            }
            catch (ApplicationException exa)
            {
                return ApiResults.BadRequest(exa.Message);
            }
            catch (Exception ex)
            {
                return ApiResults.InternalServerError();
            }

        }

        [SoloCoordinadora]
        [HttpPost]
        public IActionResult Post([FromBody] JsonElement body)
        {
            try
            {
                var (voluntaria, horarios) = LeerVoluntariaDesdeBody(body, esAlta: true);
                var registroVoluntaria = negVoluntaria.registrarVoluntaria(voluntaria, horarios);
                return ApiResults.Success(registroVoluntaria);
            }
            catch (NotFoundException ex)
            {
                return ApiResults.NotFound(ex.Message);
            }
            catch (ConflictException ex)
            {
                return ApiResults.Conflict(ex.Message);
            }
            catch (ApplicationException exa)
            {
                return ApiResults.BadRequest(exa.Message);
            }
            catch (Exception ex)
            {
                return ApiResults.InternalServerError();
            }

        }



    }
}

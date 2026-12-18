using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using ResimamisBackend.Entidades;
using ResimamisBackend.Negocio.Interfaces;
using System.Security.Claims;

namespace ResimamisBackend.Controllers
{
    /// <summary>Firma del consentimiento de voluntarias y coordinadoras.</summary>
    [Authorize]
    [Route("api/[controller]")]
    [ApiController]
    public class ConsentimientoController(INegConsentimiento negConsentimiento) : ControllerBase
    {
        private int Dni()
        {
            var claim = User.FindFirst(ClaimTypes.NameIdentifier)?.Value ?? User.FindFirst(ClaimTypes.Name)?.Value;
            if (string.IsNullOrWhiteSpace(claim) || !int.TryParse(claim, out var dni))
                throw new ApplicationException("No se pudo identificar al usuario autenticado.");
            return dni;
        }

        /// <summary>IP real del cliente: detrás del proxy del hosting viene en X-Forwarded-For.</summary>
        private string? IpCliente()
        {
            var reenviada = Request.Headers["X-Forwarded-For"].ToString();
            if (!string.IsNullOrWhiteSpace(reenviada))
                return reenviada.Split(',')[0].Trim();
            return HttpContext.Connection.RemoteIpAddress?.ToString();
        }

        /// <summary>Texto vigente y si la usuaria autenticada ya lo firmó.</summary>
        [HttpGet("estado")]
        public IActionResult Estado() =>
            Ejecutar(() => ApiResults.Success(negConsentimiento.ObtenerEstado(Dni())));

        /// <summary>Registra la firma de la usuaria autenticada.</summary>
        [HttpPost("firmar")]
        [RequestSizeLimit(1_000_000)]
        public IActionResult Firmar([FromBody] ConsentimientoFirmarRequest request) =>
            Ejecutar(() => ApiResults.Success(
                negConsentimiento.Firmar(Dni(), request, IpCliente(), Request.Headers.UserAgent.ToString())));

        /// <summary>Firmas registradas (solo coordinadoras).</summary>
        [HttpGet("firmas")]
        public IActionResult Firmas() =>
            Ejecutar(() => ApiResults.Success(negConsentimiento.ListarFirmas(Dni())));

        /// <summary>Imagen PNG de una firma (coordinadoras o la propia usuaria).</summary>
        [HttpGet("firmas/{id:int}/imagen")]
        public IActionResult Imagen(int id) =>
            Ejecutar(() => File(negConsentimiento.ObtenerImagenFirma(Dni(), id), "image/png"));

        private static IActionResult Ejecutar(Func<IActionResult> accion)
        {
            try
            {
                return accion();
            }
            catch (ForbiddenException ex)
            {
                return ApiResults.Forbidden(ex.Message);
            }
            catch (NotFoundException ex)
            {
                return ApiResults.NotFound(ex.Message);
            }
            catch (ApplicationException ex)
            {
                return ApiResults.BadRequest(ex.Message);
            }
            catch (Exception ex)
            {
                return ApiResults.InternalServerError(ex.Message);
            }
        }
    }
}

using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Mvc;
using ResimamisBackend.Datos;
using ResimamisBackend.Entidades;
using ResimamisBackend.Negocio.Interfaces;

namespace ResimamisBackend.Controllers
{
    [Authorize]
    [Route("api/[controller]")]
    [ApiController]
    public class MadreController(INegMadres neg_Madres) : ControllerBase
    {
        // GET: MadreController
        // GET: api/<ErroresController>
        [SoloCoordinadora]
        [HttpGet]
        public IActionResult Get()
        {
            try
            {
                var listadoMadres = neg_Madres.listarMadres();
                return ApiResults.Success(listadoMadres);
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

        [HttpGet("estadisticaLocalidades")]
        public IActionResult GetEstadisticas()
        {
            try
            {
                var resultado = neg_Madres.devolverEstadisticasLocalidades();
                return ApiResults.Success(resultado);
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

        [SoloCoordinadora]
        [HttpGet("id/{Id}")]
        public IActionResult GetMadre(int Id)
        {
            try
            {
                var madreDni = neg_Madres.consultarMadre(Id);
                return ApiResults.Success(madreDni);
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

        /// <summary>
        /// Busca una madre activa por DNI (con sus bebés) para asociarle un bebé nuevo sin volver a
        /// registrarla. El alta del bebé es <c>POST api/Bebe</c> con <c>idMadre</c>.
        /// </summary>
        [SoloCoordinadora]
        [HttpGet("dni/{dni}")]
        public IActionResult GetMadrePorDni(int dni)
        {
            try
            {
                var madre = neg_Madres.consultarMadrePorDni(dni);
                return ApiResults.Success(madre);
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

        [SoloCoordinadora]
        [HttpPost]
        public IActionResult Post(MADRE Madre)
        {
            try
            {
                var resultado = neg_Madres.registrarMadre(Madre);

                if (resultado.Exito)
                    return ApiResults.Success(true);

                return ApiResults.ValidationError(resultado.Errores);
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

        [SoloCoordinadora]
        [HttpPut("id/{Id}")]
        public IActionResult Put(MADRE madre, int Id)
        {
            try
            {
                var resultado = neg_Madres.modificarMadre(madre, Id, out var madreActualizada);

                if (!resultado.Exito)
                    return ApiResults.ValidationError(resultado.Errores);

                return ApiResults.Success(madreActualizada);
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

        [SoloCoordinadora]
        [HttpPost("delete")]
        public IActionResult Delete(int idMadre)
        {
            try
            {
                var ok = neg_Madres.eliminarMadre(idMadre);
                return ApiResults.Success(ok);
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

        [HttpGet("estadisticaEdadesMadre")]
        public IActionResult GetEstadisticasEdadesMadres()
        {
            try
            {
                var resultado = neg_Madres.devolverEstadisticasEdadesMadres();
                return ApiResults.Success(resultado);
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


    }
}

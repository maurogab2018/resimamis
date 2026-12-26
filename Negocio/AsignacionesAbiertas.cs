using Microsoft.EntityFrameworkCore;
using ResimamisBackend.Datos;
using ResimamisBackend.Entidades;

namespace ResimamisBackend.Negocio
{
    /// <summary>
    /// Reglas compartidas sobre las asignaciones sin terminar de hoy: qué estado le corresponde a la
    /// voluntaria según lo que tiene abierto, y qué pasa con ellas cuando alguien se da de baja.
    /// </summary>
    internal static class AsignacionesAbiertas
    {
        private static readonly string[] EstadosNoOperativos = { "Eliminado", "Inactiva", "Licencia", "Carpeta médica" };

        /// <summary>El primero de los nombres que exista (producción y seed usan nombres distintos).</summary>
        private static int? IdEstado(ApplicationDbContext db, string ambito, params string[] nombres)
        {
            foreach (var nombre in nombres)
            {
                var id = db.ESTADO.AsNoTracking()
                    .Where(e => e.ambito.nombre == ambito && e.nombre == nombre)
                    .Select(e => (int?)e.idEstado)
                    .FirstOrDefault();
                if (id != null)
                    return id;
            }
            return null;
        }

        /// <summary>Asignaciones de hoy sin terminar ni eliminar.</summary>
        public static IQueryable<ASIGNACION> DeHoy(ApplicationDbContext db)
        {
            var (inicioHoyUtc, _) = NegConversorFecha.RangoDiaHoyArgentinaEnUtc();
            var idElim = IdEstado(db, "Asignaciones", "Eliminado") ?? 0;
            return db.ASIGNACION.Where(a =>
                a.fechaHoraFin == null && a.idEstado != idElim && a.fechaHoraAsignacion >= inicioHoyUtc);
        }

        public static bool EsNoOperativa(ApplicationDbContext db, int? idEstadoVoluntaria) =>
            idEstadoVoluntaria.HasValue && db.ESTADO.AsNoTracking().Any(e =>
                e.idEstado == idEstadoVoluntaria && e.ambito.nombre == "Voluntarias" && EstadosNoOperativos.Contains(e.nombre));

        /// <summary>
        /// Recalcula el estado de la voluntaria: Abrazando si tiene un abrazo empezado, Asignada
        /// si tiene una tarea o algo pendiente, Disponible si no le queda nada. No toca a quien está de baja o de
        /// licencia. Hay que guardar antes los cambios de las asignaciones.
        /// </summary>
        public static void RecalcularVoluntaria(ApplicationDbContext db, int idVoluntaria)
        {
            var voluntaria = db.VOLUNTARIA.FirstOrDefault(v => v.IdVoluntaria == idVoluntaria);
            if (voluntaria == null || EsNoOperativa(db, voluntaria.IdEstado))
                return;

            var abiertas = DeHoy(db).AsNoTracking()
                .Where(a => a.idVoluntaria == idVoluntaria)
                .Select(a => new { Empezada = a.fechaHoraInicio != null, EsAbrazo = a.idBebe != null })
                .ToList();
            // Mismos nombres que EstadoRepositorio (ObtenerIdVoluntaria...).
            var idNuevo = abiertas.Any(a => a.Empezada && a.EsAbrazo) ? IdEstado(db, "Voluntarias", "Abrazando")
                : abiertas.Count > 0 ? IdEstado(db, "Voluntarias", "Asignada", "Ayudando")
                : IdEstado(db, "Voluntarias", "Disponible", "Activa");

            if (idNuevo is int idEstado)
                voluntaria.IdEstado = idEstado;
            db.SaveChanges();
        }

        /// <summary>
        /// Antes de sacar a una voluntaria (baja o licencia): con un abrazo empezado no se puede; lo
        /// que tenía pendiente se cancela y sus bebés vuelven a quedar disponibles.
        /// </summary>
        public static void CancelarPendientesDeVoluntaria(ApplicationDbContext db, int idVoluntaria)
        {
            var abiertas = DeHoy(db).Where(a => a.idVoluntaria == idVoluntaria).ToList();
            if (abiertas.Any(a => a.fechaHoraInicio != null))
                throw new ConflictException("La voluntaria tiene un abrazo o tarea en curso: finalizalo antes de darla de baja o pasarla a licencia.");

            Cancelar(db, abiertas);
        }

        /// <summary>
        /// Antes de la baja de un bebé. En el egreso (<paramref name="permitirEnCurso"/>) el abrazo que
        /// ya empezó sigue y se finaliza normalmente.
        /// </summary>
        public static void CancelarPendientesDeBebe(ApplicationDbContext db, int idBebe, bool permitirEnCurso)
        {
            var abiertas = DeHoy(db).Where(a => a.idBebe == idBebe).ToList();
            if (!permitirEnCurso && abiertas.Any(a => a.fechaHoraInicio != null))
                throw new ConflictException("El bebé tiene un abrazo en curso: finalizalo antes de darlo de baja.");

            Cancelar(db, abiertas.Where(a => a.fechaHoraInicio == null).ToList());
        }

        private static void Cancelar(ApplicationDbContext db, List<ASIGNACION> pendientes)
        {
            if (pendientes.Count == 0)
                return;

            var idElim = IdEstado(db, "Asignaciones", "Eliminado")
                ?? throw new ApplicationException("Estado Eliminado inexistente (Asignaciones).");
            foreach (var asignacion in pendientes)
                asignacion.idEstado = idElim;
            db.SaveChanges();

            var idSinAbrazar = IdEstado(db, "Bebes", "Sin abrazar");
            var idBebeElim = IdEstado(db, "Bebes", "Eliminado");
            foreach (var idBebe in pendientes.Where(a => a.idBebe.HasValue).Select(a => a.idBebe!.Value).Distinct())
            {
                var bebe = db.BEBE.FirstOrDefault(b => b.ID == idBebe);
                if (bebe != null && bebe.FechaSalida == null && bebe.IdEstado != idBebeElim && idSinAbrazar.HasValue
                    && !DeHoy(db).Any(a => a.idBebe == idBebe))
                    bebe.IdEstado = idSinAbrazar;
            }
            db.SaveChanges();

            foreach (var idVoluntaria in pendientes.Select(a => a.idVoluntaria).Distinct())
                RecalcularVoluntaria(db, idVoluntaria);
        }
    }
}

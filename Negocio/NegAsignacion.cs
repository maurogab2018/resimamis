using Microsoft.EntityFrameworkCore;
using ResimamisBackend.Datos;
using ResimamisBackend.Datos.Interfaces;
using ResimamisBackend.Entidades;
using ResimamisBackend.Negocio.Interfaces;

namespace ResimamisBackend.Negocio
{
    public class NegAsignacion : INegAsignacion
    {
        private readonly IBebeRepositorio bebeRepositorio;
        private readonly IVoluntariaRepositorio voluntariaRepositorio;
        private readonly IAsignacionRepositorio asignacionRepositorio;
        private readonly IEstadoRepositorio estadoRepositorio;
        private readonly INegTareas negTareas;
        private readonly INegUsuarios negUsuarios;
        private readonly ApplicationDbContext db;
        private readonly INegRegistroActividad registroActividad;

        public NegAsignacion(
            IBebeRepositorio bebeRepositorio,
            IVoluntariaRepositorio voluntariaRepositorio,
            IAsignacionRepositorio asignacionRepositorio,
            IEstadoRepositorio estadoRepositorio,
            INegTareas negTareas,
            INegUsuarios negUsuarios,
            ApplicationDbContext db,
            INegRegistroActividad registroActividad)
        {
            this.registroActividad = registroActividad;
            this.bebeRepositorio = bebeRepositorio;
            this.voluntariaRepositorio = voluntariaRepositorio;
            this.asignacionRepositorio = asignacionRepositorio;
            this.estadoRepositorio = estadoRepositorio;
            this.negTareas = negTareas;
            this.negUsuarios = negUsuarios;
            this.db = db;
        }

        private void AsegurarAsignacionNoEliminada(ASIGNACION asignacion)
        {
            var idElim = estadoRepositorio.ObtenerIdEstadoEliminado("Asignaciones");
            if (asignacion.idEstado == idElim)
                throw new ApplicationException("La asignación fue eliminada.");
        }

        /// <summary>
        /// Estados de voluntaria que un cierre o una liberación no deben pisar con "Disponible":
        /// antes una voluntaria en Licencia volvía a figurar disponible al cerrarse un abrazo.
        /// </summary>
        private HashSet<int> IdsEstadosVoluntariaNoOperativa() =>
            db.ESTADO.AsNoTracking()
                .Where(e => e.ambito.nombre == "Voluntarias"
                            && (e.nombre == "Eliminado" || e.nombre == "Inactiva"
                                || e.nombre == "Licencia" || e.nombre == "Carpeta médica"))
                .Select(e => e.idEstado)
                .ToHashSet();

        /// <summary>Bebé egresado (fecha de salida) o dado de baja: no se abraza ni vuelve a "Sin abrazar".</summary>
        private bool BebeFueraDelPrograma(BEBE bebe) =>
            bebe.FechaSalida.HasValue
            || bebe.IdEstado == estadoRepositorio.ObtenerIdEstadoEliminado("Bebes");

        /// <summary>Pasa la voluntaria a Disponible salvo que esté de baja, inactiva o de licencia.</summary>
        private void PonerVoluntariaDisponible(VOLUNTARIA voluntaria)
        {
            if (voluntaria.IdEstado.HasValue && IdsEstadosVoluntariaNoOperativa().Contains(voluntaria.IdEstado.Value))
                return;
            voluntaria.IdEstado = estadoRepositorio.ObtenerIdVoluntariaDisponible();
        }

        private static string NombreCompletoVoluntaria(VOLUNTARIA? voluntaria) =>
            voluntaria == null ? string.Empty : $"{voluntaria.Nombre} {voluntaria.Apellido}".Trim();

        private static string? NombreCompletoBebe(BEBE? bebe) =>
            bebe == null ? null : $"{bebe.nombre} {bebe.apellido}".Trim();

        private static string? NombreSalaBebe(BEBE? bebe) =>
            bebe?.Sala?.Nombre ?? bebe?.NombreSala;

        private List<DetalleAsignacionResumido> ObtenerDetallesResumidos(int idAsignacion) =>
            db.DETALLEASIGNACION
                .Where(d => d.idAsignacion == idAsignacion)
                .Select(d => new DetalleAsignacionResumido
                {
                    cantidad = d.cantidad,
                    idInsumo = d.idInsumo,
                    nombreInsumo = d.nombreInsumo ?? string.Empty,
                    fechaEntrega = d.fechaEntrega
                })
                .ToList();

        private RespuestaAsignaciones MapearRespuestaAsignacion(ASIGNACION a) =>
            new()
            {
                idAsignacion = a.idAsignacion,
                idTarea = a.idTarea,
                idBebe = a.idBebe,
                idVoluntaria = a.idVoluntaria,
                nombreBebe = NombreCompletoBebe(a.bebe),
                nombreTarea = a.tarea?.nombre,
                nombreVoluntaria = NombreCompletoVoluntaria(a.voluntaria),
                fechaHoraAsignacion = a.fechaHoraAsignacion,
                fechaHoraFin = a.fechaHoraFin,
                fechaHoraInicio = a.fechaHoraInicio,
                estadoAsignacion = a.estado?.nombre ?? a.idEstado.ToString(),
                comentario = a.comentario,
                sala = a.bebe?.IdSala,
                nombreSala = NombreSalaBebe(a.bebe),
                detalles = ObtenerDetallesResumidos(a.idAsignacion)
            };


        // En fila y en una transacción: una tarea "única" se asignaba varias veces a la vez y, si fallaba una tarea, las anteriores quedaban creadas.
        public List<RespuestaAsignaciones> generarAsiganacionTareasPorId(RequestAsignacionTareas requestAsignacion) =>
            BloqueosDb.Ejecutar(db, BloqueosDb.Abrazos, () => generarAsiganacionTareasPorIdSinBloqueo(requestAsignacion));

        private List<RespuestaAsignaciones> generarAsiganacionTareasPorIdSinBloqueo(RequestAsignacionTareas requestAsignacion)
        {
            if (requestAsignacion.idVoluntarias == null || requestAsignacion.idVoluntarias.Count == 0)
                throw new ApplicationException("Debe indicar al menos una voluntaria.");
            if (requestAsignacion.idTareas == null || requestAsignacion.idTareas.Count == 0)
                throw new ApplicationException("Debe indicar al menos una tarea.");
            if (requestAsignacion.idVoluntarias.Any(id => id <= 0))
                throw new ApplicationException("Hay voluntarias con id inválido.");
            if (requestAsignacion.idTareas.Any(id => id <= 0))
                throw new ApplicationException("Hay tareas con id inválido.");

            var fechaHoy = NegConversorFecha.ObtenerFechaArgentina();
            var (diaInicio, diaFin) = NegConversorFecha.RangoDiaHoyArgentinaEnUtc();

            var idsTareas = requestAsignacion.idTareas.Distinct().ToList();
            var idsVoluntarias = requestAsignacion.idVoluntarias.Distinct().ToList();

            var tareas = db.TAREA.Where(t => idsTareas.Contains(t.idTarea)).ToList();
            var voluntarias = voluntariaRepositorio.consultarVoluntarias(idsVoluntarias);

            var tareasFaltantes = idsTareas.Where(id => tareas.All(t => t.idTarea != id)).ToList();
            if (tareasFaltantes.Count > 0)
                throw new ApplicationException("Tarea(s) inexistentes: " + string.Join(", ", tareasFaltantes) + ".");

            var voluntariasFaltantes = idsVoluntarias.Where(id => voluntarias.All(v => v.IdVoluntaria != id)).ToList();
            if (voluntariasFaltantes.Count > 0)
                throw new ApplicationException("Voluntaria(s) inexistentes: " + string.Join(", ", voluntariasFaltantes) + ".");

            var noOperativas = IdsEstadosVoluntariaNoOperativa();
            var noDisponibles = voluntarias.Where(v => v.IdEstado.HasValue && noOperativas.Contains(v.IdEstado.Value))
                .Select(v => v.IdVoluntaria).ToList();
            if (noDisponibles.Count > 0)
                throw new ApplicationException("Voluntaria(s) no disponibles (baja, inactiva o licencia): " + string.Join(", ", noDisponibles) + ".");

            if (tareas.Count == 0)
                throw new ApplicationException("No se encontraron tareas válidas.");

            if (voluntarias.Count == 0)
                throw new ApplicationException("No se encontraron voluntarias válidas.");

            var idEstadoAsignacionCreada = estadoRepositorio.ObtenerIdEstadoPorNombreYAmbito("Creada", "Asignaciones");
            var idEstadoAsignacionEliminado = estadoRepositorio.ObtenerIdEstadoEliminado("Asignaciones");

            var asignacionesHoyPorVoluntaria = db.ASIGNACION
                .Where(a => requestAsignacion.idVoluntarias.Contains(a.idVoluntaria)
                    && a.fechaHoraAsignacion >= diaInicio && a.fechaHoraAsignacion < diaFin
                    && a.idEstado != idEstadoAsignacionEliminado)
                .GroupBy(a => a.idVoluntaria)
                .ToDictionary(g => g.Key, g => g.Count());

            var voluntariasConAsignaciones = voluntarias.Select(v => new VoluntariaConAsignaciones()
            {
                Voluntaria = v,
                CantidadAsignacionesHoy = asignacionesHoyPorVoluntaria.GetValueOrDefault(v.IdVoluntaria, 0)
            }).ToList();

            // Para desempatar cuando hay igual cantidad de asignaciones
            var random = new Random();

            // Resultado
            var respuestas = new List<RespuestaAsignaciones>();

            foreach (var tarea in tareas)
            {
                negTareas.ValidarTareaDisponibleParaAsignar(tarea.idTarea);

                // Obtenemos las voluntarias con menor cantidad de asignaciones hoy
                var minAsignaciones = voluntariasConAsignaciones.Min(v => v.CantidadAsignacionesHoy);
                var candidatas = voluntariasConAsignaciones
                    .Where(v => v.CantidadAsignacionesHoy == minAsignaciones)
                    .OrderBy(v => random.Next()) // random entre las que menos tienen
                    .ToList();

                var seleccionada = candidatas.First().Voluntaria;

                var asignacion = new ASIGNACION
                {
                    idVoluntaria = seleccionada.IdVoluntaria,
                    idTarea = tarea.idTarea,
                    fechaHoraAsignacion = fechaHoy,
                    idEstado = idEstadoAsignacionCreada
                };

                voluntariaRepositorio.asignarVoluntaria(seleccionada.IdVoluntaria);
                db.ASIGNACION.Add(asignacion);
                db.SaveChanges();

                respuestas.Add(new RespuestaAsignaciones
                {
                    idAsignacion = asignacion.idAsignacion,
                    idVoluntaria = seleccionada.IdVoluntaria,
                    nombreVoluntaria = $"{seleccionada.Nombre} {seleccionada.Apellido}",
                    fechaHoraAsignacion = fechaHoy,
                    estadoAsignacion = "Creada"
                });

                // Actualizamos las asignaciones de la voluntaria seleccionada
                var voluntariaAsignada = voluntariasConAsignaciones.First(v => v.Voluntaria.IdVoluntaria == seleccionada.IdVoluntaria);
                voluntariaAsignada.CantidadAsignacionesHoy++;
            }

            return respuestas;

        }

        /// <summary>
        /// Genera asignaciones de abrazo con bebés y voluntarias elegidas.
        /// <paramref name="requestAsignacion.idTareas"/> son ids de bebé (BEBE.ID), no de la tabla TAREA.
        /// </summary>
        public List<RespuestaAsignaciones> generarAsignacionesSeleccion(RequestAsignacionTareas requestAsignacion)
        {
            if (requestAsignacion.idVoluntarias == null || requestAsignacion.idVoluntarias.Count == 0)
                throw new ApplicationException("Debe indicar al menos una voluntaria.");
            if (requestAsignacion.idTareas == null || requestAsignacion.idTareas.Count == 0)
                throw new ApplicationException("Debe indicar al menos un bebé.");
            if (requestAsignacion.idVoluntarias.Any(id => id <= 0))
                throw new ApplicationException("Hay voluntarias con id inválido.");
            if (requestAsignacion.idTareas.Any(id => id <= 0))
                throw new ApplicationException("Hay bebés con id inválido.");

            var (diaInicio, diaFin) = NegConversorFecha.RangoDiaHoyArgentinaEnUtc();

            var bebesAbrazar = CargarBebesPorIdsParaGenerar(requestAsignacion.idTareas);
            var voluntariasActivas = CargarVoluntariasPorIdsParaGenerar(
                requestAsignacion.idVoluntarias,
                diaInicio,
                diaFin);

            return EjecutarGeneracionAsignacionesAbrazos(bebesAbrazar, voluntariasActivas);
        }

        /// <summary>
        /// Asigna un bebé a una voluntaria. <paramref name="requestAsignacion.idTarea"/> es BEBE.ID.
        /// </summary>
        public RespuestaAsignaciones generarAsiganacionTarea(RequestAsignacionTarea requestAsignacion)
        {
            if (requestAsignacion.idVoluntaria <= 0)
                throw new ApplicationException("Debe indicar una voluntaria válida.");
            if (requestAsignacion.idTarea <= 0)
                throw new ApplicationException("Debe indicar un bebé válido.");

            var resultados = generarAsignacionesSeleccion(new RequestAsignacionTareas
            {
                idVoluntarias = new List<int> { requestAsignacion.idVoluntaria },
                idTareas = new List<int> { requestAsignacion.idTarea }
            });

            return resultados.First();
        }

        /// <summary>
        /// Asigna una tarea del catálogo (tabla TAREA) a una voluntaria.
        /// </summary>
        // En fila: con doble clic una tarea "única" quedaba asignada varias veces.
        public RespuestaAsignaciones generarAsignacionTareaCatalogo(RequestAsignacionTarea requestAsignacion) =>
            BloqueosDb.Ejecutar(db, BloqueosDb.Abrazos, () => generarAsignacionTareaCatalogoSinBloqueo(requestAsignacion));

        private RespuestaAsignaciones generarAsignacionTareaCatalogoSinBloqueo(RequestAsignacionTarea requestAsignacion)
        {
            var voluntaria = voluntariaRepositorio.consultarVoluntaria(requestAsignacion.idVoluntaria);
            if (voluntaria == null)
                throw new NotFoundException("Voluntaria no encontrada");
            // Antes se asignaban tareas a voluntarias dadas de baja o de licencia (y quedaban "Asignada").
            if (voluntaria.IdEstado.HasValue && IdsEstadosVoluntariaNoOperativa().Contains(voluntaria.IdEstado.Value))
                throw new ApplicationException("La voluntaria no está disponible (baja, inactiva o licencia).");
            var tarea = db.TAREA.FirstOrDefault(t => t.idTarea == requestAsignacion.idTarea);
            if (tarea == null)
                throw new NotFoundException("Tarea no encontrada");
            negTareas.ValidarTareaDisponibleParaAsignar(tarea.idTarea);
            try
            {
                var idEstadoAsignacionCreada = estadoRepositorio.ObtenerIdEstadoPorNombreYAmbito("Creada", "Asignaciones");
                var fechaHoy = NegConversorFecha.ObtenerFechaArgentina();
                var asignacion = new ASIGNACION
                {
                    idVoluntaria = voluntaria.IdVoluntaria,
                    fechaHoraAsignacion = fechaHoy,
                    idEstado = idEstadoAsignacionCreada,
                    idTarea = tarea.idTarea
                };
                voluntariaRepositorio.asignarVoluntaria(voluntaria.IdVoluntaria);
                db.ASIGNACION.Add(asignacion);
                db.SaveChanges();

                return new RespuestaAsignaciones
                {
                    idAsignacion = asignacion.idAsignacion,
                    idVoluntaria = voluntaria.IdVoluntaria,
                    nombreVoluntaria = $"{voluntaria.Nombre} {voluntaria.Apellido}",
                    fechaHoraAsignacion = fechaHoy,
                    estadoAsignacion = "Creada",
                };
            }
            catch (Exception ex)
            {
                throw new ApplicationException(ex.Message);
            }
        }
        public List<RespuestaAsignaciones> generarAsiganaciones()
        {
            var (diaInicio, diaFin) = NegConversorFecha.RangoDiaHoyArgentinaEnUtc();

            var bebesAbrazar = CargarBebesAbrazarParaGenerar();
            if (bebesAbrazar.Count == 0)
                throw new ApplicationException("No hay bebes para abrazar para el día de hoy");

            var voluntariasActivas = CargarVoluntariasLibresParaGenerar(diaInicio, diaFin);
            if (voluntariasActivas.Count == 0)
                throw new ApplicationException("No hay voluntarias disponibles para el día de hoy");

            return EjecutarGeneracionAsignacionesAbrazos(bebesAbrazar, voluntariasActivas);
        }

        /// <summary>
        /// Menos abrazos hoy, después menos en el mes, después apellido, nombre e id.
        /// </summary>
        private static VOLUNTARIA ElegirVoluntariaParaAbrazo(
            IReadOnlyList<VOLUNTARIA> candidatas,
            Dictionary<int, int> hoy,
            Dictionary<int, int> mes)
        {
            var mejor = candidatas[0];
            var mejorHoy = hoy.GetValueOrDefault(mejor.IdVoluntaria);
            var mejorMes = mes.GetValueOrDefault(mejor.IdVoluntaria);

            for (var i = 1; i < candidatas.Count; i++)
            {
                var actual = candidatas[i];
                var actualHoy = hoy.GetValueOrDefault(actual.IdVoluntaria);
                var actualMes = mes.GetValueOrDefault(actual.IdVoluntaria);
                if (EsMejorCandidata(actual, actualHoy, actualMes, mejor, mejorHoy, mejorMes))
                {
                    mejor = actual;
                    mejorHoy = actualHoy;
                    mejorMes = actualMes;
                }
            }

            return mejor;
        }

        /// <summary>Menos abrazos en el mes; empate por apellido, nombre e id. Una sola por voluntaria.</summary>
        private static VOLUNTARIA ElegirVoluntariaPorMes(
            IReadOnlyList<VOLUNTARIA> candidatas,
            Dictionary<int, int> mes)
        {
            var mejor = candidatas[0];
            var mejorMes = mes.GetValueOrDefault(mejor.IdVoluntaria);

            for (var i = 1; i < candidatas.Count; i++)
            {
                var actual = candidatas[i];
                var actualMes = mes.GetValueOrDefault(actual.IdVoluntaria);
                if (actualMes < mejorMes
                    || (actualMes == mejorMes && CompararNombre(actual, mejor) < 0))
                {
                    mejor = actual;
                    mejorMes = actualMes;
                }
            }

            return mejor;
        }

        private static bool EsMejorCandidata(
            VOLUNTARIA actual, int actualHoy, int actualMes,
            VOLUNTARIA mejor, int mejorHoy, int mejorMes)
        {
            if (actualHoy != mejorHoy)
                return actualHoy < mejorHoy;
            if (actualMes != mejorMes)
                return actualMes < mejorMes;
            return CompararNombre(actual, mejor) < 0;
        }

        private static int CompararNombre(VOLUNTARIA a, VOLUNTARIA b)
        {
            var porApellido = string.Compare(a.Apellido, b.Apellido, StringComparison.OrdinalIgnoreCase);
            if (porApellido != 0)
                return porApellido;
            var porNombre = string.Compare(a.Nombre, b.Nombre, StringComparison.OrdinalIgnoreCase);
            if (porNombre != 0)
                return porNombre;
            return a.IdVoluntaria.CompareTo(b.IdVoluntaria);
        }

        /// <summary>Un solo viaje: abrazos (con bebé), no tareas. Hoy y último mes.</summary>
        private (Dictionary<int, int> Hoy, Dictionary<int, int> Mes) ContarAbrazosPorVoluntaria(
            List<int> idsVoluntarias,
            DateTime diaInicio,
            DateTime diaFin,
            DateTime mesDesde,
            DateTime mesHastaExclusivo,
            int idEstadoAsignacionEliminado)
        {
            var hoy = idsVoluntarias.ToDictionary(id => id, _ => 0);
            var mes = idsVoluntarias.ToDictionary(id => id, _ => 0);
            if (idsVoluntarias.Count == 0)
                return (hoy, mes);

            var filas = db.ASIGNACION
                .AsNoTracking()
                .Where(a => idsVoluntarias.Contains(a.idVoluntaria)
                            && a.idBebe != null
                            && a.idEstado != idEstadoAsignacionEliminado
                            && a.fechaHoraAsignacion >= mesDesde
                            && a.fechaHoraAsignacion < diaFin)
                .GroupBy(a => a.idVoluntaria)
                .Select(g => new
                {
                    Id = g.Key,
                    Hoy = g.Count(a => a.fechaHoraAsignacion >= diaInicio && a.fechaHoraAsignacion < diaFin),
                    Mes = g.Count(a => a.fechaHoraAsignacion >= mesDesde && a.fechaHoraAsignacion < mesHastaExclusivo)
                })
                .ToList();

            foreach (var fila in filas)
            {
                hoy[fila.Id] = fila.Hoy;
                mes[fila.Id] = fila.Mes;
            }

            return (hoy, mes);
        }

        private List<RespuestaAsignaciones> EjecutarGeneracionAsignacionesAbrazos(
            List<BEBE> bebesAbrazar,
            List<VOLUNTARIA> voluntariasActivas)
        {
            using var transaction = db.Database.BeginTransaction();
            try
            {
                // Dos "Generar" a la vez (doble clic, dos coordinadoras) asignaban cada bebé dos
                // veces: ambos leían los mismos disponibles antes de que el otro guardara. El lock
                // de Postgres (se libera con la transacción) los pone en fila, y abajo se vuelve a
                // filtrar por "Sin abrazar" ya dentro del lock.
                if (db.Database.IsRelational())
                    db.Database.ExecuteSqlRaw("SELECT pg_advisory_xact_lock(7311001)");

                var fechaHoy = NegConversorFecha.ObtenerFechaArgentina();
                var fechaMesAnterior = fechaHoy.AddMonths(-1);
                var (diaInicio, diaFin) = NegConversorFecha.RangoDiaHoyArgentinaEnUtc();

                var estBebeRow = db.ESTADO.AsNoTracking()
                    .FirstOrDefault(e => e.ambito.nombre == "Bebes" && e.nombre == "Asignado");
                var estVolRow = db.ESTADO.AsNoTracking()
                    .FirstOrDefault(e => e.ambito.nombre == "Voluntarias" && e.nombre == "Asignada");
                if (estBebeRow == null || estVolRow == null)
                    throw new ApplicationException("Estado asignado inexistente (bebé o voluntaria).");

                var idEstadoBebeAsignado = estBebeRow.idEstado;
                var idEstadoVolAsignada = estVolRow.idEstado;

                var idEstadoAsignacionCreada = estadoRepositorio.ObtenerIdEstadoPorNombreYAmbito("Creada", "Asignaciones");
                var idEstadoAsignacionEliminado = estadoRepositorio.ObtenerIdEstadoEliminado("Asignaciones");

                var idsBebes = bebesAbrazar.Select(b => b.ID).ToList();
                var idsVoluntarias = voluntariasActivas.Select(v => v.IdVoluntaria).ToList();

                var idBebeSinAbrazar = estadoRepositorio.ObtenerIdBebeSinAbrazar();
                var bebes = db.BEBE
                    .Include(b => b.Sala)
                    .Where(b => idsBebes.Contains(b.ID) && b.IdEstado == idBebeSinAbrazar)
                    .ToList()
                    .OrderBy(b => idsBebes.IndexOf(b.ID))
                    .ToList();
                if (bebes.Count == 0)
                    throw new ApplicationException("Las asignaciones de esos bebés ya se generaron.");

                var voluntarias = db.VOLUNTARIA
                    .Where(v => idsVoluntarias.Contains(v.IdVoluntaria))
                    .ToList();

                var (asignacionesHoyPorVol, asignacionesMesPorVol) = ContarAbrazosPorVoluntaria(
                    idsVoluntarias, diaInicio, diaFin, fechaMesAnterior, fechaHoy, idEstadoAsignacionEliminado);

                var asignaciones = new List<ASIGNACION>(bebes.Count);

                void RegistrarAsignacion(BEBE bebe, VOLUNTARIA voluntaria)
                {
                    bebe.IdEstado = idEstadoBebeAsignado;
                    voluntaria.IdEstado = idEstadoVolAsignada;

                    var asignacion = new ASIGNACION
                    {
                        idVoluntaria = voluntaria.IdVoluntaria,
                        idBebe = bebe.ID,
                        fechaHoraAsignacion = fechaHoy,
                        idEstado = idEstadoAsignacionCreada,
                        bebe = bebe,
                        voluntaria = voluntaria
                    };

                    db.ASIGNACION.Add(asignacion);
                    asignaciones.Add(asignacion);

                    asignacionesHoyPorVol[voluntaria.IdVoluntaria] =
                        asignacionesHoyPorVol.GetValueOrDefault(voluntaria.IdVoluntaria, 0) + 1;
                    asignacionesMesPorVol[voluntaria.IdVoluntaria] =
                        asignacionesMesPorVol.GetValueOrDefault(voluntaria.IdVoluntaria, 0) + 1;
                }

                if (bebes.Count >= voluntarias.Count)
                {
                    foreach (var bebe in bebes)
                    {
                        RegistrarAsignacion(
                            bebe,
                            ElegirVoluntariaParaAbrazo(voluntarias, asignacionesHoyPorVol, asignacionesMesPorVol));
                    }
                }
                else
                {
                    var pool = voluntarias.ToList();
                    foreach (var bebe in bebes)
                    {
                        var voluntaria = ElegirVoluntariaPorMes(pool, asignacionesMesPorVol);
                        RegistrarAsignacion(bebe, voluntaria);
                        pool.Remove(voluntaria);
                    }
                }

                db.SaveChanges();

                var asignacionesRespuesta = asignaciones.Select(a => new RespuestaAsignaciones()
                {
                    idAsignacion = a.idAsignacion,
                    idBebe = a.idBebe,
                    idVoluntaria = a.idVoluntaria,
                    nombreBebe = NombreCompletoBebe(a.bebe) ?? "Desconocido",
                    nombreVoluntaria = a.voluntaria != null ? (a.voluntaria.Nombre + " " + a.voluntaria.Apellido) : "Desconocido",
                    fechaHoraAsignacion = a.fechaHoraAsignacion,
                    fechaHoraFin = a.fechaHoraFin,
                    fechaHoraInicio = a.fechaHoraInicio,
                    estadoAsignacion = "Creada",
                    sala = a.bebe?.IdSala,
                    nombreSala = NombreSalaBebe(a.bebe)
                }).ToList();

                transaction.Commit();
                return asignacionesRespuesta;
            }
            catch (Exception ex)
            {
                transaction.Rollback();
                throw new ApplicationException(ex.Message);
            }
        }

        /// <summary>Misma lógica que BebeRepositorio.obtenerBebesAbrazar.</summary>
        private List<BEBE> CargarBebesAbrazarParaGenerar()
        {
            return bebeRepositorio.obtenerBebesAbrazar();
        }

        private List<BEBE> CargarBebesPorIdsParaGenerar(List<int> idsBebes)
        {
            var ids = idsBebes.Distinct().ToList();
            var elegibles = bebeRepositorio.obtenerBebesAbrazarPorIds(ids)
                .ToDictionary(b => b.ID);

            var faltantes = ids.Where(id => !elegibles.ContainsKey(id)).ToList();
            if (faltantes.Count > 0)
                throw new ApplicationException(
                    $"Bebé(s) no disponibles para abrazo o inexistentes: {string.Join(", ", faltantes)}.");

            return ids.Select(id => elegibles[id]).ToList();
        }

        /// <summary>
        /// Voluntarias (por IdVoluntaria) que firmaron la versión vigente del consentimiento.
        /// Sin consentimiento firmado una voluntaria no puede abrazar.
        /// </summary>
        private HashSet<int> IdsVoluntariasConConsentimiento(IEnumerable<int> idsVoluntarias)
        {
            var ids = idsVoluntarias.Distinct().ToList();
            var version = TextoConsentimiento.Version;
            return (from u in db.USUARIO.AsNoTracking()
                    join c in db.CONSENTIMIENTO.AsNoTracking() on u.Dni equals c.dni
                    where ids.Contains(u.IdVoluntaria) && c.version == version
                    select u.IdVoluntaria)
                .ToHashSet();
        }

        /// <summary>Corta con un mensaje claro si alguna de las voluntarias no firmó el consentimiento.</summary>
        private void ExigirConsentimiento(IEnumerable<int> idsVoluntarias)
        {
            var ids = idsVoluntarias.Distinct().ToList();
            var firmadas = IdsVoluntariasConConsentimiento(ids);
            var sinFirma = ids.Where(id => !firmadas.Contains(id)).ToList();
            if (sinFirma.Count == 0)
                return;

            var nombres = db.VOLUNTARIA.AsNoTracking()
                .Where(v => sinFirma.Contains(v.IdVoluntaria))
                .Select(v => (v.Nombre + " " + v.Apellido).Trim())
                .ToList();
            var quienes = nombres.Count > 0 ? string.Join(", ", nombres) : string.Join(", ", sinFirma);
            throw new ApplicationException(
                $"{quienes} todavía no firmó el consentimiento: no puede abrazar hasta firmarlo al ingresar al sistema.");
        }

        private List<VOLUNTARIA> CargarVoluntariasPorIdsParaGenerar(
            List<int> idsVoluntarias,
            DateTime inicioDia,
            DateTime finDia)
        {
            var ids = idsVoluntarias.Distinct().ToList();
            ExigirConsentimiento(ids);
            var libres = CargarVoluntariasLibresParaGenerar(inicioDia, finDia)
                .Where(v => ids.Contains(v.IdVoluntaria))
                .ToDictionary(v => v.IdVoluntaria);

            var faltantes = ids.Where(id => !libres.ContainsKey(id)).ToList();
            if (faltantes.Count > 0)
                throw new ApplicationException(
                    $"Voluntaria(s) no disponibles o inexistentes: {string.Join(", ", faltantes)}.");

            return ids.Select(id => libres[id]).ToList();
        }

        /// <summary>Voluntarias con entrada de hoy sin salida, estado operativo y consentimiento firmado.</summary>
        private List<VOLUNTARIA> CargarVoluntariasLibresParaGenerar(DateTime inicioDia, DateTime finDia)
        {
            var presentes = db.VOLUNTARIA
                .AsNoTracking()
                .Where(v => v.Asistencias != null
                            && v.Asistencias.Any(a => a.FechaHoraIngreso != null && a.FechaHoraIngreso >= inicioDia && a.FechaHoraIngreso < finDia && a.FechaHoraSalida == null)
                            && v.Estado.nombre != "Inactiva"
                            && v.Estado.nombre != "Licencia"
                            && v.Estado.nombre != "Carpeta médica"
                            && v.Estado.nombre != "Creada")
                .ToList();
            var firmadas = IdsVoluntariasConConsentimiento(presentes.Select(v => v.IdVoluntaria));
            return presentes.Where(v => firmadas.Contains(v.IdVoluntaria)).ToList();
        }
        
        // En fila: dos inicios a la vez dejaban a una voluntaria con dos abrazos en curso.
        public bool registrarInicioAsignacionAbrazo(int idAsignacion) =>
            BloqueosDb.Ejecutar(db, BloqueosDb.Abrazos, () => registrarInicioAsignacionAbrazoSinBloqueo(idAsignacion));

        private bool registrarInicioAsignacionAbrazoSinBloqueo(int idAsignacion)
        {
            var asignacion = asignacionRepositorio.consultarAsignacion(idAsignacion);
            AsegurarAsignacionNoEliminada(asignacion);
            if (asignacion.fechaHoraInicio != null)
                throw new ConflictException("Abrazo ya inicializado");

            // Una asignación de otro día ya no es el plan de hoy: la cierra el cierre diario.
            var (inicioHoyUtc, _) = NegConversorFecha.RangoDiaHoyArgentinaEnUtc();
            if (asignacion.fechaHoraAsignacion < inicioHoyUtc)
                throw new ApplicationException("La asignación es de un día anterior; no se puede iniciar.");

            if (asignacion.idBebe.HasValue && BebeFueraDelPrograma(bebeRepositorio.consultarBebe(asignacion.idBebe.Value)))
                throw new ApplicationException("El bebé ya egresó o fue dado de baja; no se puede iniciar el abrazo.");

            if (asignacion.idBebe.HasValue)
                ExigirConsentimiento(new[] { asignacion.idVoluntaria });

            // Una voluntaria no puede estar abrazando a dos bebés al mismo tiempo.
            var yaTieneAbrazoEnCurso = asignacionRepositorio
                .listarAsignacionesHoyVoluntaria(asignacion.idVoluntaria)
                .Any(a => a.fechaHoraInicio != null && a.fechaHoraFin == null);
            if (yaTieneAbrazoEnCurso)
                throw new ConflictException("La voluntaria ya tiene un abrazo en curso. Debe finalizarlo antes de iniciar otro.");

            var idEstadoVoluntaria = asignacion.idBebe.HasValue
                ? estadoRepositorio.ObtenerIdVoluntariaAbrazando()
                : estadoRepositorio.ObtenerIdVoluntariaEnTarea();

            var voluntariaAsignacion = voluntariaRepositorio.consultarVoluntaria(asignacion.idVoluntaria);
            voluntariaAsignacion.IdEstado = idEstadoVoluntaria;
            voluntariaRepositorio.cambioEstadoVoluntaria(voluntariaAsignacion);

            if (asignacion.idBebe.HasValue)
            {
                var idEstadoBebeAbrazado = estadoRepositorio.ObtenerIdBebeAbrazado();
                var bebeAbrazado = bebeRepositorio.consultarBebe(asignacion.idBebe.Value);
                bebeAbrazado.IdEstado = idEstadoBebeAbrazado;
                bebeRepositorio.cambioEstadoBebe(bebeAbrazado, idEstadoBebeAbrazado);
            }

            asignacion.fechaHoraInicio = NegConversorFecha.ObtenerFechaArgentina();
            asignacion.idEstado = estadoRepositorio.ObtenerIdEstadoAsignacionIniciado();
            asignacionRepositorio.registrarCambioaAsignacion();

            return true;
        }

        // En fila, igual que el inicio: tres "Finalizar" seguidos pasaban todos el control de
        // "ya finalizado" y los tres respondían 200 pisando la hora de fin y el comentario.
        public bool registrarFinAsignacionAbrazo(int idAsignacion, string? comentario) =>
            BloqueosDb.Ejecutar(db, BloqueosDb.Abrazos, () => registrarFinAsignacionAbrazoSinBloqueo(idAsignacion, comentario));

        private bool registrarFinAsignacionAbrazoSinBloqueo(int idAsignacion, string? comentario)
        {
            var asignacion = asignacionRepositorio.consultarAsignacion(idAsignacion);
            AsegurarAsignacionNoEliminada(asignacion);
            if (asignacion.fechaHoraInicio == null)
                throw new ApplicationException("Abrazo nunca fue inicializado");

            if (asignacion.fechaHoraFin != null)
                throw new ConflictException("Abrazo ya fue finalizado");

            var voluntariaAsignacion = voluntariaRepositorio.consultarVoluntaria(asignacion.idVoluntaria);
            PonerVoluntariaDisponible(voluntariaAsignacion);
            voluntariaRepositorio.cambioEstadoVoluntaria(voluntariaAsignacion);

            if (asignacion.idBebe.HasValue)
            {
                // Un bebé egresado durante el abrazo no vuelve a "Sin abrazar" (antes reaparecía disponible).
                var bebeAbrazado = bebeRepositorio.consultarBebe(asignacion.idBebe.Value);
                if (!BebeFueraDelPrograma(bebeAbrazado))
                {
                    var idBebeSinAbrazar = estadoRepositorio.ObtenerIdBebeSinAbrazar();
                    bebeRepositorio.cambioEstadoBebe(bebeAbrazado, idBebeSinAbrazar);
                }
            }

            asignacion.fechaHoraFin = NegConversorFecha.ObtenerFechaArgentina();
            asignacion.comentario = string.IsNullOrWhiteSpace(comentario) ? null : comentario;
            asignacion.idEstado = estadoRepositorio.ObtenerIdEstadoAsignacionFinalizado();
            asignacionRepositorio.registrarCambioaAsignacion();

            return true;
        }

        /// <summary>
        /// Cierra asignaciones de bebé que quedaron abiertas: las de días anteriores, se hayan
        /// iniciado o no, y con <paramref name="incluirEnCursoDeHoy"/> también los abrazos de hoy
        /// ya iniciados (los "En curso"). Las de hoy sin iniciar nunca se tocan: siguen siendo el
        /// plan del día. Pasa el bebé a Sin abrazar y la voluntaria a Disponible, salvo que tengan
        /// otra asignación todavía abierta.
        /// </summary>
        /// <param name="incluirEnCursoDeHoy">
        /// true desde el botón de coordinación; false en el cierre diario automático, que corre
        /// pasada la medianoche y solo debe barrer el día que terminó.
        /// </param>
        /// <returns>Cantidad de asignaciones actualizadas.</returns>
        public int CerrarAbrazosSinFinalizar(bool incluirEnCursoDeHoy)
        {
            var (inicioHoyUtc, _) = NegConversorFecha.RangoDiaHoyArgentinaEnUtc();
            var idElimAsig = estadoRepositorio.ObtenerIdEstadoEliminado("Asignaciones");
            var idElimBebe = estadoRepositorio.ObtenerIdEstadoEliminado("Bebes");
            var idElimVol = estadoRepositorio.ObtenerIdEstadoEliminado("Voluntarias");
            var idEstadoFinalizado = estadoRepositorio.ObtenerIdEstadoAsignacionFinalizado();
            var idVolDisponible = estadoRepositorio.ObtenerIdVoluntariaDisponible();
            var idBebeSinAbrazar = estadoRepositorio.ObtenerIdBebeSinAbrazar();

            // Sin fin, y o bien el abrazo empezó (antes de hoy, o en cualquier momento si se
            // incluyen los en curso de hoy), o nunca empezó y la asignación es de un día anterior.
            var asignaciones = db.ASIGNACION
                .Where(a =>
                    a.idBebe != null
                    && a.fechaHoraFin == null
                    && a.idEstado != idElimAsig
                    && (
                        (a.fechaHoraInicio != null && (incluirEnCursoDeHoy || a.fechaHoraInicio < inicioHoyUtc))
                        || (a.fechaHoraInicio == null && a.fechaHoraAsignacion < inicioHoyUtc)))
                .ToList();

            if (asignaciones.Count == 0)
                return 0;

            // Solo cuenta como "otra abierta" una asignación de hoy: hay tareas viejas que nunca se
            // cerraron y dejaban a la voluntaria trabada en Abrazando después del cierre.
            var idsACerrar = asignaciones.Select(a => a.idAsignacion).ToHashSet();
            var bebesConOtraAbierta = db.ASIGNACION.AsNoTracking()
                .Where(a => a.fechaHoraFin == null
                            && a.idEstado != idElimAsig
                            && a.idBebe != null
                            && a.fechaHoraAsignacion >= inicioHoyUtc
                            && !idsACerrar.Contains(a.idAsignacion))
                .Select(a => a.idBebe!.Value)
                .Distinct()
                .ToList()
                .ToHashSet();
            var voluntariasConOtraAbierta = db.ASIGNACION.AsNoTracking()
                .Where(a => a.fechaHoraFin == null
                            && a.idEstado != idElimAsig
                            && a.fechaHoraAsignacion >= inicioHoyUtc
                            && !idsACerrar.Contains(a.idAsignacion))
                .Select(a => a.idVoluntaria)
                .Distinct()
                .ToList()
                .ToHashSet();

            var ahora = NegConversorFecha.ObtenerFechaArgentina();

            using var tx = db.Database.BeginTransaction();
            try
            {
                foreach (var asignacion in asignaciones)
                {
                    var vol = db.VOLUNTARIA.FirstOrDefault(v => v.IdVoluntaria == asignacion.idVoluntaria);
                    if (vol != null
                        && vol.IdEstado != idElimVol
                        && !voluntariasConOtraAbierta.Contains(vol.IdVoluntaria))
                        PonerVoluntariaDisponible(vol);

                    if (asignacion.idBebe.HasValue && !bebesConOtraAbierta.Contains(asignacion.idBebe.Value))
                    {
                        var bebe = db.BEBE.FirstOrDefault(b => b.ID == asignacion.idBebe.Value);
                        if (bebe != null && bebe.FechaSalida == null && bebe.IdEstado != idElimBebe)
                            bebe.IdEstado = idBebeSinAbrazar;
                    }

                    var comentarioAuto = asignacion.fechaHoraInicio == null
                        ? AbrazoAtipico.MarcaCierreAutomatico + ": asignación de un día anterior sin iniciar ni finalizar."
                        : asignacion.fechaHoraInicio < inicioHoyUtc
                            ? AbrazoAtipico.MarcaCierreAutomatico + ": abrazo iniciado en día anterior sin finalizar."
                            : AbrazoAtipico.MarcaCierreAutomatico + ": abrazo en curso cerrado desde coordinación.";

                    // Se lee antes de marcarlo: el reset es idempotente y no debe volver a
                    // prependear el aviso sobre un comentario que ya lo tiene.
                    var yaCerradoAutomaticamente = asignacion.cierreAutomatico;

                    asignacion.fechaHoraFin = ahora;
                    asignacion.idEstado = idEstadoFinalizado;
                    asignacion.cierreAutomatico = true;
                    asignacion.comentario = string.IsNullOrWhiteSpace(asignacion.comentario)
                        ? comentarioAuto
                        : (yaCerradoAutomaticamente
                            ? asignacion.comentario
                            : $"{comentarioAuto} | {asignacion.comentario}");
                }

                db.SaveChanges();
                tx.Commit();
            }
            catch
            {
                tx.Rollback();
                throw;
            }

            RegistrarCierresEnBitacora(idsACerrar, inicioHoyUtc);
            return asignaciones.Count;
        }

        /// <summary>
        /// Deja rastro de cada cierre en REGISTROACTIVIDAD. Sin usuario logueado (cierre diario) el
        /// responsable queda vacío; desde el botón queda la coordinadora.
        /// </summary>
        private void RegistrarCierresEnBitacora(IReadOnlyCollection<int> idsAsignaciones, DateTime inicioHoyUtc)
        {
            var registros = db.ASIGNACION.AsNoTracking()
                .Where(a => idsAsignaciones.Contains(a.idAsignacion))
                .Select(a => new
                {
                    a.idAsignacion,
                    a.fechaHoraInicio,
                    a.fechaHoraAsignacion,
                    BebeNombre = a.bebe != null ? a.bebe.nombre : null,
                    BebeApellido = a.bebe != null ? a.bebe.apellido : null,
                    VolNombre = a.voluntaria != null ? a.voluntaria.Nombre : null,
                    VolApellido = a.voluntaria != null ? a.voluntaria.Apellido : null
                })
                .ToList()
                .Select(a =>
                {
                    var situacion = a.fechaHoraInicio == null
                        ? $"asignada el {NegConversorFecha.HoraArgentina(a.fechaHoraAsignacion):dd/MM/yyyy} y nunca iniciada"
                        : $"iniciado el {NegConversorFecha.HoraArgentina(a.fechaHoraInicio.Value):dd/MM/yyyy HH:mm}"
                          + (a.fechaHoraInicio < inicioHoyUtc ? "" : " (en curso)");
                    return (a.idAsignacion,
                        $"Bebé {$"{a.BebeNombre} {a.BebeApellido}".Trim()} con {$"{a.VolNombre} {a.VolApellido}".Trim()}, {situacion}");
                })
                .ToList();

            registroActividad.RegistrarVarios(TiposMovimientoActividad.CierreAutomatico, TiposRegistroActividad.Asignacion, registros);
        }

        /// <summary>
        /// Baja lógica de la asignación. Si no había terminado, libera al bebé (Sin abrazar) y a la
        /// voluntaria (Disponible): antes quedaban en Asignado/Asignada y el bebé ya no aparecía
        /// como disponible. No se tocan si tienen otra asignación abierta.
        /// </summary>
        public bool eliminarAsignacion(int idAsignacion)
        {
            var asignacion = asignacionRepositorio.consultarAsignacion(idAsignacion);
            var estabaAbierta = asignacion.fechaHoraFin == null;
            var ok = asignacionRepositorio.eliminarAsignacionLogica(idAsignacion);
            if (estabaAbierta)
                LiberarBebeYVoluntaria(asignacion);
            return ok;
        }

        private void LiberarBebeYVoluntaria(ASIGNACION asignacion)
        {
            var (inicioHoyUtc, _) = NegConversorFecha.RangoDiaHoyArgentinaEnUtc();
            var idElimAsig = estadoRepositorio.ObtenerIdEstadoEliminado("Asignaciones");
            var otrasAbiertas = db.ASIGNACION.AsNoTracking()
                .Where(a => a.idAsignacion != asignacion.idAsignacion
                            && a.fechaHoraFin == null
                            && a.idEstado != idElimAsig
                            && a.fechaHoraAsignacion >= inicioHoyUtc);

            if (!otrasAbiertas.Any(a => a.idVoluntaria == asignacion.idVoluntaria))
            {
                var vol = db.VOLUNTARIA.FirstOrDefault(v => v.IdVoluntaria == asignacion.idVoluntaria);
                if (vol != null)
                    PonerVoluntariaDisponible(vol);
            }

            if (asignacion.idBebe.HasValue && !otrasAbiertas.Any(a => a.idBebe == asignacion.idBebe))
            {
                var bebe = db.BEBE.FirstOrDefault(b => b.ID == asignacion.idBebe.Value);
                if (bebe != null && bebe.FechaSalida == null && bebe.IdEstado != estadoRepositorio.ObtenerIdEstadoEliminado("Bebes"))
                    bebe.IdEstado = estadoRepositorio.ObtenerIdBebeSinAbrazar();
            }

            db.SaveChanges();
        }

        public bool modificarAsignacion(int idAsignacion, RespuestaAsignaciones datos)
        {
            var existentePrevio = asignacionRepositorio.consultarAsignacion(idAsignacion);
            AsegurarAsignacionNoEliminada(existentePrevio);

            if (datos.idVoluntaria <= 0)
                throw new ApplicationException("Voluntaria inválida");

            var voluntariaNueva = voluntariaRepositorio.consultarVoluntaria(datos.idVoluntaria);
            if (datos.idVoluntaria != existentePrevio.idVoluntaria
                && voluntariaNueva.IdEstado == estadoRepositorio.ObtenerIdEstadoEliminado("Voluntarias"))
                throw new ApplicationException("La voluntaria está dada de baja.");

            // Cambiar de voluntaria un abrazo: la nueva también tiene que haber firmado el consentimiento.
            var esAbrazo = (datos.idTarea is null or <= 0) && (datos.idBebePresente ? datos.idBebe.HasValue : existentePrevio.idBebe.HasValue);
            if (esAbrazo && datos.idVoluntaria != existentePrevio.idVoluntaria)
                ExigirConsentimiento(new[] { datos.idVoluntaria });

            // Se guardan antes de modificar: el repositorio pisa la entidad en el lugar.
            var idVoluntariaAnterior = existentePrevio.idVoluntaria;
            var idBebeAnterior = existentePrevio.idBebe;
            var estabaAbierta = existentePrevio.fechaHoraFin == null;

            if (datos.idTarea.HasValue && datos.idTarea.Value > 0)
            {
                var tarea = db.TAREA.FirstOrDefault(t => t.idTarea == datos.idTarea.Value);
                if (tarea == null)
                    throw new NotFoundException("Tarea no encontrada");
            }

            if (datos.idBebe.HasValue && datos.idBebe.Value > 0)
                bebeRepositorio.consultarBebe(datos.idBebe.Value);

            // Un campo ausente se conserva; uno enviado en null se borra. Ver los flags
            // `*Presente` de RespuestaAsignaciones.
            var idTarea = datos.idTareaPresente ? datos.idTarea : existentePrevio.idTarea;
            var idBebe = datos.idBebePresente ? datos.idBebe : existentePrevio.idBebe;
            var comentario = datos.comentarioPresente ? datos.comentario : existentePrevio.comentario;
            var fechaInicio = datos.fechaHoraInicioPresente ? datos.fechaHoraInicio : existentePrevio.fechaHoraInicio;
            var fechaFin = datos.fechaHoraFinPresente ? datos.fechaHoraFin : existentePrevio.fechaHoraFin;

            if (fechaFin != null && fechaInicio == null)
                throw new ApplicationException("No se puede finalizar un abrazo que nunca fue iniciado.");
            if (fechaFin != null && fechaFin < fechaInicio)
                throw new ApplicationException("La hora de fin no puede ser anterior a la de inicio.");
            var limiteFuturo = NegConversorFecha.ObtenerFechaArgentina().AddMinutes(5);
            if (fechaInicio > limiteFuturo || fechaFin > limiteFuturo)
                throw new ApplicationException("Las horas del abrazo no pueden ser futuras.");
            if (idBebe.HasValue && idBebe != idBebeAnterior
                && BebeFueraDelPrograma(bebeRepositorio.consultarBebe(idBebe.Value)))
                throw new ApplicationException("El bebé ya egresó o fue dado de baja.");

            var idIniciado = estadoRepositorio.ObtenerIdEstadoAsignacionIniciado();
            var idFinalizado = estadoRepositorio.ObtenerIdEstadoAsignacionFinalizado();

            // El estado sale de las fechas resultantes, no de las que vinieron en el body:
            // si se limpia el fin, el abrazo vuelve a Iniciado en vez de quedar Finalizado.
            var idEstado = existentePrevio.idEstado;
            if (fechaFin != null)
                idEstado = idFinalizado;
            else if (fechaInicio != null)
                idEstado = idIniciado;

            var pasoAFinalizado = idEstado == idFinalizado && existentePrevio.idEstado != idFinalizado;
            var pasoAIniciado = idEstado == idIniciado && existentePrevio.idEstado != idIniciado;

            var patch = new ASIGNACION
            {
                idTarea = idTarea,
                idBebe = idBebe,
                idVoluntaria = datos.idVoluntaria,
                comentario = comentario,
                fechaHoraInicio = fechaInicio,
                fechaHoraFin = fechaFin,
                idEstado = idEstado,
            };
            asignacionRepositorio.modificarAsignacion(patch, existentePrevio);

            // Si la asignación abierta cambió de voluntaria o de bebé, los anteriores quedaban
            // trabados (p. ej. en "Abrazando"): se liberan si no tienen otra asignación abierta hoy.
            var cambioVoluntaria = idVoluntariaAnterior != datos.idVoluntaria;
            var cambioBebe = idBebeAnterior != idBebe;
            if (estabaAbierta && (cambioVoluntaria || cambioBebe))
            {
                var (inicioHoyUtc, _) = NegConversorFecha.RangoDiaHoyArgentinaEnUtc();
                var idElimAsig = estadoRepositorio.ObtenerIdEstadoEliminado("Asignaciones");
                var otrasAbiertas = db.ASIGNACION.AsNoTracking()
                    .Where(a => a.idAsignacion != idAsignacion
                                && a.fechaHoraFin == null
                                && a.idEstado != idElimAsig
                                && a.fechaHoraAsignacion >= inicioHoyUtc);

                // Igual que al finalizar: queda Disponible salvo que tenga otro abrazo/tarea en curso
                // (las asignaciones de hoy sin iniciar no la dejan "Abrazando").
                if (cambioVoluntaria && !otrasAbiertas.Any(a => a.idVoluntaria == idVoluntariaAnterior && a.fechaHoraInicio != null))
                {
                    var anterior = voluntariaRepositorio.consultarVoluntaria(idVoluntariaAnterior);
                    PonerVoluntariaDisponible(anterior);
                    voluntariaRepositorio.cambioEstadoVoluntaria(anterior);
                }

                if (cambioBebe && idBebeAnterior.HasValue && !otrasAbiertas.Any(a => a.idBebe == idBebeAnterior))
                {
                    var bebeAnterior = bebeRepositorio.consultarBebe(idBebeAnterior.Value);
                    if (!BebeFueraDelPrograma(bebeAnterior))
                        bebeRepositorio.cambioEstadoBebe(bebeAnterior, estadoRepositorio.ObtenerIdBebeSinAbrazar());
                }
            }

            var esFinalizada = idEstado == idFinalizado;
            var esIniciada = idEstado == idIniciado;
            if (pasoAFinalizado || (esFinalizada && (cambioVoluntaria || cambioBebe)))
            {
                var voluntaria = voluntariaRepositorio.consultarVoluntaria(datos.idVoluntaria);
                PonerVoluntariaDisponible(voluntaria);
                voluntariaRepositorio.cambioEstadoVoluntaria(voluntaria);

                // idBebe ya resuelto arriba contra el flag de presencia.
                if (idBebe.HasValue)
                {
                    var bebe = bebeRepositorio.consultarBebe(idBebe.Value);
                    if (!BebeFueraDelPrograma(bebe))
                        bebeRepositorio.cambioEstadoBebe(bebe, estadoRepositorio.ObtenerIdBebeSinAbrazar());
                }
            }
            else if (pasoAIniciado || (esIniciada && (cambioVoluntaria || cambioBebe)))
            {
                var idEstadoVoluntaria = idBebe.HasValue
                    ? estadoRepositorio.ObtenerIdVoluntariaAbrazando()
                    : estadoRepositorio.ObtenerIdVoluntariaEnTarea();
                var voluntaria = voluntariaRepositorio.consultarVoluntaria(datos.idVoluntaria);
                voluntaria.IdEstado = idEstadoVoluntaria;
                voluntariaRepositorio.cambioEstadoVoluntaria(voluntaria);

                // idBebe ya resuelto arriba contra el flag de presencia.
                if (idBebe.HasValue)
                {
                    var idBebeAbrazado = estadoRepositorio.ObtenerIdBebeAbrazado();
                    var bebe = bebeRepositorio.consultarBebe(idBebe.Value);
                    bebeRepositorio.cambioEstadoBebe(bebe, idBebeAbrazado);
                }
            }
            else if (!esFinalizada && !esIniciada && (cambioVoluntaria || cambioBebe))
            {
                // Sigue sin iniciar: la nueva voluntaria y el nuevo bebé quedan asignados.
                var estVol = db.ESTADO.AsNoTracking().FirstOrDefault(e => e.ambito.nombre == "Voluntarias" && e.nombre == "Asignada");
                if (cambioVoluntaria && estVol != null && !IdsEstadosVoluntariaNoOperativa().Contains(voluntariaNueva.IdEstado ?? 0))
                {
                    voluntariaNueva.IdEstado = estVol.idEstado;
                    voluntariaRepositorio.cambioEstadoVoluntaria(voluntariaNueva);
                }
                var estBebe = db.ESTADO.AsNoTracking().FirstOrDefault(e => e.ambito.nombre == "Bebes" && e.nombre == "Asignado");
                if (cambioBebe && idBebe.HasValue && estBebe != null)
                    bebeRepositorio.cambioEstadoBebe(bebeRepositorio.consultarBebe(idBebe.Value), estBebe.idEstado);
            }

            return true;
        }

        public RespuestaAsignaciones consultarAsignacionPorId(int idAsignacion)
        {
            var a = db.ASIGNACION
                .Include(x => x.voluntaria)
                .Include(x => x.bebe!)
                    .ThenInclude(b => b.Sala)
                .Include(x => x.tarea)
                .Include(x => x.estado)
                .FirstOrDefault(x => x.idAsignacion == idAsignacion);
            if (a == null)
                throw new NotFoundException("Asignación con ese id inexistente");

            AsegurarAsignacionNoEliminada(a);

            return MapearRespuestaAsignacion(a);
        }

        /// <summary>Historial de abrazos (asignaciones con bebé) para un bebé.</summary>
        public List<RespuestaAsignaciones> listarAbrazosHistoricos(int idBebe)
        {
            bebeRepositorio.consultarBebe(idBebe);
            return asignacionRepositorio.listarAbrazosHistoricosPorBebe(idBebe)
                .Select(MapearRespuestaAsignacion)
                .ToList();
        }


        public List<RespuestaAsignaciones>? listarAsignacionesHoy(int dniSolicitante)
        {
            negUsuarios.ValidarCoordinadora(dniSolicitante);

            var asignacionesHoy = asignacionRepositorio.listarAsignacionesHoy()
                .Select(MapearRespuestaAsignacion)
                .ToList();

            // Antes se llamaba acá a devolverDuracionesAbrazos() sin usar el resultado: cargaba toda
            // la tabla (26 s con 50.000 filas) y con la tabla vacía tiraba "No hay asignaciones".
            return asignacionesHoy;
        }

        public EstadisticaDuracionesAbrazos devolverDuracionesAbrazos()
        {
            return asignacionRepositorio.devolverDuracionesAbrazos();
        }
        public List<RespuestaAsignaciones> listarAsignacionesHoyVoluntaria(int idVoluntaria)
        {
            return asignacionRepositorio.listarAsignacionesHoyVoluntaria(idVoluntaria)
                .Select(MapearRespuestaAsignacion)
                .ToList();
        }

        public bool registrarDetalleAsignacion(List<RequestDetalleAsignacion> request)
        {
            if (request == null || request.Count == 0)
                throw new ApplicationException("Debe indicar al menos un detalle de insumos.");

            foreach (var r in request)
            {
                if (!r.cantidadInsumo.HasValue || r.cantidadInsumo.Value <= 0)
                    throw new ApplicationException("Cada detalle debe tener cantidadInsumo mayor a 0.");
                if (!r.idAsignacion.HasValue || r.idAsignacion.Value <= 0)
                    throw new ApplicationException("Cada detalle debe indicar idAsignacion.");
                if (!r.idInsumo.HasValue || r.idInsumo.Value <= 0)
                    throw new ApplicationException("Cada detalle debe indicar idInsumo.");

                var asignacion = asignacionRepositorio.consultarAsignacion(r.idAsignacion.Value);
                AsegurarAsignacionNoEliminada(asignacion);
            }

            return asignacionRepositorio.registrarDetalleAsignacion(request);
        }

        //public List<EstadsiticaCantidadAsignacion> devolverEstadisticaCantidadAsignaciones(string fechaInicio,string fechaFin)
        //{
        //    return asignacionRepositorio.devolverEstadisticaCantidadAsignaciones(fechaInicio,fechaFin);
        //}

        public List<EstadsiticaCantidadAsignacion> devolverEstadisticaCantidadAsignaciones()
        {
            return asignacionRepositorio.devolverEstadisticaCantidadAsignaciones1();
        }
    }


        
}
using Moq;
using ResimamisBackend.Datos;
using ResimamisBackend.Datos.Interfaces;
using ResimamisBackend.Entidades;
using ResimamisBackend.Negocio;
using ResimamisBackend.Negocio.Interfaces;
using ResimamisBackend.Tests.Infra;

namespace ResimamisBackend.Tests.Negocio;

/// <summary>Generación automática de abrazos de punta a punta, con los repositorios reales.</summary>
public class NegAsignacionGenerarTests
{
    private readonly ApplicationDbContext db = TestDb.Crear();
    private readonly Dictionary<string, int> estados = new();
    private static readonly DateTime Ahora = DateTime.UtcNow;

    public NegAsignacionGenerarTests()
    {
        var id = 1;
        void Ambito(int idAmbito, string nombre, params string[] nombres)
        {
            db.AMBITO.Add(new AMBITO { idAmbito = idAmbito, nombre = nombre, descripcion = nombre });
            foreach (var e in nombres)
            {
                db.ESTADO.Add(new ESTADO { idEstado = id, nombre = e, descripcion = e, idAmbito = idAmbito });
                estados[$"{nombre}.{e}"] = id++;
            }
        }
        Ambito(1, "Voluntarias", "Creada", "Abrazando", "Disponible", "Asignada", "En tarea", "Eliminado", "Inactiva", "Licencia", "Carpeta médica");
        Ambito(2, "Bebes", "Sin abrazar", "Asignado", "Abrazado", "Eliminado");
        Ambito(3, "Asignaciones", "Creada", "Iniciado", "Finalizado", "Eliminado");
        db.SaveChanges();
    }

    private NegAsignacion Sut()
    {
        db.ChangeTracker.Clear();
        var est = new EstadoRepositorio(db);
        var vol = new VoluntariaRepositorio(db, est);
        return new NegAsignacion(
            new BebeRepositorio(db, Mock.Of<IMadreRepositorio>(), est), vol,
            new AsignacionRepositorio(db, Mock.Of<IInsumoRepositorio>(), est), est,
            Mock.Of<INegTareas>(), Mock.Of<INegUsuarios>(), db, Mock.Of<INegRegistroActividad>());
    }

    private void Voluntaria(int id, int reales = 0, string estado = "Disponible", bool firmo = true, bool presente = true, bool seFue = false)
    {
        db.VOLUNTARIA.Add(new VOLUNTARIA
        {
            IdVoluntaria = id, Dni = id, Nombre = $"Vol{id}", Apellido = $"Ap{id:D3}", Mail = $"v{id}@test.com",
            IdEstado = estados[$"Voluntarias.{estado}"],
        });
        db.USUARIO.Add(new USUARIO { IdUsuario = id, Dni = id, IdVoluntaria = id, Contrasena = "x" });
        if (firmo)
            db.CONSENTIMIENTO.Add(new CONSENTIMIENTO { dni = id, version = TextoConsentimiento.Version, rol = "Voluntaria", hashTexto = "x", firmaPng = new byte[1] });
        if (presente)
            db.ASISTENCIA.Add(new ASISTENCIA { IdVoluntaria = id, FechaHoraIngreso = Ahora, FechaHoraSalida = seFue ? Ahora : null });
        for (var i = 0; i < reales; i++)
            Abrazo(id, Ahora.AddDays(-100), inicio: true, fin: true);
        db.SaveChanges();
    }

    private ASIGNACION Abrazo(int idVoluntaria, DateTime cuando, bool inicio, bool fin, bool automatico = false, string? estado = null, int idBebe = 999)
    {
        var a = new ASIGNACION
        {
            idVoluntaria = idVoluntaria, idBebe = idBebe, fechaHoraAsignacion = cuando,
            fechaHoraInicio = inicio ? cuando : null, fechaHoraFin = fin ? cuando.AddMinutes(40) : null,
            cierreAutomatico = automatico,
            idEstado = estados["Asignaciones." + (estado ?? (fin ? "Finalizado" : inicio ? "Iniciado" : "Creada"))],
        };
        db.ASIGNACION.Add(a);
        db.SaveChanges();
        return a;
    }

    private void Bebe(int id, int? dias, string estado = "Sin abrazar", bool egresado = false)
    {
        var hoy = NegConversorFecha.FechaCalendarioArgentina(Ahora).ToDateTime(TimeOnly.MinValue);
        db.BEBE.Add(new BEBE
        {
            ID = id, nombre = $"Bebe{id}", IdEstado = estados[$"Bebes.{estado}"],
            FechaIngresoNEO = dias.HasValue ? hoy.AddDays(-dias.Value) : null,
            FechaSalida = egresado ? hoy : null,
        });
        db.SaveChanges();
    }

    private static int De(List<RespuestaAsignaciones> r, int idBebe) => r.Single(a => a.idBebe == idBebe).idVoluntaria;

    [Fact]
    public void EmparejaExperienciaConInternacion_YGuardaElMotivo()
    {
        Voluntaria(1, reales: 2); Voluntaria(2, reales: 12); Voluntaria(3, reales: 6);
        Bebe(1, 30); Bebe(2, 1); Bebe(3, 10);

        var r = Sut().generarAsiganaciones();

        Assert.Equal(2, De(r, 2));
        Assert.Equal(3, De(r, 3));
        Assert.Equal(1, De(r, 1));
        Assert.Equal("12 abrazos realizados, bebé con 1 día de internación", r.Single(a => a.idBebe == 2).motivo);
        // También queda en la base y sale en la lista del día.
        Assert.Equal("2 abrazos realizados, bebé con 30 días de internación",
            Sut().listarAsignacionesHoy(1)!.Single(a => a.idBebe == 1).motivo);
        Assert.All(db.BEBE.ToList(), b => Assert.Equal(estados["Bebes.Asignado"], b.IdEstado));
        Assert.All(db.VOLUNTARIA.ToList(), v => Assert.Equal(estados["Voluntarias.Asignada"], v.IdEstado));
    }

    [Fact]
    public void CierresAutomaticosEliminadosYSinTerminar_NoSumanExperiencia()
    {
        Voluntaria(1); Voluntaria(2, reales: 1);
        for (var i = 0; i < 5; i++)
        {
            Abrazo(1, Ahora.AddDays(-90), inicio: true, fin: true, automatico: true);
            Abrazo(1, Ahora.AddDays(-90), inicio: false, fin: true, automatico: true);
            Abrazo(1, Ahora.AddDays(-90), inicio: true, fin: true, estado: "Eliminado");
            Abrazo(1, Ahora.AddDays(-90), inicio: true, fin: false);
        }
        Bebe(1, 0); Bebe(2, 40);

        var r = Sut().generarAsiganaciones();

        Assert.Equal(2, De(r, 1));
        Assert.StartsWith("Primer abrazo", r.Single(a => a.idVoluntaria == 1).motivo);
    }

    [Fact]
    public void LasQueNuncaEmpezaron_NoCuentanComoCargaDelMes()
    {
        Voluntaria(1); Voluntaria(2);
        for (var i = 0; i < 3; i++) Abrazo(1, Ahora.AddDays(-5), inicio: false, fin: true, automatico: true);
        Abrazo(2, Ahora.AddDays(-5), inicio: true, fin: true);
        Bebe(1, 3);
        Assert.Equal(1, De(Sut().generarAsiganaciones(), 1));
    }

    [Fact]
    public void SoloEntranLasHabilitadas()
    {
        Voluntaria(1);
        Voluntaria(2, reales: 9, firmo: false);
        Voluntaria(3, reales: 9, presente: false);
        Voluntaria(4, reales: 9, seFue: true);
        Voluntaria(5, reales: 9, estado: "Licencia");
        Voluntaria(6, reales: 9, estado: "Inactiva");
        Voluntaria(7, reales: 9, estado: "Carpeta médica");
        Voluntaria(8, reales: 9, estado: "Eliminado");
        Bebe(1, 0); Bebe(2, 1); Bebe(3, 2, egresado: true); Bebe(4, 2, estado: "Abrazado"); Bebe(5, 2, estado: "Eliminado");

        var r = Sut().generarAsiganaciones();

        Assert.Equal(new int?[] { 1, 2 }, r.Select(a => a.idBebe).Order());
        Assert.All(r, a => Assert.Equal(1, a.idVoluntaria));
    }

    [Fact]
    public void NingunaFirmo_AvisaYNoAsigna()
    {
        Voluntaria(1, firmo: false);
        Bebe(1, 0);
        Assert.Throws<ApplicationException>(() => Sut().generarAsiganaciones());
        Assert.Empty(db.ASIGNACION);
    }

    [Fact]
    public void LaQueEstaAbrazando_QuedaAlFinalYConservaSuEstado()
    {
        Voluntaria(1, reales: 9, estado: "Abrazando"); Voluntaria(2);
        Abrazo(1, Ahora, inicio: true, fin: false);
        Bebe(1, 0);
        Assert.Equal(2, De(Sut().generarAsiganaciones(), 1));

        Bebe(2, 0); Bebe(3, 1); Bebe(4, 2);
        var r = Sut().generarAsiganaciones();
        Assert.Contains(r, a => a.idVoluntaria == 1);
        Assert.Equal(estados["Voluntarias.Abrazando"], db.VOLUNTARIA.Single(v => v.IdVoluntaria == 1).IdEstado);
    }

    [Fact]
    public void GenerarDosVeces_NoDuplicaBebes()
    {
        Voluntaria(1); Bebe(1, 0);
        Sut().generarAsiganaciones();
        Assert.Throws<ApplicationException>(() => Sut().generarAsiganaciones());
        Assert.Single(db.ASIGNACION);
    }

    [Fact]
    public void EleccionManual_LoDiceElMotivo()
    {
        Voluntaria(1, reales: 3); Bebe(1, 4);
        var r = Sut().generarAsiganacionTarea(new RequestAsignacionTarea { idVoluntaria = 1, idTarea = 1 });
        Assert.Equal("Elegida a mano. 3 abrazos realizados, bebé con 4 días de internación", r.motivo);
    }

    [Fact]
    public void CambiarLaVoluntaria_CambiaElMotivo_YEditarOtraCosaNo()
    {
        Voluntaria(1); Voluntaria(2, presente: false); Bebe(1, 4);
        var id = Sut().generarAsiganaciones().Single().idAsignacion;

        Sut().modificarAsignacion(id, new RespuestaAsignaciones { idVoluntaria = 1, comentario = "ok" });
        Assert.StartsWith("Primer abrazo", db.ASIGNACION.Single(a => a.idAsignacion == id).motivo);

        // Solo se le puede pasar a quien vino hoy.
        db.ASISTENCIA.Add(new ASISTENCIA { IdVoluntaria = 2, FechaHoraIngreso = Ahora });
        db.SaveChanges();
        Sut().modificarAsignacion(id, new RespuestaAsignaciones { idVoluntaria = 2 });
        Assert.Equal("Cambiada a mano", db.ASIGNACION.Single(a => a.idAsignacion == id).motivo);
    }

    [Fact]
    public void ElCircuitoCompleto_SumaExperienciaSoloAlTerminar()
    {
        Voluntaria(1); Bebe(1, 0);
        var id = Sut().generarAsiganaciones().Single().idAsignacion;
        Sut().registrarInicioAsignacionAbrazo(id);
        Sut().registrarFinAsignacionAbrazo(id, null);

        Assert.StartsWith("1 abrazo realizado", Sut().generarAsiganaciones().Single().motivo);
    }
}

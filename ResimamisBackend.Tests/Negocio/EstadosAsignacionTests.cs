using Moq;
using ResimamisBackend.Datos;
using ResimamisBackend.Datos.Interfaces;
using ResimamisBackend.Entidades;
using ResimamisBackend.Negocio;
using ResimamisBackend.Negocio.Interfaces;
using ResimamisBackend.Tests.Infra;

namespace ResimamisBackend.Tests.Negocio;

/// <summary>Voluntaria, bebé y asignación tienen que contar siempre la misma historia (repositorios reales).</summary>
public class EstadosAsignacionTests
{
    private readonly ApplicationDbContext db = TestDb.Crear();
    private readonly Dictionary<string, int> estados = new();

    public EstadosAsignacionTests()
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
        Ambito(1, "Voluntarias", "Creada", "Abrazando", "Disponible", "Asignada", "Eliminado", "Inactiva", "Licencia", "Carpeta médica");
        Ambito(2, "Bebes", "Sin abrazar", "Asignado", "Abrazado", "Eliminado");
        Ambito(3, "Asignaciones", "Creada", "Iniciado", "Finalizado", "Eliminado");
        Ambito(4, "Usuarios", "Creado", "Eliminado");
        Ambito(5, "Asistencias", "Creada", "Eliminado");
        db.ROL.Add(new ROL { IdRol = 3, Nombre = "Coordinadora", Descripcion = "Gestión" });
        db.TAREA.Add(new TAREA { idTarea = 1, nombre = "Ordenar" });
        foreach (var v in new[] { 1, 2, 3 })
        {
            db.VOLUNTARIA.Add(new VOLUNTARIA { IdVoluntaria = v, Dni = v, Nombre = $"Vol{v}", Apellido = "Test", Mail = $"v{v}@test.com", IdEstado = estados["Voluntarias.Disponible"] });
            db.USUARIO.Add(new USUARIO { IdUsuario = v, Dni = v, IdVoluntaria = v, Contrasena = BCrypt.Net.BCrypt.HashPassword("clave-test", 4), idEstado = estados["Usuarios.Creado"] });
            db.CONSENTIMIENTO.Add(new CONSENTIMIENTO { dni = v, version = TextoConsentimiento.Version, rol = "Voluntaria", hashTexto = "x", firmaPng = new byte[1] });
            if (v != 3) // la 3 no vino hoy
                db.ASISTENCIA.Add(new ASISTENCIA { IdVoluntaria = v, FechaHoraIngreso = DateTime.UtcNow });
        }
        foreach (var b in new[] { 10, 11, 12 })
            db.BEBE.Add(new BEBE { ID = b, nombre = $"Bebe{b}", apellido = "Test", Sexo = "F", FechaNacimiento = DateTime.UtcNow.AddDays(-20), IdEstado = estados["Bebes.Sin abrazar"] });
        db.SaveChanges();
    }

    private EstadoRepositorio Est() => new(db);

    private NegAsignacion Asignaciones()
    {
        db.ChangeTracker.Clear();
        return new NegAsignacion(
            new BebeRepositorio(db, Mock.Of<IMadreRepositorio>(), Est()), new VoluntariaRepositorio(db, Est()),
            new AsignacionRepositorio(db, Mock.Of<IInsumoRepositorio>(), Est()), Est(),
            Mock.Of<INegTareas>(), Mock.Of<INegUsuarios>(), db, Mock.Of<INegRegistroActividad>());
    }

    private NegVoluntaria Voluntarias()
    {
        db.ChangeTracker.Clear();
        return new NegVoluntaria(new VoluntariaRepositorio(db, Est()), Mock.Of<IHorarioRepositorio>(), Est(), Mock.Of<INegRegistroActividad>(), db);
    }

    private NegBebes Bebes()
    {
        db.ChangeTracker.Clear();
        return new NegBebes(new BebeRepositorio(db, Mock.Of<IMadreRepositorio>(), Est()), Mock.Of<IMadreRepositorio>(),
            Mock.Of<INegSalas>(), Mock.Of<IGenericosRepositorio>(), Mock.Of<INegRegistroActividad>(), db);
    }

    private NegUsuarios Usuarios()
    {
        db.ChangeTracker.Clear();
        return new NegUsuarios(db, Est(), new UsuarioRepositorio(db, Est()), new VoluntariaRepositorio(db, Est()),
            Mock.Of<INegEnvioMail>(), Mock.Of<INegRegistroActividad>());
    }

    private int Asignar(int voluntaria, int bebe) =>
        Asignaciones().generarAsiganacionTarea(new RequestAsignacionTarea { idVoluntaria = voluntaria, idTarea = bebe }).idAsignacion;

    private string Voluntaria(int id) => Nombre(db.VOLUNTARIA.Where(v => v.IdVoluntaria == id).Select(v => v.IdEstado).Single());
    private string Bebe(int id) => Nombre(db.BEBE.Where(b => b.ID == id).Select(b => b.IdEstado).Single());
    private string Asignacion(int id) => Nombre(db.ASIGNACION.Where(a => a.idAsignacion == id).Select(a => (int?)a.idEstado).Single());
    private string Nombre(int? idEstado) => estados.Single(e => e.Value == idEstado).Key.Split('.')[1];

    [Fact]
    public void CambiarABebeYaAsignado_SeRechaza()
    {
        var a = Asignar(1, 10);
        Asignar(2, 11);
        Assert.Throws<ConflictException>(() => Asignaciones().modificarAsignacion(a, new RespuestaAsignaciones { idVoluntaria = 1, idBebe = 11 }));
    }

    [Theory]
    [InlineData("Licencia", 2)]
    [InlineData("Eliminado", 2)]
    [InlineData("Disponible", 3)] // no fichó entrada hoy
    public void PasarElAbrazoAQuienNoPuede_SeRechaza(string estado, int nueva)
    {
        var a = Asignar(1, 10);
        db.VOLUNTARIA.Single(v => v.IdVoluntaria == nueva).IdEstado = estados[$"Voluntarias.{estado}"];
        db.SaveChanges();

        Assert.Throws<ApplicationException>(() => Asignaciones().modificarAsignacion(a, new RespuestaAsignaciones { idVoluntaria = nueva }));
        Assert.Equal(1, db.ASIGNACION.Single(x => x.idAsignacion == a).idVoluntaria);
    }

    [Fact]
    public void PasarElAbrazoAUnaPresente_LiberaALaAnterior()
    {
        var a = Asignar(1, 10);
        Asignaciones().modificarAsignacion(a, new RespuestaAsignaciones { idVoluntaria = 2 });
        Assert.Equal("Disponible", Voluntaria(1));
        Assert.Equal("Asignada", Voluntaria(2));
        Assert.Equal("Asignado", Bebe(10));
    }

    [Fact]
    public void AbrazoTerminado_SePuedeCorregirAunqueNoHayaVenido()
    {
        var a = Asignar(1, 10);
        Asignaciones().registrarInicioAsignacionAbrazo(a);
        Asignaciones().registrarFinAsignacionAbrazo(a, null);
        Assert.True(Asignaciones().modificarAsignacion(a, new RespuestaAsignaciones { idVoluntaria = 3 }));
    }

    [Fact]
    public void TareaOAsignacionNueva_NoLeSacaElAbrazando()
    {
        Asignaciones().registrarInicioAsignacionAbrazo(Asignar(1, 10));
        Asignaciones().generarAsignacionTareaCatalogo(new RequestAsignacionTarea { idVoluntaria = 1, idTarea = 1 });
        Assert.Equal("Abrazando", Voluntaria(1));

        var otra = Asignar(2, 11);
        Asignaciones().modificarAsignacion(otra, new RespuestaAsignaciones { idVoluntaria = 1 });
        Assert.Equal("Abrazando", Voluntaria(1));
        Assert.Equal("Disponible", Voluntaria(2));
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void CerrarOBorrarElAbrazoEnCurso_ConOtroPendiente_QuedaAsignada(bool cerrar)
    {
        var a = Asignar(1, 10);
        Asignar(1, 11);
        Asignaciones().registrarInicioAsignacionAbrazo(a);

        if (cerrar) Asignaciones().CerrarAbrazosSinFinalizar(incluirEnCursoDeHoy: true);
        else Asignaciones().eliminarAsignacion(a);

        Assert.Equal("Asignada", Voluntaria(1));
        Assert.Equal("Sin abrazar", Bebe(10));
        Assert.Equal("Asignado", Bebe(11));
    }

    [Fact]
    public void BajaDeVoluntaria_CancelaLoPendienteYLiberaAlBebe()
    {
        var a = Asignar(1, 10);
        Voluntarias().eliminarVoluntaria(1);
        Assert.Equal("Eliminado", Voluntaria(1));
        Assert.Equal("Eliminado", Asignacion(a));
        Assert.Equal("Sin abrazar", Bebe(10));
    }

    [Fact]
    public void BajaConAbrazoEnCurso_SeRechaza()
    {
        Asignaciones().registrarInicioAsignacionAbrazo(Asignar(1, 10));
        Assert.Throws<ConflictException>(() => Voluntarias().eliminarVoluntaria(1));
        Assert.Throws<ConflictException>(() => Bebes().eliminarBebe(10));
        Assert.Equal("Abrazando", Voluntaria(1));
        Assert.Equal("Abrazado", Bebe(10));
    }

    [Fact]
    public void BajaDeBebe_LiberaALaVoluntaria()
    {
        var a = Asignar(1, 10);
        Bebes().eliminarBebe(10);
        Assert.Equal("Eliminado", Bebe(10));
        Assert.Equal("Eliminado", Asignacion(a));
        Assert.Equal("Disponible", Voluntaria(1));
    }

    private void Salida(int idVoluntaria)
    {
        db.ChangeTracker.Clear();
        new AsistenciaRepositorio(db, Est()).registrarAsistenciaSalida(idVoluntaria);
    }

    [Fact]
    public void SeVaSinEmpezarElAbrazo_LiberaAlBebeYYaNoPuedeIniciarlo()
    {
        var a = Asignar(1, 10);
        Salida(1);

        Assert.Equal("Eliminado", Asignacion(a));
        Assert.Equal("Sin abrazar", Bebe(10));
        Assert.Equal("Disponible", Voluntaria(1));
        Assert.ThrowsAny<Exception>(() => Asignaciones().registrarInicioAsignacionAbrazo(a));
        Asignar(2, 10); // el bebé se le puede dar a otra
        Assert.Equal("Asignado", Bebe(10));
    }

    [Fact]
    public void SeVaAbrazando_SigueSinPoderse()
    {
        var a = Asignar(1, 10);
        Asignaciones().registrarInicioAsignacionAbrazo(a);
        Assert.Throws<ApplicationException>(() => Salida(1));
        Assert.Equal("Iniciado", Asignacion(a));
        Assert.Null(db.ASISTENCIA.Single(x => x.IdVoluntaria == 1).FechaHoraSalida);
    }

    [Fact]
    public void ForzarEstadoDelBebe_NoPuedeContradecirSusAsignaciones()
    {
        Asignar(1, 10);
        Assert.Throws<ConflictException>(() => Bebes().actualizarEstadoBebe(10, estados["Bebes.Sin abrazar"]));
        Assert.Throws<ApplicationException>(() => Bebes().actualizarEstadoBebe(11, estados["Bebes.Asignado"]));
        Assert.Throws<ApplicationException>(() => Bebes().actualizarEstadoBebe(10, estados["Bebes.Abrazado"]));
    }

    [Fact]
    public void VoluntariaQueVuelve_PuedeRecibirUnAccesoNuevo()
    {
        db.VOLUNTARIA.Single(v => v.IdVoluntaria == 2).IdRol = 3;
        const int dni = 30111222;
        db.USUARIO.Single(u => u.IdVoluntaria == 1).Dni = dni;
        db.SaveChanges();
        USUARIO Nuevo(int idVoluntaria) => new() { Dni = dni, IdVoluntaria = idVoluntaria, Contrasena = "Nueva1234" };

        // Con la voluntaria activa el DNI sigue ocupado.
        db.VOLUNTARIA.Add(new VOLUNTARIA { IdVoluntaria = 4, Dni = dni, Nombre = "Vol1", Apellido = "Test", Mail = "v1@test.com", IdEstado = estados["Voluntarias.Disponible"] });
        db.SaveChanges();
        Assert.Throws<ConflictException>(() => Usuarios().RegistrarUsuario(2, Nuevo(4)));

        Voluntarias().eliminarVoluntaria(1);
        Usuarios().RegistrarUsuario(2, Nuevo(4));
        Assert.Equal(4, Usuarios().IdVoluntariaPorDni(dni));
        Assert.True(Usuarios().EsSesionOperativaPorDni(dni));
    }

    [Fact]
    public void ActividadDeQuienVolvio_QuedaASuNombreNuevo()
    {
        // Usuario 1 (viejo, eliminado) y 4 (nuevo) comparten DNI y apuntan a fichas distintas.
        db.VOLUNTARIA.Add(new VOLUNTARIA { IdVoluntaria = 4, Dni = 1, Nombre = "Nueva", Apellido = "Ficha", Mail = "n@test.com", IdEstado = estados["Voluntarias.Disponible"] });
        db.USUARIO.Single(u => u.IdUsuario == 1).idEstado = estados["Usuarios.Eliminado"];
        db.USUARIO.Add(new USUARIO { IdUsuario = 4, Dni = 1, IdVoluntaria = 4, Contrasena = "x", idEstado = estados["Usuarios.Creado"] });
        db.SaveChanges();
        db.ChangeTracker.Clear();
        var http = new Microsoft.AspNetCore.Http.HttpContextAccessor
        {
            HttpContext = new Microsoft.AspNetCore.Http.DefaultHttpContext
            {
                User = new System.Security.Claims.ClaimsPrincipal(new System.Security.Claims.ClaimsIdentity(
                    new[] { new System.Security.Claims.Claim(System.Security.Claims.ClaimTypes.NameIdentifier, "1") }))
            }
        };

        new NegRegistroActividad(db, Est(), http, Mock.Of<Microsoft.Extensions.Logging.ILogger<NegRegistroActividad>>())
            .Registrar(TiposMovimientoActividad.Alta, TiposRegistroActividad.Bebe, 10, "x");

        Assert.Equal(4, db.REGISTROACTIVIDAD.Single().idVoluntariaResponsable);
    }

    [Fact]
    public void VoluntariaDadaDeBaja_NoEntraNiSigueConSuSesion()
    {
        Assert.True(Usuarios().EsSesionOperativaPorDni(1));
        Voluntarias().eliminarVoluntaria(1);

        Assert.False(Usuarios().EsSesionOperativaPorDni(1));
        var ex = Assert.Throws<ApplicationException>(() => Usuarios().Loguear(new RequestLogin { Dni = 1, Contrasena = "clave-test" }));
        Assert.Equal("Usuario no disponible.", ex.Message);
    }
}

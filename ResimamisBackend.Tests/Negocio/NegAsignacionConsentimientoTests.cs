using Moq;
using ResimamisBackend.Datos;
using ResimamisBackend.Datos.Interfaces;
using ResimamisBackend.Entidades;
using ResimamisBackend.Negocio;
using ResimamisBackend.Negocio.Interfaces;
using ResimamisBackend.Tests.Infra;

namespace ResimamisBackend.Tests.Negocio;

/// <summary>Sin el consentimiento firmado una voluntaria no puede recibir abrazos.</summary>
public class NegAsignacionConsentimientoTests
{
    private const int IdVoluntaria = 7;
    private const int DniVoluntaria = 30111222;
    private const int IdBebe = 40;

    private static NegAsignacion Crear(ApplicationDbContext db)
    {
        var bebes = new Mock<IBebeRepositorio>();
        bebes.Setup(b => b.obtenerBebesAbrazarPorIds(It.IsAny<List<int>>()))
            .Returns(new List<BEBE> { new() { ID = IdBebe } });

        return new NegAsignacion(bebes.Object, Mock.Of<IVoluntariaRepositorio>(), Mock.Of<IAsignacionRepositorio>(),
            Mock.Of<IEstadoRepositorio>(), Mock.Of<INegTareas>(), Mock.Of<INegUsuarios>(), db, Mock.Of<INegRegistroActividad>());
    }

    private static ApplicationDbContext BaseConVoluntaria()
    {
        var db = TestDb.Crear();
        db.VOLUNTARIA.Add(new VOLUNTARIA { IdVoluntaria = IdVoluntaria, Nombre = "Lucía", Apellido = "Pérez", Mail = "lucia@test.com" });
        db.USUARIO.Add(new USUARIO { IdUsuario = 1, Dni = DniVoluntaria, IdVoluntaria = IdVoluntaria, Contrasena = "x" });
        db.SaveChanges();
        return db;
    }

    private static RequestAsignacionTareas Pedido() => new()
    {
        idVoluntarias = new List<int> { IdVoluntaria },
        idTareas = new List<int> { IdBebe },
    };

    [Fact]
    public void SinConsentimiento_NoSeLeAsignaUnAbrazo()
    {
        var db = BaseConVoluntaria();

        var ex = Assert.Throws<ApplicationException>(() => Crear(db).generarAsignacionesSeleccion(Pedido()));

        Assert.Contains("Lucía Pérez", ex.Message);
        Assert.Contains("consentimiento", ex.Message);
        Assert.Empty(db.ASIGNACION);
    }

    [Fact]
    public void ConConsentimientoDeOtraVersion_TampocoPuede()
    {
        var db = BaseConVoluntaria();
        db.CONSENTIMIENTO.Add(new CONSENTIMIENTO { dni = DniVoluntaria, version = "0", rol = "Voluntaria", hashTexto = "x", firmaPng = new byte[1] });
        db.SaveChanges();

        var ex = Assert.Throws<ApplicationException>(() => Crear(db).generarAsignacionesSeleccion(Pedido()));
        Assert.Contains("consentimiento", ex.Message);
    }

    [Fact]
    public void ConConsentimientoVigente_PasaElControl()
    {
        var db = BaseConVoluntaria();
        db.CONSENTIMIENTO.Add(new CONSENTIMIENTO { dni = DniVoluntaria, version = TextoConsentimiento.Version, rol = "Voluntaria", hashTexto = TextoConsentimiento.Hash, firmaPng = new byte[1] });
        db.SaveChanges();

        // Pasa el control del consentimiento y corta después porque no fichó entrada hoy.
        var ex = Assert.Throws<ApplicationException>(() => Crear(db).generarAsignacionesSeleccion(Pedido()));
        Assert.DoesNotContain("consentimiento", ex.Message);
    }
}

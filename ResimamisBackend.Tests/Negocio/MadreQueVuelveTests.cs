using Moq;
using ResimamisBackend.Datos;
using ResimamisBackend.Datos.Interfaces;
using ResimamisBackend.Entidades;
using ResimamisBackend.Negocio;
using ResimamisBackend.Negocio.Interfaces;
using ResimamisBackend.Tests.Infra;

namespace ResimamisBackend.Tests.Negocio;

/// <summary>Una madre dada de baja que se carga de nuevo recupera su ficha (repositorio real).</summary>
public class MadreQueVuelveTests
{
    private const int Dni = 41000001;
    private readonly ApplicationDbContext db = TestDb.Crear();
    private readonly Mock<INegRegistroActividad> actividad = new();

    public MadreQueVuelveTests()
    {
        db.AMBITO.Add(new AMBITO { idAmbito = 1, nombre = "Madres", descripcion = "Madres" });
        db.AMBITO.Add(new AMBITO { idAmbito = 2, nombre = "Bebes", descripcion = "Bebes" });
        db.ESTADO.Add(new ESTADO { idEstado = 1, nombre = "Eliminado", descripcion = "x", idAmbito = 1 });
        db.ESTADO.Add(new ESTADO { idEstado = 2, nombre = "Sin abrazar", descripcion = "x", idAmbito = 2 });
        db.LOCALIDAD.Add(new LOCALIDAD { idLocalidad = 1, nombre = "Córdoba" });
        db.SaveChanges();
    }

    private NegMadres Madres()
    {
        db.ChangeTracker.Clear();
        var genericos = new Mock<IGenericosRepositorio>();
        genericos.Setup(g => g.existeLocalidad(It.IsAny<int>())).Returns(true);
        return new NegMadres(new MadreRepositorio(db, new EstadoRepositorio(db)), Mock.Of<INegBebes>(), genericos.Object, actividad.Object, db);
    }

    private static MADRE Alta(string nombreBebe, long celular = 3515000001, int? dniBebe = null) => new()
    {
        Nombre = "Laura", Apellido = "Diaz", Dni = Dni, FechaNacimiento = new DateTime(1994, 4, 4, 0, 0, 0, DateTimeKind.Utc),
        Localidad = 1, EstadoCivil = 1, CantidadHijos = 1, MotivoAbrazo = "Prematuro", Celular = celular,
        Bebe = new List<BEBE> { new() { nombre = nombreBebe, apellido = "Diaz", Sexo = "F", Dni = dniBebe, FechaNacimiento = DateTime.UtcNow.AddDays(-10) } }
    };

    [Fact]
    public void DadaDeBaja_SeReactivaLaMismaFichaConSusBebes()
    {
        Madres().registrarMadre(Alta("Ana"));
        var id = db.MADRE.Single().IdMadre;
        Madres().eliminarMadre(id);

        Assert.True(Madres().registrarMadre(Alta("Berta", 3515999999)).Exito);

        var madre = Madres().consultarMadrePorDni(Dni);
        Assert.Equal(id, madre.IdMadre);
        Assert.Equal(3515999999, madre.Celular);
        Assert.Equal(new[] { "Ana", "Berta" }, madre.Bebe!.Select(b => b.nombre).OrderBy(n => n));
        Assert.Equal(2, db.BEBE.Single(b => b.nombre == "Berta").IdEstado);
        Assert.Single(Madres().listarMadres());
        Assert.Single(db.MADRE);
        actividad.Verify(a => a.Registrar(TiposMovimientoActividad.Alta, TiposRegistroActividad.Madre, id, It.IsAny<string>()), Times.Exactly(2));
    }

    [Fact]
    public void Activa_SigueRechazandoElDniRepetido()
    {
        Madres().registrarMadre(Alta("Ana"));
        Assert.Throws<ApplicationException>(() => Madres().registrarMadre(Alta("Berta")));
        Assert.Single(db.BEBE);
    }

    [Fact]
    public void SiElBebeNoSePuedeCargar_LaMadreSigueDeBaja()
    {
        Madres().registrarMadre(Alta("Ana", dniBebe: 51000001));
        Madres().eliminarMadre(db.MADRE.Single().IdMadre);

        Assert.Throws<ApplicationException>(() => Madres().registrarMadre(Alta("Berta", dniBebe: 51000001)));

        Assert.Empty(Madres().listarMadres());
        Assert.Single(db.BEBE);
    }
}

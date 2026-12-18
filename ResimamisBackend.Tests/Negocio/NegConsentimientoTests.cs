using Moq;
using ResimamisBackend.Datos;
using ResimamisBackend.Entidades;
using ResimamisBackend.Negocio;
using ResimamisBackend.Negocio.Interfaces;
using ResimamisBackend.Tests.Infra;

namespace ResimamisBackend.Tests.Negocio;

/// <summary>Firma del consentimiento: guarda firma, versión, hash, IP y dispositivo, sin duplicar.</summary>
public class NegConsentimientoTests
{
    private const int DniVoluntaria = 30111222;
    private const int DniCoordinadora = 28999888;

    /// <summary>PNG válido: cabecera real y relleno hasta pasar el mínimo de un trazo.</summary>
    private static string FirmaBase64()
    {
        var bytes = new byte[600];
        new byte[] { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A }.CopyTo(bytes, 0);
        return "data:image/png;base64," + Convert.ToBase64String(bytes);
    }

    private static (NegConsentimiento Neg, ApplicationDbContext Db) Crear()
    {
        var db = TestDb.Crear();
        var usuarios = new Mock<INegUsuarios>();
        usuarios.Setup(u => u.EsCoordinadoraPorDni(DniCoordinadora)).Returns(true);
        usuarios.Setup(u => u.ValidarCoordinadora(It.Is<int>(d => d != DniCoordinadora)))
            .Throws(new ForbiddenException("No tiene permisos para esta operación."));
        return (new NegConsentimiento(db, usuarios.Object), db);
    }

    private static ConsentimientoFirmarRequest Pedido(bool acepto = true, string? version = null, string? firma = null) => new()
    {
        Acepto = acepto,
        Version = version ?? TextoConsentimiento.Version,
        FirmaPng = firma ?? FirmaBase64(),
    };

    [Fact]
    public void SinFirmar_DevuelveElTextoVigente()
    {
        var (neg, _) = Crear();

        var estado = neg.ObtenerEstado(DniVoluntaria);

        Assert.False(estado.Firmado);
        Assert.Equal(TextoConsentimiento.Version, estado.Version);
        Assert.Equal(TextoConsentimiento.Texto, estado.Texto);
    }

    [Fact]
    public void Firmar_GuardaFirmaVersionHashIpYDispositivo()
    {
        var (neg, db) = Crear();

        var estado = neg.Firmar(DniVoluntaria, Pedido(), "181.1.2.3", "Mozilla/5.0 (Android)");

        Assert.True(estado.Firmado);
        var fila = db.CONSENTIMIENTO.Single();
        Assert.Equal(DniVoluntaria, fila.dni);
        Assert.Equal("Voluntaria", fila.rol);
        Assert.Equal(TextoConsentimiento.Hash, fila.hashTexto);
        Assert.Equal(64, fila.hashTexto.Length);
        Assert.Equal(600, fila.firmaPng.Length);
        Assert.Equal("181.1.2.3", fila.ip);
        Assert.Equal("Mozilla/5.0 (Android)", fila.dispositivo);
    }

    [Fact]
    public void Coordinadora_QuedaConSuRol()
    {
        var (neg, db) = Crear();

        neg.Firmar(DniCoordinadora, Pedido(), null, null);

        Assert.Equal("Coordinadora", db.CONSENTIMIENTO.Single().rol);
    }

    [Fact]
    public void FirmarDosVeces_NoDuplica()
    {
        var (neg, db) = Crear();

        neg.Firmar(DniVoluntaria, Pedido(), null, null);
        neg.Firmar(DniVoluntaria, Pedido(), null, null);

        Assert.Equal(1, db.CONSENTIMIENTO.Count());
    }

    [Theory]
    [InlineData(false, null, null)]                 // no marcó "acepto"
    [InlineData(true, "0", null)]                   // versión vieja
    [InlineData(true, null, "")]                    // sin firma
    [InlineData(true, null, "esto-no-es-base64!")]  // basura
    [InlineData(true, null, "aG9sYQ==")]            // base64 que no es PNG
    public void PedidoInvalido_NoGuarda(bool acepto, string? version, string? firma)
    {
        var (neg, db) = Crear();

        Assert.Throws<ApplicationException>(() => neg.Firmar(DniVoluntaria, Pedido(acepto, version, firma), null, null));
        Assert.Empty(db.CONSENTIMIENTO);
    }

    [Fact]
    public void ImagenDeOtraPersona_SoloLaVeLaCoordinadora()
    {
        var (neg, db) = Crear();
        neg.Firmar(DniVoluntaria, Pedido(), null, null);
        var id = db.CONSENTIMIENTO.Single().idConsentimiento;

        Assert.Equal(600, neg.ObtenerImagenFirma(DniVoluntaria, id).Length);
        Assert.Equal(600, neg.ObtenerImagenFirma(DniCoordinadora, id).Length);
        Assert.Throws<ForbiddenException>(() => neg.ObtenerImagenFirma(12345678, id));
        Assert.Throws<ForbiddenException>(() => neg.ListarFirmas(DniVoluntaria));
    }
}

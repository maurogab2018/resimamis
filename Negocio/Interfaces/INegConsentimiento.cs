using ResimamisBackend.Entidades;

namespace ResimamisBackend.Negocio.Interfaces;

public interface INegConsentimiento
{
    /// <summary>Texto vigente y si la usuaria ya lo firmó.</summary>
    ConsentimientoEstado ObtenerEstado(int dni);

    /// <summary>Registra la firma de la versión vigente. Si ya la había firmado, no duplica.</summary>
    ConsentimientoEstado Firmar(int dni, ConsentimientoFirmarRequest request, string? ip, string? dispositivo);

    /// <summary>Firmas registradas (solo coordinadoras).</summary>
    List<ConsentimientoFirmaItem> ListarFirmas(int dniSolicitante);

    /// <summary>Imagen PNG de una firma (solo coordinadoras, o la propia usuaria).</summary>
    byte[] ObtenerImagenFirma(int dniSolicitante, int idConsentimiento);
}

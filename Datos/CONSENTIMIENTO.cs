using System.ComponentModel.DataAnnotations;

namespace ResimamisBackend.Datos
{
    /// <summary>
    /// Consentimiento firmado por una voluntaria o coordinadora: qué versión del texto aceptó,
    /// el hash de ese texto exacto, la imagen de su firma y desde dónde firmó. Es la prueba de
    /// la firma electrónica (Ley 25.506). Una fila por usuaria y versión.
    /// </summary>
    public class CONSENTIMIENTO
    {
        [Key]
        public int idConsentimiento { get; set; }

        public int dni { get; set; }

        /// <summary>Voluntaria o Coordinadora al momento de firmar.</summary>
        [MaxLength(20)]
        public string rol { get; set; } = "";

        [MaxLength(20)]
        public string version { get; set; } = "";

        /// <summary>SHA-256 (hex) del texto exacto que aceptó.</summary>
        [MaxLength(64)]
        public string hashTexto { get; set; } = "";

        /// <summary>Imagen PNG de la firma dibujada en pantalla.</summary>
        public byte[] firmaPng { get; set; } = Array.Empty<byte>();

        /// <summary>UTC.</summary>
        public DateTime fechaFirma { get; set; }

        [MaxLength(64)]
        public string? ip { get; set; }

        [MaxLength(300)]
        public string? dispositivo { get; set; }
    }
}

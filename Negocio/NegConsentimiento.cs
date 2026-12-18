using Microsoft.EntityFrameworkCore;
using ResimamisBackend.Datos;
using ResimamisBackend.Entidades;
using ResimamisBackend.Negocio.Interfaces;

namespace ResimamisBackend.Negocio
{
    /// <summary>
    /// Firma del consentimiento de voluntarias y coordinadoras. Guarda la imagen de la firma con
    /// la versión y el hash del texto aceptado, la fecha, la IP y el dispositivo.
    /// </summary>
    public class NegConsentimiento(ApplicationDbContext db, INegUsuarios negUsuarios) : INegConsentimiento
    {
        /// <summary>Una firma dibujada pesa pocos KB; el tope evita que suban cualquier cosa.</summary>
        public const int MaxBytesFirma = 300_000;

        /// <summary>Por debajo de esto el trazo está prácticamente vacío.</summary>
        public const int MinBytesFirma = 200;

        private static readonly byte[] CabeceraPng = { 0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A };

        public ConsentimientoEstado ObtenerEstado(int dni)
        {
            var fecha = db.CONSENTIMIENTO.AsNoTracking()
                .Where(c => c.dni == dni && c.version == TextoConsentimiento.Version)
                .Select(c => (DateTime?)c.fechaFirma)
                .FirstOrDefault();

            return new ConsentimientoEstado
            {
                Firmado = fecha.HasValue,
                Version = TextoConsentimiento.Version,
                Titulo = TextoConsentimiento.Titulo,
                Texto = TextoConsentimiento.Texto,
                FechaFirma = fecha,
            };
        }

        public ConsentimientoEstado Firmar(int dni, ConsentimientoFirmarRequest request, string? ip, string? dispositivo)
        {
            if (request == null || !request.Acepto)
                throw new ApplicationException("Tenés que marcar que leíste y aceptás el consentimiento.");
            if (request.Version != TextoConsentimiento.Version)
                throw new ApplicationException("El texto del consentimiento cambió. Volvé a cargar la página y leelo de nuevo.");

            var png = LeerPng(request.FirmaPng);

            var estado = ObtenerEstado(dni);
            if (estado.Firmado)
                return estado;

            db.CONSENTIMIENTO.Add(new CONSENTIMIENTO
            {
                dni = dni,
                rol = negUsuarios.EsCoordinadoraPorDni(dni) ? "Coordinadora" : "Voluntaria",
                version = TextoConsentimiento.Version,
                hashTexto = TextoConsentimiento.Hash,
                firmaPng = png,
                fechaFirma = DateTime.UtcNow,
                ip = Recortar(ip, 64),
                dispositivo = Recortar(dispositivo, 300),
            });
            db.SaveChanges();
            return ObtenerEstado(dni);
        }

        public List<ConsentimientoFirmaItem> ListarFirmas(int dniSolicitante)
        {
            negUsuarios.ValidarCoordinadora(dniSolicitante);

            var nombres = (from u in db.USUARIO.AsNoTracking()
                           join v in db.VOLUNTARIA.AsNoTracking() on u.IdVoluntaria equals v.IdVoluntaria
                           select new { u.Dni, v.Nombre, v.Apellido })
                .ToList()
                .GroupBy(x => x.Dni)
                .ToDictionary(g => g.Key, g => $"{g.First().Nombre} {g.First().Apellido}".Trim());

            return db.CONSENTIMIENTO.AsNoTracking()
                .OrderByDescending(c => c.fechaFirma)
                .Select(c => new ConsentimientoFirmaItem
                {
                    IdConsentimiento = c.idConsentimiento,
                    Dni = c.dni,
                    Rol = c.rol,
                    Version = c.version,
                    FechaFirma = c.fechaFirma,
                    Ip = c.ip,
                    Dispositivo = c.dispositivo,
                })
                .ToList()
                .Select(f => { f.Nombre = nombres.GetValueOrDefault(f.Dni, ""); return f; })
                .ToList();
        }

        public byte[] ObtenerImagenFirma(int dniSolicitante, int idConsentimiento)
        {
            var firma = db.CONSENTIMIENTO.AsNoTracking()
                .Where(c => c.idConsentimiento == idConsentimiento)
                .Select(c => new { c.dni, c.firmaPng })
                .FirstOrDefault()
                ?? throw new NotFoundException("No se encontró esa firma.");

            if (firma.dni != dniSolicitante)
                negUsuarios.ValidarCoordinadora(dniSolicitante);
            return firma.firmaPng;
        }

        private static byte[] LeerPng(string? base64)
        {
            if (string.IsNullOrWhiteSpace(base64))
                throw new ApplicationException("Falta la firma.");

            var datos = base64.Trim();
            var coma = datos.IndexOf(',');
            if (datos.StartsWith("data:", StringComparison.OrdinalIgnoreCase) && coma > 0)
                datos = datos[(coma + 1)..];

            byte[] bytes;
            try
            {
                bytes = Convert.FromBase64String(datos);
            }
            catch (FormatException)
            {
                throw new ApplicationException("La firma no tiene un formato válido.");
            }

            if (bytes.Length > MaxBytesFirma)
                throw new ApplicationException("La imagen de la firma es demasiado grande.");
            if (bytes.Length < MinBytesFirma || !bytes.AsSpan(0, CabeceraPng.Length).SequenceEqual(CabeceraPng))
                throw new ApplicationException("La firma no es una imagen válida. Firmá en el recuadro.");
            return bytes;
        }

        private static string? Recortar(string? texto, int max)
        {
            if (string.IsNullOrWhiteSpace(texto)) return null;
            texto = texto.Trim();
            return texto.Length <= max ? texto : texto[..max];
        }
    }
}

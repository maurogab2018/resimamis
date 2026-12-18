namespace ResimamisBackend.Entidades;

/// <summary>Lo que necesita el front para saber si pedir la firma y qué texto mostrar.</summary>
public class ConsentimientoEstado
{
    public bool Firmado { get; set; }
    public string Version { get; set; } = "";
    public string Titulo { get; set; } = "";
    public string Texto { get; set; } = "";
    /// <summary>UTC. Solo si ya firmó la versión vigente.</summary>
    public DateTime? FechaFirma { get; set; }
}

public class ConsentimientoFirmarRequest
{
    /// <summary>Versión del texto que leyó (tiene que ser la vigente).</summary>
    public string? Version { get; set; }
    public bool Acepto { get; set; }
    /// <summary>PNG de la firma en base64 (con o sin el prefijo data:image/png;base64,).</summary>
    public string? FirmaPng { get; set; }
}

/// <summary>Una firma registrada, sin la imagen (la imagen se pide aparte).</summary>
public class ConsentimientoFirmaItem
{
    public int IdConsentimiento { get; set; }
    public int Dni { get; set; }
    public string Nombre { get; set; } = "";
    public string Rol { get; set; } = "";
    public string Version { get; set; } = "";
    public DateTime FechaFirma { get; set; }
    public string? Ip { get; set; }
    public string? Dispositivo { get; set; }
}

using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace ResimamisBackend.Negocio
{
    /// <summary>
    /// Defensas del asistente ante lo que puede hacer mal el modelo: argumentos rotos o repetidos,
    /// la misma consulta en bucle, decir que hizo algo que no hizo y períodos que no se entienden.
    /// </summary>
    public partial class NegAsistente
    {
        // ---------- Ejecución segura de herramientas ----------

        private const int MaxCaracteresResultado = 30000;

        private static readonly HashSet<string> HerramientasQueEscriben = new() { "generar_asignaciones_abrazos", "avisar_voluntarias_push" };

        /// <summary>Consultas ya hechas en esta pregunta (herramienta + argumentos → resultado).</summary>
        private readonly Dictionary<string, string> consultasHechas = new();

        /// <summary>Ejecuta una llamada del modelo. Nunca lanza: un argumento roto no puede tirar toda la respuesta.</summary>
        private (string Resultado, bool Repetida) EjecutarLlamada(string nombre, string? argumentosCrudos)
        {
            string argumentos;
            try
            {
                argumentos = CorregirAnioInventado(NormalizarArgumentos(argumentosCrudos), textoConversacion, HoyArgentina().ToDateTime(TimeOnly.MinValue));
                argumentos = TodoElAnio(RankingHistorico(nombre, argumentos, preguntaActual), preguntaActual);
                nombre = RankingQueCorresponde(nombre, textoConversacion);
                nombre = PersonasEnVezDeMeses(nombre, preguntaActual);
            }
            catch (JsonException)
            {
                return (Json(new { error = "Los argumentos no son un JSON válido.", queHacer = "Volvé a llamar a la herramienta con los argumentos bien armados." }), false);
            }

            var clave = nombre + "|" + argumentos;
            if (consultasHechas.TryGetValue(clave, out var previo))
                return (previo, true);

            string resultado;
            try
            {
                var (resueltos, errorPersona) = ResolverPersonaEnArgumentos(nombre, argumentos);
                resultado = errorPersona ?? EjecutarHerramienta(nombre, resueltos);
            }
            catch (Exception ex)
            {
                Console.WriteLine($"[asistente] herramienta {nombre} falló al preparar los argumentos: {ex}");
                resultado = Json(new { error = "No se pudo consultar ese dato.", queHacer = "Probá otra herramienta relacionada; no inventes el dato." });
            }

            if (resultado.Length > MaxCaracteresResultado)
                resultado = Json(new
                {
                    aviso = "Resultado recortado por largo: NO está completo. Acotá el período o el filtro si necesitás el resto, y aclaralo en la respuesta.",
                    parcial = resultado[..MaxCaracteresResultado]
                });
            if (!HerramientasQueEscriben.Contains(nombre))
                consultasHechas[clave] = resultado;
            return (resultado, false);
        }

        /// <summary>Deja siempre un objeto JSON sin claves repetidas (gana la última). "null", "[]" o texto suelto → {}.</summary>
        private static string NormalizarArgumentos(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
                return "{}";
            using var doc = JsonDocument.Parse(json);
            if (doc.RootElement.ValueKind != JsonValueKind.Object)
                return "{}";
            var campos = new Dictionary<string, JsonElement>();
            foreach (var p in doc.RootElement.EnumerateObject())
                if (p.Value.ValueKind != JsonValueKind.Null)
                    campos[p.Name] = p.Value;
            return JsonSerializer.Serialize(campos);
        }

        // ---------- Decir que hizo algo que no hizo ----------

        /// <summary>Escritura que SÍ se hizo en esta pregunta: si después se cae el modelo, hay que contarlo igual.</summary>
        private string? escrituraHecha;

        // Con tilde a propósito: "¿Confirmás que genere...?" no es una afirmación.
        private const string NoNegado = @"(?<!\bno (?:las |los |la |lo |le |les |se )?)";
        private static readonly Regex RegexDiceQueGenero = new(
            NoNegado + @"\b(generé|creé|asigné|he (generado|creado|asignado))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        private static readonly Regex RegexDiceQueAviso = new(
            NoNegado + @"\b(envié|mandé|avisé|notifiqué|he (enviado|mandado|avisado|notificado))\b", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);
        private static readonly Regex RegexDiceQueModifico = new(
            NoNegado + @"\b(eliminé|borré|modifiqué|actualicé|registré|agregué|cargué|cambié|di de (alta|baja)|he (eliminado|borrado|modificado|actualizado|registrado|agregado|cargado|cambiado|dado de (alta|baja)))\b",
            RegexOptions.IgnoreCase | RegexOptions.CultureInvariant | RegexOptions.Compiled);

        public const string AvisoNoGenero = "Aclaración: en esta respuesta no se generó ninguna asignación.";
        public const string AvisoNoEnvio = "Aclaración: en esta respuesta no se envió ningún aviso.";

        private string DesmentirAccionesNoHechas(string texto)
        {
            if (!asignacionesGeneradasEnEstaPregunta && RegexDiceQueGenero.IsMatch(texto))
                texto = AvisoNoGenero + "\n\n" + texto;
            if (!pushEnviadoEnEstaPregunta && RegexDiceQueAviso.IsMatch(texto))
                texto = AvisoNoEnvio + "\n\n" + texto;
            if (RegexDiceQueModifico.IsMatch(texto) && !texto.Contains(AvisoSoloConsulta))
                texto = AvisoSoloConsulta + "\n\n" + texto;
            return texto;
        }

        // ---------- Períodos ----------

        /// <summary>Los reportes aceptan hasta 731 días (RangoFechasArgentinaEnUtc): "todo" con más daba error en vez del dato.</summary>
        public const int MaxDiasRango = 730;

        private const string PeriodosValidos =
            "hoy, ayer, anteayer, esta_semana, semana_pasada, este_mes, mes_pasado, ultimos_N_dias, ultimos_N_meses, quincena, trimestre, semestre, este_anio, anio_pasado, todo, un mes (2026-10 u octubre) o un año (2026)";

        private static readonly string[] Meses =
            { "enero", "febrero", "marzo", "abril", "mayo", "junio", "julio", "agosto", "septiembre", "octubre", "noviembre", "diciembre" };

        private static readonly Regex RegexUltimosN = new(@"^(?:los_|las_)?ultim[oa]s?_(\d{1,4})(?:_(dias?|semanas?|mes(?:es)?|anos?|anios?))?$", RegexOptions.Compiled);
        private static readonly Regex RegexMesConAnio = new(@"^(?:mes_(?:de_)?)?([a-z]+)(?:_(?:de_|del_)?(\d{4}))?$", RegexOptions.Compiled);

        /// <summary>Períodos menos comunes. <paramref name="t"/> llega en minúsculas, sin tildes y con _ por espacio.</summary>
        public static bool TryPeriodoExtendido(string t, DateTime hoy, out (DateTime Inicio, DateTime Fin) rango)
        {
            rango = default;
            hoy = hoy.Date;
            t = t.Replace('ñ', 'n');
            // "todo_el_anio" no se entendía, el modelo probaba con "todo" y sumaba también el año pasado.
            t = Regex.Replace(t, @"^tod[oa]_(?=(el|la|este|esta)_(ano|anio|mes|semana)$|20\d\d$)", "");
            t = Regex.Replace(t, "^(la|el|en|este|esta)_", "");
            switch (t)
            {
                case "ano":
                case "anio":
                    rango = (new DateTime(hoy.Year, 1, 1), hoy);
                    return true;
                case "mes":
                    rango = (new DateTime(hoy.Year, hoy.Month, 1), hoy);
                    return true;
                case "semana":
                    rango = (InicioSemanaLunes(hoy), hoy);
                    return true;
                case "ultima_semana":
                    rango = (hoy.AddDays(-6), hoy);
                    return true;
                case "ultimo_mes":
                    rango = (hoy.AddDays(-29), hoy);
                    return true;
                case "anteayer":
                case "antes_de_ayer":
                    rango = (hoy.AddDays(-2), hoy.AddDays(-2));
                    return true;
                case "quincena":
                case "ultima_quincena":
                    rango = (hoy.AddDays(-14), hoy);
                    return true;
                case "trimestre":
                    rango = (new DateTime(hoy.Year, (hoy.Month - 1) / 3 * 3 + 1, 1), hoy);
                    return true;
                case "ultimo_trimestre":
                    rango = (hoy.AddMonths(-3).AddDays(1), hoy);
                    return true;
                case "semestre":
                    rango = (new DateTime(hoy.Year, hoy.Month <= 6 ? 1 : 7, 1), hoy);
                    return true;
                case "ultimo_semestre":
                    rango = (hoy.AddMonths(-6).AddDays(1), hoy);
                    return true;
                case "todo":
                case "siempre":
                case "historico":
                case "desde_siempre":
                case "todo_el_tiempo":
                    rango = (hoy.AddDays(-MaxDiasRango), hoy);
                    return true;
            }

            if (t.Length == 4 && int.TryParse(t, NumberStyles.None, CultureInfo.InvariantCulture, out var soloAnio) && soloAnio is > 2000 and < 2100)
            {
                var finAnio = new DateTime(soloAnio, 12, 31);
                rango = (new DateTime(soloAnio, 1, 1), soloAnio == hoy.Year ? hoy : finAnio);
                return true;
            }

            var n = RegexUltimosN.Match(t);
            if (n.Success)
            {
                var cantidad = Math.Max(1, int.Parse(n.Groups[1].Value, CultureInfo.InvariantCulture));
                var unidad = n.Groups[2].Value;
                var inicio = unidad.StartsWith("semana") ? hoy.AddDays(-7 * Math.Min(cantidad, 520) + 1)
                    : unidad.StartsWith("mes") ? hoy.AddMonths(-Math.Min(cantidad, 120)).AddDays(1)
                    : unidad.StartsWith("an") ? hoy.AddYears(-Math.Min(cantidad, 10)).AddDays(1)
                    : hoy.AddDays(-Math.Min(cantidad, 3650) + 1);
                rango = (inicio < hoy.AddDays(-MaxDiasRango) ? hoy.AddDays(-MaxDiasRango) : inicio, hoy);
                return true;
            }

            var m = RegexMesConAnio.Match(t);
            var numeroMes = m.Success ? Array.IndexOf(Meses, m.Groups[1].Value == "setiembre" ? "septiembre" : m.Groups[1].Value) + 1 : 0;
            if (numeroMes > 0)
            {
                // Sin año es el más reciente: "octubre" dicho en marzo es el del año pasado.
                var anio = m.Groups[2].Success ? int.Parse(m.Groups[2].Value, CultureInfo.InvariantCulture)
                    : numeroMes > hoy.Month ? hoy.Year - 1 : hoy.Year;
                if (anio is < 2000 or > 2100) return false;
                var inicio = new DateTime(anio, numeroMes, 1);
                var fin = inicio.AddMonths(1).AddDays(-1);
                rango = (inicio, inicio <= hoy && fin > hoy ? hoy : fin);
                return true;
            }
            return false;
        }

        // ---------- Personas nombradas (respuesta sin modelo) ----------

        private static readonly HashSet<string> PalabrasQueNoSonNombre = new(Meses) { "setiembre", "ninguna", "ninguno", "nombre" };

        /// <summary>Sin modelo, "¿cómo está Luca?" contestaba con el resumen del día: al menos se muestra quién es.</summary>
        private string? BloquePersonas(string t)
        {
            var palabras = t.Split(' ', StringSplitOptions.RemoveEmptyEntries)
                .Where(p => p.Length >= 3 && !PalabrasVacias.Contains(p) && !PalabrasQueNoSonNombre.Contains(p))
                .ToHashSet();
            if (palabras.Count == 0)
                return null;

            int Puntaje(string? nombre, string? apellido) =>
                SinAcentos($"{nombre} {apellido}").Split(' ', StringSplitOptions.RemoveEmptyEntries).Count(palabras.Contains);

            var encontradas = new List<(int Puntos, string Linea)>();
            foreach (var b in negBebes.listarBebes() ?? new List<Datos.BEBE>())
                encontradas.Add((Puntaje(b.nombre, b.apellido), $"- [{$"{b.nombre} {b.apellido}".Trim()}](bebe:{b.ID}) — bebé{(b.Sala?.Nombre is { Length: > 0 } sala ? $", {sala}" : "")}"));
            foreach (var v in negVoluntaria.listarVoluntarias() ?? new List<Datos.VOLUNTARIA>())
                encontradas.Add((Puntaje(v.Nombre, v.Apellido), $"- [{$"{v.Nombre} {v.Apellido}".Trim()}](voluntaria:{v.IdVoluntaria}) — voluntaria"));
            foreach (var m in negMadres.listarMadres() ?? new List<Datos.MADRE>())
                encontradas.Add((Puntaje(m.Nombre, m.Apellido), $"- [{$"{m.Nombre} {m.Apellido}".Trim()}](madre:{m.IdMadre}) — mamá"));

            var mejor = encontradas.Count == 0 ? 0 : encontradas.Max(e => e.Puntos);
            if (mejor == 0)
                return null;
            return "Encontré a estas personas (tocá el nombre para ver la ficha):\n"
                + string.Join("\n", encontradas.Where(e => e.Puntos == mejor).Take(8).Select(e => e.Linea));
        }
    }
}

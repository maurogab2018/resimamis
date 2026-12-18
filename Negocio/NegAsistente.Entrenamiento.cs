using System.Net.Http.Headers;
using System.Text;
using System.Text.Json;
using Microsoft.EntityFrameworkCore;
using ResimamisBackend.Datos;
using ResimamisBackend.Entidades;

namespace ResimamisBackend.Negocio
{
    /// <summary>
    /// Entrenamiento (fine-tuning) del asistente con las respuestas que las coordinadoras calificaron 👍.
    /// Arma un JSONL con esas preguntas y respuestas, lo sube a OpenAI y lanza un trabajo de
    /// fine-tuning sobre gpt-4o-mini. Cuando termina, el modelo entrenado reemplaza al base.
    ///
    /// Viene APAGADO: cada entrenamiento se cobra aparte en OpenAI. Se prende con el parámetro
    /// "Asistente.Entrenamiento.Habilitado" = 1 en la tabla PARAMETRO. Apagado, no se lanza nada
    /// y el chat sigue usando el modelo base aunque haya un modelo entrenado guardado.
    /// </summary>
    public partial class NegAsistente
    {
        public const string ClaveEntrenamientoHabilitado = "Asistente.Entrenamiento.Habilitado";
        public const string ClaveEntrenamientoTrabajo = "Asistente.Entrenamiento.Trabajo";
        public const string ClaveModeloEntrenado = "Asistente.ModeloEntrenado";

        /// <summary>OpenAI pide al menos 10 ejemplos para entrenar.</summary>
        public const int MinimoEjemplosEntrenamiento = 10;

        /// <summary>Snapshot de gpt-4o-mini que admite fine-tuning.</summary>
        private const string ModeloBaseEntrenamiento = "gpt-4o-mini-2024-07-18";

        private static readonly JsonSerializerOptions JsonEntrenamiento = new()
        {
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        };

        private bool EntrenamientoHabilitado() => ParametroEntero(ClaveEntrenamientoHabilitado, 0) == 1;

        private string? ParametroTexto(string clave)
        {
            try
            {
                var valor = db.PARAMETRO.AsNoTracking().Where(p => p.clave == clave).Select(p => p.valor).FirstOrDefault();
                return string.IsNullOrWhiteSpace(valor) ? null : valor.Trim();
            }
            catch
            {
                return null;
            }
        }

        private void GuardarParametro(string clave, string valor, string descripcion)
        {
            var parametro = db.PARAMETRO.FirstOrDefault(p => p.clave == clave);
            if (parametro == null)
                db.PARAMETRO.Add(new PARAMETRO { clave = clave, valor = valor, descripcion = descripcion });
            else
                parametro.valor = valor;
            db.SaveChanges();
        }

        /// <summary>Modelo a usar en el chat: el entrenado si el entrenamiento está prendido y ya terminó.</summary>
        private string ModeloParaChat(string modeloBase) =>
            EntrenamientoHabilitado() && ParametroTexto(ClaveModeloEntrenado) is { } entrenado
                ? entrenado
                : modeloBase;

        /// <summary>Respuestas 👍 que terminaron bien: son los ejemplos de entrenamiento.</summary>
        private IQueryable<ASISTENTEREGISTRO> EjemplosEntrenamiento() =>
            db.ASISTENTEREGISTRO.AsNoTracking()
                .Where(r => r.calificacion == 1 && r.resultado == "ok" && r.respuesta != "");

        public AsistenteEntrenamientoEstado ObtenerEstadoEntrenamiento(int dniSolicitante)
        {
            negUsuarios.ValidarCoordinadora(dniSolicitante);
            return new AsistenteEntrenamientoEstado
            {
                Habilitado = EntrenamientoHabilitado(),
                EjemplosDisponibles = EjemplosEntrenamiento().Count(),
                MinimoEjemplos = MinimoEjemplosEntrenamiento,
                ModeloBase = ModeloBaseEntrenamiento,
                ModeloEntrenado = ParametroTexto(ClaveModeloEntrenado),
                TrabajoId = ParametroTexto(ClaveEntrenamientoTrabajo),
            };
        }

        /// <summary>
        /// Una línea JSONL por ejemplo, en el formato de chat que pide OpenAI: el mismo prompt de
        /// sistema que usa el chat, la pregunta de la coordinadora y la respuesta que calificó 👍.
        /// </summary>
        public string ArmarArchivoEntrenamiento()
        {
            var prompt = PromptSistema();
            var ejemplos = EjemplosEntrenamiento()
                .OrderByDescending(r => r.fecha)
                .Select(r => new { r.pregunta, r.respuesta })
                .ToList();

            var jsonl = new StringBuilder();
            foreach (var e in ejemplos)
            {
                var linea = new
                {
                    messages = new object[]
                    {
                        new { role = "system", content = prompt },
                        new { role = "user", content = e.pregunta },
                        new { role = "assistant", content = e.respuesta },
                    }
                };
                jsonl.AppendLine(JsonSerializer.Serialize(linea, JsonEntrenamiento));
            }
            return jsonl.ToString();
        }

        public async Task<AsistenteEntrenamientoEstado> IniciarEntrenamiento(int dniSolicitante, CancellationToken cancellationToken = default)
        {
            negUsuarios.ValidarCoordinadora(dniSolicitante);
            if (!EntrenamientoHabilitado())
                throw new ApplicationException(
                    $"El entrenamiento del asistente está deshabilitado por costo. Para usarlo, poné {ClaveEntrenamientoHabilitado} = 1 en PARAMETRO.");

            var (_, _, apiKey) = LeerConfig();
            if (apiKey == null)
                throw new ApplicationException("Falta la clave de OpenAI para entrenar el asistente.");

            var cantidad = EjemplosEntrenamiento().Count();
            if (cantidad < MinimoEjemplosEntrenamiento)
                throw new ApplicationException(
                    $"Hay {cantidad} respuestas calificadas 👍 y se necesitan al menos {MinimoEjemplosEntrenamiento} para entrenar.");

            var client = httpClientFactory.CreateClient("OpenAI");

            // 1) Subir el archivo de ejemplos.
            using var archivo = new MultipartFormDataContent
            {
                { new StringContent("fine-tune"), "purpose" },
                { new ByteArrayContent(Encoding.UTF8.GetBytes(ArmarArchivoEntrenamiento())), "file", "resimamis-entrenamiento.jsonl" },
            };
            var subida = await EnviarOpenAi(client, apiKey, HttpMethod.Post, "files", archivo, cancellationToken);
            var idArchivo = subida.GetProperty("id").GetString();

            // 2) Lanzar el trabajo de fine-tuning.
            var cuerpo = new StringContent(
                JsonSerializer.Serialize(new { model = ModeloBaseEntrenamiento, training_file = idArchivo, suffix = "resimamis" }),
                Encoding.UTF8,
                "application/json");
            var trabajo = await EnviarOpenAi(client, apiKey, HttpMethod.Post, "fine_tuning/jobs", cuerpo, cancellationToken);
            var idTrabajo = trabajo.GetProperty("id").GetString() ?? "";

            GuardarParametro(ClaveEntrenamientoTrabajo, idTrabajo, "Último trabajo de fine-tuning del asistente en OpenAI.");
            var estado = ObtenerEstadoEntrenamiento(dniSolicitante);
            estado.EstadoTrabajo = trabajo.GetProperty("status").GetString();
            return estado;
        }

        /// <summary>Consulta el último trabajo en OpenAI y, si terminó bien, guarda el modelo entrenado.</summary>
        public async Task<AsistenteEntrenamientoEstado> ActualizarEntrenamiento(int dniSolicitante, CancellationToken cancellationToken = default)
        {
            var estado = ObtenerEstadoEntrenamiento(dniSolicitante);
            var (_, _, apiKey) = LeerConfig();
            if (estado.TrabajoId == null || apiKey == null)
                return estado;

            var client = httpClientFactory.CreateClient("OpenAI");
            var trabajo = await EnviarOpenAi(client, apiKey, HttpMethod.Get, $"fine_tuning/jobs/{estado.TrabajoId}", null, cancellationToken);
            estado.EstadoTrabajo = trabajo.GetProperty("status").GetString();

            if (estado.EstadoTrabajo == "succeeded"
                && trabajo.TryGetProperty("fine_tuned_model", out var modelo)
                && modelo.GetString() is { Length: > 0 } nombreModelo)
            {
                GuardarParametro(ClaveModeloEntrenado, nombreModelo, "Modelo del asistente entrenado con las respuestas 👍.");
                estado.ModeloEntrenado = nombreModelo;
            }
            return estado;
        }

        private static async Task<JsonElement> EnviarOpenAi(
            HttpClient client,
            string apiKey,
            HttpMethod metodo,
            string ruta,
            HttpContent? contenido,
            CancellationToken cancellationToken)
        {
            using var pedido = new HttpRequestMessage(metodo, ruta) { Content = contenido };
            pedido.Headers.Authorization = new AuthenticationHeaderValue("Bearer", apiKey);
            using var respuesta = await client.SendAsync(pedido, cancellationToken);
            var cuerpo = await respuesta.Content.ReadAsStringAsync(cancellationToken);
            if (!respuesta.IsSuccessStatusCode)
                throw new ApplicationException($"OpenAI rechazó el entrenamiento ({(int)respuesta.StatusCode}): {cuerpo}");
            return JsonDocument.Parse(cuerpo).RootElement.Clone();
        }
    }
}

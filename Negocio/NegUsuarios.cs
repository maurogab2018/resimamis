using Microsoft.EntityFrameworkCore;
using Microsoft.IdentityModel.Tokens;
using ResimamisBackend.Datos;
using ResimamisBackend.Datos.Interfaces;
using ResimamisBackend.Entidades;
using ResimamisBackend.Negocio.Interfaces;
using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Text;

namespace ResimamisBackend.Negocio
{
    public class NegUsuarios : INegUsuarios
    {
        private readonly ApplicationDbContext db;
        private readonly IEstadoRepositorio estadoRepositorio;
        private readonly IUsuarioRepositorio usuarioRepositorio;
        private readonly IVoluntariaRepositorio voluntariaRepositorio;
        private readonly INegEnvioMail negEnvioMail;
        private readonly INegRegistroActividad registroActividad;

        public NegUsuarios(
            ApplicationDbContext db,
            IEstadoRepositorio estadoRepositorio,
            IUsuarioRepositorio usuarioRepositorio,
            IVoluntariaRepositorio voluntariaRepositorio,
            INegEnvioMail negEnvioMail,
            INegRegistroActividad registroActividad)
        {
            this.db = db;
            this.estadoRepositorio = estadoRepositorio;
            this.usuarioRepositorio = usuarioRepositorio;
            this.voluntariaRepositorio = voluntariaRepositorio;
            this.negEnvioMail = negEnvioMail;
            this.registroActividad = registroActividad;
        }

        // AUTH ref:L — sesión JWT: el DNI del token debe ser un USUARIO operativo (no inventado ni dado de baja).
        public bool EsSesionOperativaPorDni(int dni)
        {
            if (dni <= 0)
                return false;
            var usuario = usuarioRepositorio.ObtenerPorDni(dni, asNoTracking: true);
            return usuario != null && UsuarioRepositorio.EsUsuarioOperativo(usuario)
                && !VoluntariaDadaDeBaja(usuario.IdVoluntaria);
        }

        /// <summary>La baja de la voluntaria no toca su USUARIO: sin esto seguía entrando al sistema.</summary>
        private bool VoluntariaDadaDeBaja(int idVoluntaria) =>
            db.VOLUNTARIA.AsNoTracking().Any(v => v.IdVoluntaria == idVoluntaria
                && v.Estado != null && v.Estado.nombre == "Eliminado");

        public int? IdVoluntariaPorDni(int dni) =>
            dni <= 0 ? null : usuarioRepositorio.ObtenerPorDni(dni, asNoTracking: true)?.IdVoluntaria;

        public bool EsCoordinadoraPorDni(int dni)
        {
            var usuario = usuarioRepositorio.ObtenerPorDni(dni);
            if (usuario == null || !UsuarioRepositorio.EsUsuarioOperativo(usuario))
                return false;

            var voluntaria = db.VOLUNTARIA
                .AsNoTracking()
                .Include(v => v.RolInfo)
                .FirstOrDefault(v => v.IdVoluntaria == usuario.IdVoluntaria);

            if (voluntaria == null)
                return false;

            return RolesVoluntaria.EsCoordinadora(voluntaria.IdRol, voluntaria.RolInfo?.Nombre);
        }

        private void RequiereCoordinadora(int dniSolicitante)
        {
            if (!EsCoordinadoraPorDni(dniSolicitante))
                throw new ForbiddenException("No tiene permisos para esta operación.");
        }

        public void ValidarCoordinadora(int dniSolicitante) => RequiereCoordinadora(dniSolicitante);

        private static void ValidarContrasenaNueva(string? contrasena)
        {
            if (string.IsNullOrWhiteSpace(contrasena) || contrasena.Length < 8 || contrasena.Length > 15)
                throw new ApplicationException("La contraseña debe tener entre 8 y 15 caracteres.");
        }

        // AUTH ref:M — NegUsuarios.Loguear: verificación BCrypt + emisión JWT; cambiar orden puede romper seguridad o UX.
        public RespuestaLogin Loguear(RequestLogin usuario)
        {
            if (usuario == null)
            {
                throw new ApplicationException("El usuario ingresado a registrar es nulo");
            }
            // BCrypt.Verify con null tira excepción (500).
            if (string.IsNullOrEmpty(usuario.Contrasena))
                throw new ApplicationException("Contraseña o usuario incorrecto");

            var usuarioLoguear = usuarioRepositorio.ObtenerPorDni(usuario.Dni);
            if (usuarioLoguear == null)
            {
                throw new ApplicationException("Contraseña o usuario incorrecto");
            }

            if (!UsuarioRepositorio.EsUsuarioOperativo(usuarioLoguear) || VoluntariaDadaDeBaja(usuarioLoguear.IdVoluntaria))
                throw new ApplicationException("Usuario no disponible.");

            var contrasenaEncriptada = usuarioLoguear.Contrasena;
            bool contrasenaValida = BCrypt.Net.BCrypt.Verify(usuario.Contrasena, contrasenaEncriptada);

            if (!contrasenaValida)
            {
                throw new ApplicationException("Contraseña o usuario incorrecto");
            }
            var tokenDevolver = GenerateJwtToken(usuario);
            var voluntariaUsuario = db.VOLUNTARIA.Include(v => v.RolInfo).Single(v => v.IdVoluntaria == usuarioLoguear.IdVoluntaria);
            return new RespuestaLogin()
            {
                Token = tokenDevolver,
                Resultado = "Exito",
                Voluntaria = voluntariaUsuario
            };
        }

        // En fila: dos altas a la vez creaban varios usuarios para la misma voluntaria.
        public AltaUsuarioRespuesta RegistrarUsuario(int dniSolicitante, USUARIO usuario)
        {
            // La clave en texto se toma antes de que se guarde hasheada.
            var claveInicial = usuario?.Contrasena;
            var ok = BloqueosDb.Ejecutar(db, BloqueosDb.Altas, () => RegistrarUsuarioSinBloqueo(dniSolicitante, usuario!));
            var respuesta = new AltaUsuarioRespuesta { Creado = ok };
            if (ok)
            {
                EnviarMailBienvenida(usuario!.IdVoluntaria, usuario.Dni, claveInicial, respuesta);
                registroActividad.RegistrarMail(TiposRegistroActividad.Voluntaria, usuario.IdVoluntaria,
                    respuesta.MailDestino ?? "", AsuntoBienvenida, respuesta.MailEnviado, respuesta.MotivoMail);
            }
            return respuesta;
        }

        private const string AsuntoBienvenida = "Tu acceso a Voluntarias Abrazadoras";

        /// <summary>
        /// Le manda a la voluntaria su DNI de acceso y la clave inicial. Va fuera del bloqueo y nunca
        /// hace fallar el alta: sin correo configurado o si el envío falla, el usuario queda creado igual.
        /// </summary>
        private void EnviarMailBienvenida(int idVoluntaria, int dni, string? clave, AltaUsuarioRespuesta respuesta)
        {
            try
            {
                var voluntaria = db.VOLUNTARIA.AsNoTracking().FirstOrDefault(v => v.IdVoluntaria == idVoluntaria);
                respuesta.MailDestino = string.IsNullOrWhiteSpace(voluntaria?.Mail) ? null : voluntaria!.Mail;
                if (voluntaria == null || respuesta.MailDestino == null)
                {
                    respuesta.MotivoMail = "La voluntaria no tiene mail cargado.";
                    return;
                }
                if (!negEnvioMail.EstaConfigurado())
                {
                    respuesta.MotivoMail = "El envío de mails no está configurado en el servidor.";
                    return;
                }
                if (string.IsNullOrWhiteSpace(clave))
                {
                    respuesta.MotivoMail = "No se indicó una clave para mandarle.";
                    return;
                }

                var urlFront = Environment.GetEnvironmentVariable("FRONT_URL") ?? "https://resimamis-tesis.vercel.app";
                string H(string? s) => System.Net.WebUtility.HtmlEncode(s ?? "");
                var cuerpo = $@"
<div style=""font-family:Arial,sans-serif;color:#152C70;max-width:480px"">
  <h2 style=""color:#7F00FF"">¡Hola {H(voluntaria.Nombre)}!</h2>
  <p>Ya tenés acceso a <b>Voluntarias Abrazadoras</b>.</p>
  <p>DNI: <b>{dni}</b><br/>Clave: <b>{H(clave)}</b></p>
  <p><a href=""{H(urlFront)}/login"" style=""color:#7F00FF"">Entrar a la app</a></p>
  <p style=""font-size:13px"">Por seguridad, cambiá la clave apenas entres, desde <b>Mi perfil → Cambiar contraseña</b>.</p>
</div>";

                var resultado = negEnvioMail.EnviarMail(respuesta.MailDestino, AsuntoBienvenida, cuerpo);
                respuesta.MailEnviado = resultado == "Correo enviado correctamente.";
                if (!respuesta.MailEnviado)
                    respuesta.MotivoMail = "El servidor de mails no aceptó el envío.";
                Console.WriteLine($"[mail bienvenida] voluntaria {idVoluntaria}: {resultado}");
            }
            catch (Exception ex)
            {
                respuesta.MotivoMail = "No se pudo enviar el mail.";
                Console.WriteLine($"[mail bienvenida] voluntaria {idVoluntaria}: error {ex.Message}");
            }
        }

        private bool RegistrarUsuarioSinBloqueo(int dniSolicitante, USUARIO usuario)
        {
            RequiereCoordinadora(dniSolicitante);
            return RegistrarUsuarioInterno(usuario);
        }

        private bool RegistrarUsuarioInterno(USUARIO usuario)
        {
            if (usuario == null)
                throw new ApplicationException("El usuario ingresado a registrar es nulo");

            ValidarContrasenaNueva(usuario.Contrasena);

            if (!ValidacionTextoPersona.EsDniValido(usuario.Dni))
                throw new ApplicationException("Dni tiene que tener entre 7 y 8 dígitos.");

            if (usuario.IdVoluntaria <= 0)
                throw new ApplicationException("Debe asociar el usuario a una voluntaria.");

            if (!db.VOLUNTARIA.AsNoTracking().Any(v => v.IdVoluntaria == usuario.IdVoluntaria))
                throw new ApplicationException("Voluntaria inexistente con ese IdVoluntaria.");

            if (usuarioRepositorio.VoluntariaTieneUsuarioActivo(usuario.IdVoluntaria))
                throw new ConflictException("La voluntaria ya tiene un usuario asociado.");

            RetirarAccesosDeVoluntariasDadasDeBaja(usuario.Dni);
            if (usuarioRepositorio.ExisteUsuarioOperativoConDni(usuario.Dni))
                throw new ConflictException("Usuario con ese Dni ya creado");

            if (usuario.IdRol.HasValue)
            {
                if (!RolesVoluntaria.EsRolPermitido(usuario.IdRol))
                    throw new ApplicationException("Rol inválido.");
                // Se guarda en la misma operación que el usuario.
                var voluntaria = db.VOLUNTARIA.First(v => v.IdVoluntaria == usuario.IdVoluntaria);
                voluntaria.IdRol = usuario.IdRol;
            }

            usuario.Contrasena = BCrypt.Net.BCrypt.HashPassword(usuario.Contrasena);
            if (usuario.FechaCreacion == default)
                usuario.FechaCreacion = DateTime.UtcNow;

            usuario.idEstado = estadoRepositorio.ObtenerIdEstadoPorNombreYAmbito("Creado", "Usuarios");

            db.USUARIO.Add(usuario);
            db.SaveChanges();
            return true;
        }

        /// <summary>
        /// Voluntaria dada de baja que vuelve y se carga de nuevo: su acceso viejo ya no sirve pero
        /// seguía ocupando el DNI y no se le podía crear otro.
        /// </summary>
        private void RetirarAccesosDeVoluntariasDadasDeBaja(int dni)
        {
            var ids = db.USUARIO.AsNoTracking()
                .Where(u => u.Dni == dni && db.VOLUNTARIA.Any(v => v.IdVoluntaria == u.IdVoluntaria
                    && v.Estado != null && v.Estado.nombre == "Eliminado"))
                .Select(u => u.IdUsuario)
                .ToList();
            foreach (var id in ids)
                usuarioRepositorio.EliminarLogico(id);
        }

        public List<UsuarioListado> ListarUsuarios(int dniSolicitante)
        {
            RequiereCoordinadora(dniSolicitante);
            return usuarioRepositorio.ListarUsuariosOperativos();
        }

        public List<VOLUNTARIA> ListarVoluntariasSinUsuario(int dniSolicitante)
        {
            RequiereCoordinadora(dniSolicitante);
            return voluntariaRepositorio.listarVoluntariasSinUsuario();
        }

        public object ConsultarUsuarioPorId(int idUsuario, int dniSolicitante)
        {
            var u = usuarioRepositorio.ObtenerPorId(idUsuario, asNoTracking: true);
            if (u == null)
                throw new NotFoundException("Usuario no existente con ese Id");
            if (UsuarioRepositorio.EsUsuarioEliminado(u))
                throw new ApplicationException("Usuario no disponible.");

            var esCoordinadora = EsCoordinadoraPorDni(dniSolicitante);
            var propio = u.Dni == dniSolicitante;
            if (!esCoordinadora && !propio)
                throw new ForbiddenException("No tiene permisos para consultar este usuario.");

            return new
            {
                u.IdUsuario,
                u.Dni,
                u.IdVoluntaria,
                u.FechaCreacion,
                u.idEstado
            };
        }

        // AUTH ref:M — CambiarContrasena: verificación BCrypt de contraseña actual antes de rehash.
        public bool CambiarContrasena(int dniSolicitante, RequestCambiarContrasena datos)
        {
            if (datos == null)
                throw new ApplicationException("Datos inválidos.");
            if (string.IsNullOrWhiteSpace(datos.ContrasenaActual))
                throw new ApplicationException("La contraseña actual es obligatoria.");

            ValidarContrasenaNueva(datos.ContrasenaNueva);

            var existente = usuarioRepositorio.ObtenerPorDni(dniSolicitante, asNoTracking: false);
            if (existente == null)
                throw new ApplicationException("Usuario no existente.");
            if (UsuarioRepositorio.EsUsuarioEliminado(existente))
                throw new ApplicationException("Usuario no disponible.");

            if (!BCrypt.Net.BCrypt.Verify(datos.ContrasenaActual, existente.Contrasena))
                throw new ApplicationException("La contraseña actual es incorrecta.");

            existente.Contrasena = BCrypt.Net.BCrypt.HashPassword(datos.ContrasenaNueva);
            usuarioRepositorio.GuardarCambios();
            return true;
        }

        public bool ModificarUsuario(int dniSolicitante, int idUsuario, USUARIO datos)
        {
            RequiereCoordinadora(dniSolicitante);

            if (datos == null)
                throw new ApplicationException("Datos inválidos.");

            var existente = usuarioRepositorio.ObtenerPorId(idUsuario, asNoTracking: false);
            if (existente == null)
                throw new NotFoundException("Usuario no existente con ese Id");
            if (UsuarioRepositorio.EsUsuarioEliminado(existente))
                throw new ApplicationException("No se puede modificar un usuario dado de baja.");

            if (!ValidacionTextoPersona.EsDniValido(datos.Dni))
                throw new ApplicationException("Dni tiene que tener entre 7 y 8 dígitos.");

            if (datos.Dni != existente.Dni && usuarioRepositorio.ExisteUsuarioOperativoConDni(datos.Dni, idUsuario))
                throw new ConflictException("Ya existe otro usuario con ese Dni.");

            if (datos.IdVoluntaria != existente.IdVoluntaria)
            {
                if (!db.VOLUNTARIA.AsNoTracking().Any(v => v.IdVoluntaria == datos.IdVoluntaria))
                    throw new ApplicationException("Voluntaria inexistente con ese IdVoluntaria.");
                if (usuarioRepositorio.VoluntariaTieneUsuarioActivo(datos.IdVoluntaria, idUsuario))
                    throw new ConflictException("La voluntaria ya tiene un usuario asociado.");
            }

            existente.Dni = datos.Dni;
            existente.IdVoluntaria = datos.IdVoluntaria;

            if (!string.IsNullOrWhiteSpace(datos.Contrasena))
            {
                ValidarContrasenaNueva(datos.Contrasena);
                existente.Contrasena = BCrypt.Net.BCrypt.HashPassword(datos.Contrasena);
            }

            if (datos.idEstado.HasValue)
            {
                var valido = db.ESTADO
                    .AsNoTracking()
                    .Include(e => e.ambito)
                    .Any(e =>
                        e.idEstado == datos.idEstado.Value
                        && e.ambito.nombre == "Usuarios"
                        && e.nombre != "Eliminado");
                if (!valido)
                    throw new ApplicationException("El estado no es válido para el ámbito Usuarios (no use Eliminado aquí).");
                existente.idEstado = datos.idEstado;
            }

            usuarioRepositorio.GuardarCambios();
            return true;
        }

        /// <summary>Cambia el rol (Voluntaria / Coordinadora) de la voluntaria dueña del usuario.</summary>
        public bool CambiarRol(int dniSolicitante, int idUsuario, int idRol)
        {
            RequiereCoordinadora(dniSolicitante);

            if (idRol is not (RolesVoluntaria.IdVoluntaria or RolesVoluntaria.IdCoordinadora))
                throw new ApplicationException("Rol inválido.");

            var usuario = usuarioRepositorio.ObtenerPorId(idUsuario, asNoTracking: true);
            if (usuario == null)
                throw new NotFoundException("Usuario no existente con ese Id");
            if (UsuarioRepositorio.EsUsuarioEliminado(usuario))
                throw new ApplicationException("No se puede modificar un usuario dado de baja.");

            // Evita que la coordinadora se deje a sí misma sin acceso a la gestión.
            if (usuario.Dni == dniSolicitante && idRol != RolesVoluntaria.IdCoordinadora)
                throw new ApplicationException("No podés quitarte a vos misma el rol de coordinadora.");

            var voluntaria = db.VOLUNTARIA.FirstOrDefault(v => v.IdVoluntaria == usuario.IdVoluntaria);
            if (voluntaria == null)
                throw new NotFoundException("Voluntaria inexistente.");

            voluntaria.IdRol = idRol;
            db.SaveChanges();
            return true;
        }

        public bool EliminarUsuario(int dniSolicitante, int idUsuario)
        {
            RequiereCoordinadora(dniSolicitante);
            return usuarioRepositorio.EliminarLogico(idUsuario);
        }

        // AUTH ref:H — GenerateJwtToken: firma JWT; no alterar clave ni claims sin revisión explícita.
        private string GenerateJwtToken(RequestLogin user)
        {
            var claims = new List<Claim>
            {
                new Claim(ClaimTypes.NameIdentifier, user.Dni.ToString()),
                new Claim(ClaimTypes.Name, user.Dni.ToString()),
            };

            var key = new SymmetricSecurityKey(Encoding.UTF8.GetBytes("b5c3a9d1e8f0d2c4b9e1f8a0d2c4b9e1f8a0d2c4b9e1f8a0d2c4b9e1f8a0d2c"));
            var credentials = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);

            var tokenDescriptor = new SecurityTokenDescriptor
            {
                Subject = new ClaimsIdentity(claims),
                Expires = DateTime.UtcNow.AddDays(30),
                SigningCredentials = credentials
            };

            var tokenHandler = new JwtSecurityTokenHandler();
            var token = tokenHandler.CreateToken(tokenDescriptor);

            return tokenHandler.WriteToken(token);
        }
    }
}

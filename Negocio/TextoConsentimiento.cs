using System.Security.Cryptography;
using System.Text;

namespace ResimamisBackend.Negocio
{
    /// <summary>
    /// Texto vigente del consentimiento. Si se cambia el texto hay que subir la versión: a todas
    /// las usuarias se les vuelve a pedir la firma, y las firmas viejas quedan con su versión y hash.
    /// Es una base: conviene que lo revise el área legal / de docencia de la institución.
    /// </summary>
    public static class TextoConsentimiento
    {
        public const string Version = "1";

        public const string Titulo = "Consentimiento informado y compromiso de confidencialidad";

        public const string Texto =
@"PROGRAMA VOLUNTARIAS ABRAZADORAS – SERVICIO DE NEONATOLOGÍA

Quien firma al pie (en adelante, «la voluntaria») declara haber leído, comprendido y aceptado las siguientes condiciones para participar del programa:

1. CARÁCTER VOLUNTARIO
La voluntaria participa en forma libre, gratuita y sin percibir remuneración alguna, en los términos de la Ley 25.855 de Voluntariado Social. Su participación no genera relación laboral ni de dependencia con la institución, y puede dejarla en cualquier momento comunicándolo a la coordinación.

2. FUNCIÓN EN EL SERVICIO
La tarea consiste en brindar contacto y contención (abrazo) a los recién nacidos internados que el equipo de salud habilite, como complemento y nunca en reemplazo del cuidado de su familia ni del personal. La voluntaria:
a) solo asistirá a los bebés que le sean asignados y estén habilitados por el equipo de salud en ese momento;
b) no alimentará, medicará ni realizará procedimiento alguno, ni modificará equipos, monitores o accesos;
c) seguirá en todo momento las indicaciones del personal de enfermería, médico y de la coordinación, y les avisará de inmediato ante cualquier cambio que observe en el bebé;
d) no brindará información clínica a las familias ni a terceros: toda consulta será derivada al equipo de salud;
e) respetará a las familias, su intimidad y sus decisiones, sin emitir juicios ni promover creencias personales.

3. CUIDADOS DE SALUD E HIGIENE
La voluntaria se compromete a:
a) contar con el esquema de vacunación y los controles que el servicio le requiera;
b) no concurrir si presenta fiebre, síntomas respiratorios, gastrointestinales, lesiones en la piel o contacto reciente con enfermedades transmisibles, avisando a la coordinación;
c) cumplir el lavado de manos y las normas de bioseguridad del servicio, con uñas cortas, sin anillos, pulseras ni reloj, y con la vestimenta indicada.

4. CONFIDENCIALIDAD
Toda información sobre los bebés, sus madres y familias, y sobre el funcionamiento del servicio, a la que acceda por su participación o por este sistema es confidencial, conforme a la Ley 26.529 de Derechos del Paciente y la Ley 25.326 de Protección de Datos Personales. La voluntaria no la divulgará por ningún medio, no tomará fotografías, videos ni audios dentro del servicio, y no publicará contenido sobre los pacientes en redes sociales. Este deber se mantiene aun después de finalizada su participación.

5. USO DEL SISTEMA
El usuario y la contraseña son personales e intransferibles. La voluntaria registrará con veracidad su asistencia y los abrazos realizados, y usará el sistema solo para las tareas del programa.

6. DATOS PERSONALES DE LA VOLUNTARIA
La voluntaria presta conformidad para que sus datos personales, de contacto y de disponibilidad sean tratados por la institución con la única finalidad de organizar el programa (asignaciones, avisos, registros de asistencia y estadísticas internas). Puede ejercer los derechos de acceso, rectificación y supresión previstos en la Ley 25.326 ante la coordinación del programa.

7. INCUMPLIMIENTO
El incumplimiento de estas condiciones podrá dar lugar a la suspensión o baja del programa, sin perjuicio de las responsabilidades que correspondan.

8. FIRMA
La voluntaria acepta que la firma que realiza en esta pantalla, junto con la fecha, la hora, la dirección IP y el dispositivo registrados por el sistema, constituye su firma electrónica en los términos de la Ley 25.506, y que expresa su conformidad con el presente.";

        public static string Hash { get; } =
            Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(Texto))).ToLowerInvariant();
    }
}

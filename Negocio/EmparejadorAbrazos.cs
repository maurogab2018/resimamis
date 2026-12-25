namespace ResimamisBackend.Negocio
{
    /// <summary>Bebé a repartir. <c>DiasInternacion</c> null = no tiene cargada la fecha de ingreso.</summary>
    public sealed record BebeAEmparejar(int Id, string Nombre, int? DiasInternacion);

    /// <summary>
    /// Voluntaria que puede abrazar. <c>Experiencia</c> son abrazos que empezó y terminó ella
    /// (sin cierres automáticos); <c>Ocupada</c>, que ya tiene un abrazo pendiente o en curso.
    /// </summary>
    public sealed record VoluntariaAEmparejar(
        int Id, string Apellido, string Nombre, int AbrazosHoy, int AbrazosMes, int Experiencia, bool Ocupada);

    public sealed record ParAbrazo(int IdBebe, int IdVoluntaria, string Motivo);

    /// <summary>
    /// Reparte los bebés entre las voluntarias presentes. Es determinístico: con los mismos datos
    /// da siempre el mismo resultado, sin importar el orden en que lleguen.
    /// 1. Lugares: un abrazo para cada voluntaria libre, empezando por las que menos abrazos tienen
    ///    hoy y en el mes. Si sobran bebés, siguen las de menos carga, incluidas las ocupadas.
    /// 2. Emparejamiento: los bebés van del ingreso más reciente al más antiguo. Primero se cubren
    ///    los lugares que se atienden antes y, entre esos, la de más experiencia va con el más nuevo.
    /// </summary>
    public static class EmparejadorAbrazos
    {
        private sealed class Carga(VoluntariaAEmparejar voluntaria)
        {
            public readonly VoluntariaAEmparejar Voluntaria = voluntaria;
            public int Hoy = voluntaria.AbrazosHoy;
            public int Mes = voluntaria.AbrazosMes;
            /// <summary>Cuántos abrazos tiene por delante del próximo que reciba.</summary>
            public int EnEspera = voluntaria.Ocupada ? 1 : 0;
        }

        private readonly record struct Lugar(VoluntariaAEmparejar Voluntaria, int Turno);

        public static List<ParAbrazo> Emparejar(
            IReadOnlyCollection<BebeAEmparejar> bebes,
            IReadOnlyCollection<VoluntariaAEmparejar> voluntarias)
        {
            if (bebes.Count == 0 || voluntarias.Count == 0)
                return new List<ParAbrazo>();

            var lugares = ElegirLugares(voluntarias, bebes.Count);
            lugares.Sort((a, b) =>
            {
                var c = a.Turno.CompareTo(b.Turno);
                if (c != 0) return c;
                c = b.Voluntaria.Experiencia.CompareTo(a.Voluntaria.Experiencia);
                return c != 0 ? c : CompararNombre(a.Voluntaria, b.Voluntaria);
            });

            // Sin fecha de ingreso van al final: no se puede afirmar que sean recién ingresados.
            var ordenados = bebes
                .OrderBy(b => b.DiasInternacion ?? int.MaxValue)
                .ThenBy(b => b.Nombre, StringComparer.OrdinalIgnoreCase)
                .ThenBy(b => b.Id)
                .ToList();

            var pares = new List<ParAbrazo>(ordenados.Count);
            for (var i = 0; i < ordenados.Count; i++)
            {
                var voluntaria = lugares[i].Voluntaria;
                pares.Add(new ParAbrazo(ordenados[i].Id, voluntaria.Id,
                    Motivo(voluntaria.Experiencia, ordenados[i].DiasInternacion)));
            }
            return pares;
        }

        private static List<Lugar> ElegirLugares(IReadOnlyCollection<VoluntariaAEmparejar> voluntarias, int cantidad)
        {
            var lugares = new List<Lugar>(cantidad);
            var cargas = voluntarias.Select(v => new Carga(v)).ToList();

            foreach (var carga in cargas.Where(c => !c.Voluntaria.Ocupada).Order(PorCarga).Take(cantidad).ToList())
                Ocupar(carga);

            if (lugares.Count == cantidad)
                return lugares;

            // Cola de prioridad: cada bebé extra cuesta log(voluntarias), no recorrerlas a todas.
            var cola = new PriorityQueue<Carga, Carga>(cargas.Count, PorCarga);
            foreach (var carga in cargas)
                cola.Enqueue(carga, carga);
            while (lugares.Count < cantidad)
            {
                var carga = cola.Dequeue();
                Ocupar(carga);
                cola.Enqueue(carga, carga);
            }
            return lugares;

            void Ocupar(Carga carga)
            {
                lugares.Add(new Lugar(carga.Voluntaria, carga.EnEspera));
                carga.EnEspera++;
                carga.Hoy++;
                carga.Mes++;
            }
        }

        /// <summary>Menos abrazos hoy, menos en espera, menos en el mes; empate por apellido, nombre e id.</summary>
        private static readonly Comparer<Carga> PorCarga = Comparer<Carga>.Create((a, b) =>
        {
            var c = a.Hoy.CompareTo(b.Hoy);
            if (c != 0) return c;
            c = a.EnEspera.CompareTo(b.EnEspera);
            if (c != 0) return c;
            c = a.Mes.CompareTo(b.Mes);
            return c != 0 ? c : CompararNombre(a.Voluntaria, b.Voluntaria);
        });

        private static int CompararNombre(VoluntariaAEmparejar a, VoluntariaAEmparejar b)
        {
            var c = string.Compare(a.Apellido, b.Apellido, StringComparison.OrdinalIgnoreCase);
            if (c != 0) return c;
            c = string.Compare(a.Nombre, b.Nombre, StringComparison.OrdinalIgnoreCase);
            return c != 0 ? c : a.Id.CompareTo(b.Id);
        }

        public static string Motivo(int experiencia, int? diasInternacion)
        {
            var abrazos = experiencia switch
            {
                0 => "Primer abrazo",
                1 => "1 abrazo realizado",
                _ => $"{experiencia} abrazos realizados",
            };
            var bebe = diasInternacion switch
            {
                null => "bebé sin fecha de ingreso cargada",
                0 => "bebé ingresado hoy",
                1 => "bebé con 1 día de internación",
                _ => $"bebé con {diasInternacion} días de internación",
            };
            return $"{abrazos}, {bebe}";
        }
    }
}

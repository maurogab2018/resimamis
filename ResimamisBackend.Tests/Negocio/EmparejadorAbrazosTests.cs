using System.Diagnostics;
using ResimamisBackend.Negocio;

namespace ResimamisBackend.Tests.Negocio;

/// <summary>Reglas del reparto automático de abrazos, sin base de datos.</summary>
public class EmparejadorAbrazosTests
{
    private static VoluntariaAEmparejar Vol(int id, int exp = 0, int hoy = 0, int mes = 0, bool ocupada = false) =>
        new(id, $"Apellido{id:D4}", "Nombre", hoy, mes, exp, ocupada);

    private static BebeAEmparejar Bebe(int id, int? dias) => new(id, $"Bebe{id:D4}", dias);

    private static Dictionary<int, int> PorBebe(IEnumerable<ParAbrazo> pares) =>
        pares.ToDictionary(p => p.IdBebe, p => p.IdVoluntaria);

    [Fact]
    public void LaMasExperimentadaVaConElBebeMasNuevo()
    {
        var r = PorBebe(EmparejadorAbrazos.Emparejar(
            new[] { Bebe(1, 30), Bebe(2, 1), Bebe(3, 10) },
            new[] { Vol(10, exp: 2), Vol(20, exp: 40), Vol(30, exp: 15) }));

        Assert.Equal(20, r[2]);
        Assert.Equal(30, r[3]);
        Assert.Equal(10, r[1]);
    }

    [Fact]
    public void LaCargaMandaSobreLaExperiencia()
    {
        var r = EmparejadorAbrazos.Emparejar(
            new[] { Bebe(1, 0) }, new[] { Vol(1, exp: 100, hoy: 2), Vol(2, exp: 1) });
        Assert.Equal(2, Assert.Single(r).IdVoluntaria);
    }

    [Fact]
    public void ConLaMismaCargaDeHoy_DesempataElMes()
    {
        var r = EmparejadorAbrazos.Emparejar(
            new[] { Bebe(1, 0) }, new[] { Vol(1, exp: 100, mes: 9), Vol(2, mes: 3) });
        Assert.Equal(2, Assert.Single(r).IdVoluntaria);
    }

    [Fact]
    public void LaOcupadaQuedaParaElFinal_AunqueTengaMenosAbrazos()
    {
        var r = EmparejadorAbrazos.Emparejar(
            new[] { Bebe(1, 0) }, new[] { Vol(1, exp: 100, hoy: 1, ocupada: true), Vol(2, hoy: 3) });
        Assert.Equal(2, Assert.Single(r).IdVoluntaria);
    }

    [Fact]
    public void SiFaltanLibres_EntraLaOcupadaConElBebeMenosNuevo()
    {
        var r = PorBebe(EmparejadorAbrazos.Emparejar(
            new[] { Bebe(1, 0), Bebe(2, 20) }, new[] { Vol(1, exp: 100, hoy: 1, ocupada: true), Vol(2, hoy: 3) }));
        Assert.Equal(2, r[1]);
        Assert.Equal(1, r[2]);
    }

    [Fact]
    public void SiTodasEstanOcupadas_IgualSeAsigna()
    {
        var r = EmparejadorAbrazos.Emparejar(
            new[] { Bebe(1, 0) }, new[] { Vol(1, hoy: 2, ocupada: true), Vol(2, hoy: 1, ocupada: true) });
        Assert.Equal(2, Assert.Single(r).IdVoluntaria);
    }

    [Fact]
    public void NadieRepiteMientrasHayaUnaLibreSinBebe()
    {
        var r = EmparejadorAbrazos.Emparejar(
            new[] { Bebe(1, 0), Bebe(2, 5) }, new[] { Vol(1, hoy: 5), Vol(2) });
        Assert.Equal(2, r.Select(p => p.IdVoluntaria).Distinct().Count());
    }

    [Fact]
    public void LosBebesQueSobran_EmparejanLaCargaDelDia()
    {
        var r = EmparejadorAbrazos.Emparejar(
            Enumerable.Range(1, 10).Select(i => Bebe(i, i)).ToList(), new[] { Vol(1, hoy: 5), Vol(2) });
        var a = 5 + r.Count(p => p.IdVoluntaria == 1);
        var b = r.Count(p => p.IdVoluntaria == 2);
        Assert.True(Math.Abs(a - b) <= 1, $"{a} contra {b}");
    }

    [Fact]
    public void BebeSinFechaDeIngreso_VaAlFinal()
    {
        var r = EmparejadorAbrazos.Emparejar(
            new[] { Bebe(1, null), Bebe(2, 300) }, new[] { Vol(1, exp: 1), Vol(2, exp: 50) });
        Assert.Equal(2, PorBebe(r)[2]);
        Assert.Equal("1 abrazo realizado, bebé sin fecha de ingreso cargada", r.Single(p => p.IdBebe == 1).Motivo);
    }

    [Fact]
    public void SinBebesOSinVoluntarias_NoAsignaNada()
    {
        Assert.Empty(EmparejadorAbrazos.Emparejar(Array.Empty<BebeAEmparejar>(), new[] { Vol(1) }));
        Assert.Empty(EmparejadorAbrazos.Emparejar(new[] { Bebe(1, 1) }, Array.Empty<VoluntariaAEmparejar>()));
    }

    [Theory]
    [InlineData(42, 2, "42 abrazos realizados, bebé con 2 días de internación")]
    [InlineData(1, 1, "1 abrazo realizado, bebé con 1 día de internación")]
    [InlineData(0, 0, "Primer abrazo, bebé ingresado hoy")]
    public void Motivo_SeEntiende(int exp, int dias, string esperado) =>
        Assert.Equal(esperado, EmparejadorAbrazos.Motivo(exp, dias));

    /// <summary>5000 situaciones al azar (semilla fija): las reglas se cumplen en todas.</summary>
    [Fact]
    public void ConCualquierCombinacion_SeCumplenLasReglas()
    {
        var rnd = new Random(20261225);
        for (var caso = 0; caso < 5000; caso++)
        {
            var vols = Enumerable.Range(1, rnd.Next(1, 13)).Select(i =>
            {
                var ocupada = rnd.Next(4) == 0;
                var hoy = rnd.Next(5) + (ocupada ? 1 : 0);
                return Vol(i, rnd.Next(60), hoy, hoy + rnd.Next(20), ocupada);
            }).ToList();
            var bebes = Enumerable.Range(1, rnd.Next(1, 31))
                .Select(i => Bebe(i, rnd.Next(10) == 0 ? null : rnd.Next(90))).ToList();

            var pares = EmparejadorAbrazos.Emparejar(bebes, vols);
            var porVol = vols.ToDictionary(v => v.Id, v => pares.Count(p => p.IdVoluntaria == v.Id));
            var libres = vols.Where(v => !v.Ocupada).ToList();
            var detalle = $"caso {caso}: {string.Join(" ", vols)}";

            // Cada bebé una sola vez.
            Assert.Equal(bebes.Select(b => b.Id).Order(), pares.Select(p => p.IdBebe).Order());

            if (bebes.Count <= libres.Count)
            {
                // Alcanzan las libres: ninguna ocupada, nadie repite y nadie con más carga le saca el lugar a otra.
                Assert.All(vols.Where(v => v.Ocupada), v => Assert.True(porVol[v.Id] == 0, detalle));
                Assert.All(libres, v => Assert.True(porVol[v.Id] <= 1, detalle));
                foreach (var con in libres.Where(v => porVol[v.Id] == 1))
                    foreach (var sin in libres.Where(v => porVol[v.Id] == 0))
                        Assert.True((con.AbrazosHoy, con.AbrazosMes).CompareTo((sin.AbrazosHoy, sin.AbrazosMes)) <= 0, detalle);

                // Más experiencia nunca con un bebé que lleva más tiempo que el de una menos experimentada.
                var exp = vols.ToDictionary(v => v.Id, v => v.Experiencia);
                var dias = bebes.ToDictionary(b => b.Id, b => b.DiasInternacion ?? int.MaxValue);
                var enOrden = pares.OrderBy(p => dias[p.IdBebe]).ThenByDescending(p => exp[p.IdVoluntaria]).ToList();
                foreach (var a in enOrden)
                    foreach (var b in enOrden)
                        if (dias[a.IdBebe] < dias[b.IdBebe])
                            Assert.True(exp[a.IdVoluntaria] >= exp[b.IdVoluntaria], detalle);
            }
            else
            {
                Assert.All(libres, v => Assert.True(porVol[v.Id] >= 1, detalle));
                // Quien recibió más de lo mínimo nunca termina con más de uno por encima de otra.
                foreach (var a in vols.Where(v => porVol[v.Id] > (v.Ocupada ? 0 : 1)))
                    foreach (var b in vols)
                        Assert.True(a.AbrazosHoy + porVol[a.Id] <= b.AbrazosHoy + porVol[b.Id] + 1, detalle);
            }

            // El orden de llegada de los datos no cambia el resultado.
            var otra = EmparejadorAbrazos.Emparejar(
                bebes.OrderBy(_ => rnd.Next()).ToList(), vols.OrderBy(_ => rnd.Next()).ToList());
            Assert.Equal(pares, otra);
        }
    }

    [Fact]
    public void EsRapido_AunConMilesDeBebes()
    {
        var vols = Enumerable.Range(1, 500).Select(i => Vol(i, i % 70, i % 4, i % 30, i % 5 == 0)).ToList();
        var bebes = Enumerable.Range(1, 5000).Select(i => Bebe(i, i % 120)).ToList();
        EmparejadorAbrazos.Emparejar(bebes, vols);

        var reloj = Stopwatch.StartNew();
        Assert.Equal(5000, EmparejadorAbrazos.Emparejar(bebes, vols).Count);
        Assert.True(reloj.ElapsedMilliseconds < 1000, $"tardó {reloj.ElapsedMilliseconds} ms");
    }
}

using Microsoft.EntityFrameworkCore;

namespace ResimamisBackend.Datos
{
    public class ApplicationDbContext : DbContext
    {
        public ApplicationDbContext(DbContextOptions<ApplicationDbContext> options) : base(options)
        {
        }
        // Constructor sin DI: usa variables de entorno (Render) o config para armar la conexión.
        public ApplicationDbContext() : base(GetDbContextOptions())
        {
        }

        private static DbContextOptions<ApplicationDbContext> GetDbContextOptions()
        {
            var connectionString = ConnectionStringResolver.Resolve();
            return new DbContextOptionsBuilder<ApplicationDbContext>()
                .UseNpgsql(connectionString)
                .Options;
        }

        public DbSet<BEBE> BEBE { get; set; }

        public DbSet<MADRE> MADRE { get; set; }

        public DbSet<USUARIO> USUARIO { get; set; }

        public DbSet<VOLUNTARIA> VOLUNTARIA { get; set; }
        public DbSet<DIA> DIA { get; set; }

        public DbSet<HORARIO> HORARIO { get; set; }
        public DbSet<ASISTENCIA> ASISTENCIA { get; set; }
        public DbSet<VOLUNTARIAHORARIO> VOLUNTARIAHORARIO { get; set; }

        public DbSet<ESTADO> ESTADO { get; set; }

        public DbSet<MOVIMIENTOSTOCK> MOVIMIENTOSTOCK { get; set; }

        public DbSet<AMBITO> AMBITO { get; set; }

        public DbSet<ASIGNACION> ASIGNACION { get; set; }

        public DbSet<LOCALIDAD> LOCALIDAD { get; set; }

        public DbSet<INSUMO> INSUMO { get; set; }

        public DbSet<ROL> ROL { get; set; }

        public DbSet<SALA> SALA { get; set; }

        public DbSet<DETALLEASIGNACION> DETALLEASIGNACION { get; set; }

        public DbSet<PROVEEDOR> PROVEEDOR { get; set; }

        public DbSet<TAREA> TAREA { get; set; }

        public DbSet<VISITA> VISITA { get; set; }

        public DbSet<REGISTROACTIVIDAD> REGISTROACTIVIDAD { get; set; }

        public DbSet<PUSHSUSCRIPCION> PUSHSUSCRIPCION { get; set; }

        public DbSet<ASISTENTEUSO> ASISTENTEUSO { get; set; }

        public DbSet<ASISTENTEREGISTRO> ASISTENTEREGISTRO { get; set; }

        public DbSet<PARAMETRO> PARAMETRO { get; set; }

        public DbSet<CONSENTIMIENTO> CONSENTIMIENTO { get; set; }


        protected override void OnModelCreating(ModelBuilder modelBuilder)
        {
            // Configura tus entidades y relaciones aquí
            //modelBuilder.Entity<Usuario>().HasMany(u => u.Productos).WithOne(p => p.Usuario);
            modelBuilder.Entity<BEBE>()
            .HasOne(bebe => bebe.Madre)
            .WithMany(madre => madre.Bebe)
            .HasForeignKey(bebe => bebe.IdMadre);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<BEBE>()
            .HasOne(bebe => bebe.Estado)
            .WithMany(estado => estado.Bebes)
            .HasForeignKey(bebe => bebe.IdEstado);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<MADRE>()
            .HasOne(m => m.EstadoDetalle)
            .WithMany(e => e.Madres)
            .HasForeignKey(m => m.IdEstado);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<MADRE>()
            .HasOne(m => m.LocalidadDetalle)
            .WithMany()
            .HasForeignKey(m => m.Localidad);
            base.OnModelCreating(modelBuilder);


            modelBuilder.Entity<VOLUNTARIA>()
            .HasOne(voluntaria => voluntaria.Estado)
            .WithMany(estado => estado.Voluntarias)
            .HasForeignKey(voluntaria => voluntaria.IdEstado);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<VOLUNTARIA>()
            .HasOne(voluntaria => voluntaria.RolInfo)
            .WithMany(rol => rol.Voluntarias)
            .HasForeignKey(voluntaria => voluntaria.IdRol);


            modelBuilder.Entity<BEBE>()
                .HasOne(b => b.Sala)
                .WithMany()
                .HasForeignKey(b => b.IdSala);

            modelBuilder.Entity<BEBE>()
                .HasOne(b => b.LocalidadDetalle)
                .WithMany()
                .HasForeignKey(b => b.IdLocalidad);

            modelBuilder.Entity<ASISTENCIA>()
            .HasOne(a => a.Voluntaria)
            .WithMany(v => v.Asistencias)
            .HasForeignKey(a => a.IdVoluntaria);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<ASISTENCIA>()
                .HasOne(a => a.Estado)
                .WithMany(e => e.Asistencias)
                .HasForeignKey(a => a.idEstado);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<ASIGNACION>()
            .HasOne(a => a.voluntaria)
            .WithMany(v => v.Asignaciones)
            .HasForeignKey(a => a.idVoluntaria);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<ASIGNACION>()
            .HasOne(a => a.bebe)
            .WithMany(b => b.Asignaciones)
            .HasForeignKey(a => a.idBebe);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<ASIGNACION>()
            .HasOne(a => a.tarea)
            .WithMany(b => b.Asignaciones)
            .HasForeignKey(a => a.idTarea);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<ASIGNACION>()
            .HasOne(asig => asig.estado)
            .WithMany(estado => estado.Asignaciones)
            .HasForeignKey(asig => asig.idEstado);
            base.OnModelCreating(modelBuilder);


            modelBuilder.Entity<ESTADO>()
            .HasOne(estado => estado.ambito)
            .WithMany(ambito => ambito.estados)
            .HasForeignKey(estado => estado.idAmbito);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<ASIGNACION>()
            .HasMany(a => a.detallesAsignacion)
            .WithOne(d => d.asignacion)
            .HasForeignKey(d => d.idAsignacion);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<DETALLEASIGNACION>()
            .HasOne(detalle => detalle.insumo)
            .WithMany(insumo => insumo.detalles!)
            .HasForeignKey(detalle => detalle.idInsumo);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<INSUMO>()
                .HasOne(i => i.Estado)
                .WithMany(e => e.Insumos)
                .HasForeignKey(i => i.idEstado);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<USUARIO>()
                .HasOne(u => u.Estado)
                .WithMany(e => e.Usuarios)
                .HasForeignKey(u => u.idEstado);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<VISITA>()
                .HasOne(v => v.Bebe)
                .WithMany(b => b.Visitas)
                .HasForeignKey(v => v.idBebe)
                .OnDelete(DeleteBehavior.Restrict);
            base.OnModelCreating(modelBuilder);

            modelBuilder.Entity<REGISTROACTIVIDAD>()
                .HasIndex(r => r.fechaHora);
            modelBuilder.Entity<REGISTROACTIVIDAD>()
                .HasIndex(r => new { r.tipoRegistro, r.idRegistro });

            modelBuilder.Entity<PUSHSUSCRIPCION>()
                .HasIndex(p => p.endpoint)
                .IsUnique();
            modelBuilder.Entity<PUSHSUSCRIPCION>()
                .HasIndex(p => p.idVoluntaria);

            modelBuilder.Entity<ASISTENTEUSO>()
                .HasIndex(u => new { u.dni, u.fecha })
                .IsUnique();

            modelBuilder.Entity<CONSENTIMIENTO>()
                .HasIndex(c => new { c.dni, c.version })
                .IsUnique();

            modelBuilder.Entity<PARAMETRO>().HasData(
                new PARAMETRO { clave = "Asistente.MaxPreguntasDia", valor = "150", descripcion = "Preguntas al asistente por usuaria y por día. 0 = sin tope." },
                new PARAMETRO { clave = "Asistente.MaxRegistros", valor = "1000", descripcion = "Preguntas guardadas en ASISTENTEREGISTRO (se borran las más viejas)." },
                new PARAMETRO { clave = "Asistente.MaxRegistrosMalos", valor = "200", descripcion = "Preguntas calificadas como mal que se guardan aparte del tope general." },
                new PARAMETRO { clave = "Asistente.Entrenamiento.Habilitado", valor = "0", descripcion = "1 = permite entrenar el asistente (fine-tuning en OpenAI, tiene costo) con las respuestas calificadas como bien. 0 = apagado." });
        }
    }
}

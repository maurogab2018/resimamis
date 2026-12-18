using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ResimamisBackend.Migrations
{
    /// <inheritdoc />
    public partial class EntrenamientoAsistente : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.InsertData(
                table: "PARAMETRO",
                columns: new[] { "clave", "descripcion", "valor" },
                values: new object[] { "Asistente.Entrenamiento.Habilitado", "1 = permite entrenar el asistente (fine-tuning en OpenAI, tiene costo) con las respuestas calificadas como bien. 0 = apagado.", "0" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DeleteData(
                table: "PARAMETRO",
                keyColumn: "clave",
                keyValue: "Asistente.Entrenamiento.Habilitado");
        }
    }
}

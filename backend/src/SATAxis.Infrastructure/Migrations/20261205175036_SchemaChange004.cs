using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace SATAxis.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class SchemaChange004 : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "CreationPending",
                schema: "sataxis",
                table: "SecurityMatrix",
                type: "bit",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("""
                IF EXISTS (SELECT 1 FROM [sataxis].[ModelChangeRequest] WITH (TABLOCKX, HOLDLOCK))
                    OR EXISTS (SELECT 1 FROM [sataxis].[SecurityMatrix] WITH (TABLOCKX, HOLDLOCK) WHERE [CreationPending] = 1)
                    THROW 51005, N'Hay solicitudes locales o altas de matrices pendientes. Conserve el esquema y use una versión compatible.', 1;
                """);

            migrationBuilder.DropColumn(
                name: "CreationPending",
                schema: "sataxis",
                table: "SecurityMatrix");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareerPilot.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class RemoverSeedMilestones : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Remove os aprendizados que vieram do seed fixo do Program.cs;
            // os cadastrados pelo candidato (IsDefault = 0) permanecem.
            migrationBuilder.Sql("DELETE FROM \"ProjectMilestones\" WHERE \"IsDefault\" = 1;");

            migrationBuilder.DropColumn(
                name: "IsDefault",
                table: "ProjectMilestones");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsDefault",
                table: "ProjectMilestones",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);
        }
    }
}

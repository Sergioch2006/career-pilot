using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareerPilot.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class PromocaoTambemAprendizado : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "AlsoSaveAsMilestone",
                table: "PrepPromotions",
                type: "INTEGER",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<int>(
                name: "AppliedMilestoneId",
                table: "PrepPromotions",
                type: "INTEGER",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MilestoneTags",
                table: "PrepPromotions",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "MilestoneTitle",
                table: "PrepPromotions",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AlsoSaveAsMilestone",
                table: "PrepPromotions");

            migrationBuilder.DropColumn(
                name: "AppliedMilestoneId",
                table: "PrepPromotions");

            migrationBuilder.DropColumn(
                name: "MilestoneTags",
                table: "PrepPromotions");

            migrationBuilder.DropColumn(
                name: "MilestoneTitle",
                table: "PrepPromotions");
        }
    }
}

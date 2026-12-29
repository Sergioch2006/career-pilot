using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareerPilot.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Fase2OrigemFunilTriagem : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "ContractType",
                table: "JobOffers",
                type: "TEXT",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "ExternalId",
                table: "JobOffers",
                type: "TEXT",
                maxLength: 200,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "JobLanguage",
                table: "JobOffers",
                type: "TEXT",
                maxLength: 30,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "PipelineStatus",
                table: "JobOffers",
                type: "TEXT",
                maxLength: 30,
                nullable: false,
                defaultValue: "Nova");

            migrationBuilder.AddColumn<string>(
                name: "SeniorityLevel",
                table: "JobOffers",
                type: "TEXT",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceMailbox",
                table: "JobOffers",
                type: "TEXT",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<DateTime>(
                name: "SourceMessageDate",
                table: "JobOffers",
                type: "TEXT",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourcePlatform",
                table: "JobOffers",
                type: "TEXT",
                maxLength: 100,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "SourceSubject",
                table: "JobOffers",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TriageReason",
                table: "JobOffers",
                type: "TEXT",
                maxLength: 1000,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "TriageVerdict",
                table: "JobOffers",
                type: "TEXT",
                maxLength: 50,
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "WorkModel",
                table: "JobOffers",
                type: "TEXT",
                maxLength: 50,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "JobPipelineStatusHistory",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    JobOfferId = table.Column<int>(type: "INTEGER", nullable: false),
                    FromStatus = table.Column<string>(type: "TEXT", maxLength: 30, nullable: true),
                    ToStatus = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    Note = table.Column<string>(type: "TEXT", maxLength: 500, nullable: true),
                    ChangedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_JobPipelineStatusHistory", x => x.Id);
                    table.ForeignKey(
                        name: "FK_JobPipelineStatusHistory_JobOffers_JobOfferId",
                        column: x => x.JobOfferId,
                        principalTable: "JobOffers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_JobOffers_ExternalId",
                table: "JobOffers",
                column: "ExternalId",
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_JobPipelineStatusHistory_JobOfferId",
                table: "JobPipelineStatusHistory",
                column: "JobOfferId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "JobPipelineStatusHistory");

            migrationBuilder.DropIndex(
                name: "IX_JobOffers_ExternalId",
                table: "JobOffers");

            migrationBuilder.DropColumn(
                name: "ContractType",
                table: "JobOffers");

            migrationBuilder.DropColumn(
                name: "ExternalId",
                table: "JobOffers");

            migrationBuilder.DropColumn(
                name: "JobLanguage",
                table: "JobOffers");

            migrationBuilder.DropColumn(
                name: "PipelineStatus",
                table: "JobOffers");

            migrationBuilder.DropColumn(
                name: "SeniorityLevel",
                table: "JobOffers");

            migrationBuilder.DropColumn(
                name: "SourceMailbox",
                table: "JobOffers");

            migrationBuilder.DropColumn(
                name: "SourceMessageDate",
                table: "JobOffers");

            migrationBuilder.DropColumn(
                name: "SourcePlatform",
                table: "JobOffers");

            migrationBuilder.DropColumn(
                name: "SourceSubject",
                table: "JobOffers");

            migrationBuilder.DropColumn(
                name: "TriageReason",
                table: "JobOffers");

            migrationBuilder.DropColumn(
                name: "TriageVerdict",
                table: "JobOffers");

            migrationBuilder.DropColumn(
                name: "WorkModel",
                table: "JobOffers");
        }
    }
}

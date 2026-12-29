using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace CareerPilot.Api.Data.Migrations
{
    /// <inheritdoc />
    public partial class Fase6PrepModule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "PrepQuestions",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    Question = table.Column<string>(type: "TEXT", nullable: false),
                    Topic = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Source = table.Column<string>(type: "TEXT", maxLength: 30, nullable: false),
                    JobOfferId = table.Column<int>(type: "INTEGER", nullable: true),
                    GapTopic = table.Column<string>(type: "TEXT", maxLength: 200, nullable: true),
                    Language = table.Column<string>(type: "TEXT", maxLength: 10, nullable: false),
                    Status = table.Column<string>(type: "TEXT", maxLength: 20, nullable: false),
                    SourceProfileQaId = table.Column<int>(type: "INTEGER", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "TEXT", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrepQuestions", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrepQuestions_JobOffers_JobOfferId",
                        column: x => x.JobOfferId,
                        principalTable: "JobOffers",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "PrepAttempts",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    PrepQuestionId = table.Column<int>(type: "INTEGER", nullable: false),
                    Answer = table.Column<string>(type: "TEXT", nullable: false),
                    SubmittedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    EvaluationJson = table.Column<string>(type: "TEXT", nullable: true),
                    EvaluatedAt = table.Column<DateTime>(type: "TEXT", nullable: true),
                    EvaluationProvider = table.Column<string>(type: "TEXT", maxLength: 50, nullable: true),
                    EvaluationModel = table.Column<string>(type: "TEXT", maxLength: 100, nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_PrepAttempts", x => x.Id);
                    table.ForeignKey(
                        name: "FK_PrepAttempts_PrepQuestions_PrepQuestionId",
                        column: x => x.PrepQuestionId,
                        principalTable: "PrepQuestions",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_PrepAttempts_PrepQuestionId",
                table: "PrepAttempts",
                column: "PrepQuestionId");

            migrationBuilder.CreateIndex(
                name: "IX_PrepQuestions_JobOfferId",
                table: "PrepQuestions",
                column: "JobOfferId");

            migrationBuilder.CreateIndex(
                name: "IX_PrepQuestions_SourceProfileQaId",
                table: "PrepQuestions",
                column: "SourceProfileQaId",
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "PrepAttempts");

            migrationBuilder.DropTable(
                name: "PrepQuestions");
        }
    }
}

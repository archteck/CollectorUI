using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable
#pragma warning disable CA1861 // EF-generated migration code

namespace CollectorUI.Migrations
{
    /// <inheritdoc />
    public partial class CoverageRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "CoverageRuns",
                columns: table => new
                {
                    Id = table.Column<int>(type: "INTEGER", nullable: false)
                        .Annotation("Sqlite:Autoincrement", true),
                    SolutionPath = table.Column<string>(type: "TEXT", nullable: false),
                    ProjectPath = table.Column<string>(type: "TEXT", nullable: false),
                    GeneratedAt = table.Column<DateTime>(type: "TEXT", nullable: false),
                    LineRate = table.Column<double>(type: "REAL", nullable: false),
                    BranchRate = table.Column<double>(type: "REAL", nullable: false),
                    LinesCovered = table.Column<int>(type: "INTEGER", nullable: false),
                    LinesValid = table.Column<int>(type: "INTEGER", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_CoverageRuns", x => x.Id);
                });

            migrationBuilder.CreateIndex(
                name: "IX_CoverageRuns_SolutionPath_ProjectPath_GeneratedAt",
                table: "CoverageRuns",
                columns: new[] { "SolutionPath", "ProjectPath", "GeneratedAt" });
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "CoverageRuns");
        }
    }
}

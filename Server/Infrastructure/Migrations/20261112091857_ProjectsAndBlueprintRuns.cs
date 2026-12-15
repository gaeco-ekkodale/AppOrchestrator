using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.AppOrchestrator.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProjectsAndBlueprintRuns : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "BlueprintProject",
                table: "Stacks",
                type: "character varying(100)",
                maxLength: 100,
                nullable: true);

            migrationBuilder.CreateTable(
                name: "BlueprintRuns",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectName = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    Status = table.Column<string>(type: "character varying(30)", maxLength: 30, nullable: false),
                    Blueprint = table.Column<string>(type: "text", nullable: false),
                    Items = table.Column<string>(type: "jsonb", nullable: false),
                    Error = table.Column<string>(type: "text", nullable: true),
                    StartedBy = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    StartedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    FinishedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_BlueprintRuns", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "Projects",
                columns: table => new
                {
                    Name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    NetworkName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    Blueprint = table.Column<string>(type: "text", nullable: true),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    UpdatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_Projects", x => x.Name);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Stacks_BlueprintProject",
                table: "Stacks",
                column: "BlueprintProject");

            migrationBuilder.CreateIndex(
                name: "IX_BlueprintRuns_ProjectName_StartedAt",
                table: "BlueprintRuns",
                columns: new[] { "ProjectName", "StartedAt" });

            migrationBuilder.AddForeignKey(
                name: "FK_Stacks_Projects_BlueprintProject",
                table: "Stacks",
                column: "BlueprintProject",
                principalTable: "Projects",
                principalColumn: "Name",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Stacks_Projects_BlueprintProject",
                table: "Stacks");

            migrationBuilder.DropTable(
                name: "BlueprintRuns");

            migrationBuilder.DropTable(
                name: "Projects");

            migrationBuilder.DropIndex(
                name: "IX_Stacks_BlueprintProject",
                table: "Stacks");

            migrationBuilder.DropColumn(
                name: "BlueprintProject",
                table: "Stacks");
        }
    }
}

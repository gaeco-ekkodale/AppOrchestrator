using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.AppOrchestrator.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class AddOpenDeployments : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "OpenDeployments",
                columns: table => new
                {
                    DeploymentId = table.Column<Guid>(type: "uuid", nullable: false),
                    ProjectName = table.Column<string>(type: "character varying(128)", maxLength: 128, nullable: false),
                    OperationId = table.Column<Guid>(type: "uuid", nullable: false),
                    StackName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    NetworkName = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: false),
                    PackageId = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                    Hooks = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    PreparedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_OpenDeployments", x => new { x.DeploymentId, x.ProjectName });
                });

            migrationBuilder.CreateIndex(
                name: "IX_OpenDeployments_OperationId",
                table: "OpenDeployments",
                column: "OperationId");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "OpenDeployments");
        }
    }
}

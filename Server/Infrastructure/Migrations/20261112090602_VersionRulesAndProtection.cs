using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.AppOrchestrator.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class VersionRulesAndProtection : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "IsProtected",
                table: "Stacks",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.AddColumn<bool>(
                name: "AllowDowngrade",
                table: "Networks",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "AllowPreReleases",
                table: "Networks",
                type: "boolean",
                nullable: false,
                defaultValue: true);

            migrationBuilder.AddColumn<bool>(
                name: "RequireFixedImageTags",
                table: "Networks",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "IsProtected",
                table: "Stacks");

            migrationBuilder.DropColumn(
                name: "AllowDowngrade",
                table: "Networks");

            migrationBuilder.DropColumn(
                name: "AllowPreReleases",
                table: "Networks");

            migrationBuilder.DropColumn(
                name: "RequireFixedImageTags",
                table: "Networks");
        }
    }
}

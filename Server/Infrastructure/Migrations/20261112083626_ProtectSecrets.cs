using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.AppOrchestrator.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class ProtectSecrets : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Secrets",
                table: "StackRevisions",
                type: "jsonb",
                nullable: false,
                defaultValue: "{}");

            migrationBuilder.AlterColumn<string>(
                name: "Value",
                table: "EnvironmentVariable",
                type: "character varying(4000)",
                maxLength: 4000,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(500)",
                oldMaxLength: 500);

            migrationBuilder.AddColumn<bool>(
                name: "IsSecret",
                table: "EnvironmentVariable",
                type: "boolean",
                nullable: false,
                defaultValue: false);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "Secrets",
                table: "StackRevisions");

            migrationBuilder.DropColumn(
                name: "IsSecret",
                table: "EnvironmentVariable");

            migrationBuilder.AlterColumn<string>(
                name: "Value",
                table: "EnvironmentVariable",
                type: "character varying(500)",
                maxLength: 500,
                nullable: false,
                oldClrType: typeof(string),
                oldType: "character varying(4000)",
                oldMaxLength: 4000);
        }
    }
}

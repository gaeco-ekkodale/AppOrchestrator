using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Gaeco.AppOrchestrator.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class EnvironmentBackupSchedule : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "AlsoClaimed",
                table: "OperationRecords",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "BackupInterval",
                table: "Networks",
                type: "character varying(20)",
                maxLength: 20,
                nullable: false,
                defaultValue: "None");

            migrationBuilder.AddColumn<TimeOnly>(
                name: "BackupTimeUtc",
                table: "Networks",
                type: "time without time zone",
                nullable: false,
                defaultValue: new TimeOnly(0, 0, 0));

            migrationBuilder.AddColumn<DateTime>(
                name: "LastScheduledBackupAt",
                table: "Networks",
                type: "timestamp with time zone",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "AlsoClaimed",
                table: "OperationRecords");

            migrationBuilder.DropColumn(
                name: "BackupInterval",
                table: "Networks");

            migrationBuilder.DropColumn(
                name: "BackupTimeUtc",
                table: "Networks");

            migrationBuilder.DropColumn(
                name: "LastScheduledBackupAt",
                table: "Networks");
        }
    }
}

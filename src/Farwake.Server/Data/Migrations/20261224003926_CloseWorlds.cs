using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Farwake.Server.Data.Migrations
{
    /// <inheritdoc />
    public partial class CloseWorlds : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<DateTime>(
                name: "ClosedUtc",
                table: "Worlds",
                type: "TEXT",
                nullable: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropColumn(
                name: "ClosedUtc",
                table: "Worlds");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace MUnique.OpenMU.Persistence.EntityFramework.Migrations.Teammates
{
    /// <inheritdoc />
    public partial class AddTeammates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.EnsureSchema(
                name: "teammate");

            migrationBuilder.CreateTable(
                name: "TeammateProfile",
                schema: "teammate",
                columns: table => new
                {
                    Id = table.Column<Guid>(type: "uuid", nullable: false),
                    TeammateId = table.Column<Guid>(type: "uuid", nullable: false),
                    TeammateName = table.Column<string>(type: "text", nullable: false),
                    FriendId = table.Column<Guid>(type: "uuid", nullable: false),
                    FriendName = table.Column<string>(type: "text", nullable: false),
                    AdoptedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    OldFriendName = table.Column<string>(type: "text", nullable: false),
                    Background = table.Column<string>(type: "text", nullable: false),
                    Choices = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeammateProfile", x => x.Id);
                });

            migrationBuilder.CreateTable(
                name: "TeammateMemoryEntry",
                schema: "teammate",
                columns: table => new
                {
                    Id = table.Column<long>(type: "bigint", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    ProfileId = table.Column<Guid>(type: "uuid", nullable: false),
                    At = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Text = table.Column<string>(type: "text", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_TeammateMemoryEntry", x => x.Id);
                    table.ForeignKey(
                        name: "FK_TeammateMemoryEntry_TeammateProfile_ProfileId",
                        column: x => x.ProfileId,
                        principalSchema: "teammate",
                        principalTable: "TeammateProfile",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_TeammateMemoryEntry_ProfileId_Id",
                schema: "teammate",
                table: "TeammateMemoryEntry",
                columns: new[] { "ProfileId", "Id" });

            migrationBuilder.CreateIndex(
                name: "IX_TeammateProfile_FriendId_TeammateId",
                schema: "teammate",
                table: "TeammateProfile",
                columns: new[] { "FriendId", "TeammateId" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "TeammateMemoryEntry",
                schema: "teammate");

            migrationBuilder.DropTable(
                name: "TeammateProfile",
                schema: "teammate");
        }
    }
}

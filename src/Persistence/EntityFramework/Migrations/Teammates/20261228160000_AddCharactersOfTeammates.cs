using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace MUnique.OpenMU.Persistence.EntityFramework.Migrations.Teammates
{
    /// <inheritdoc />
    public partial class AddCharactersOfTeammates : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TeammateProfile_FriendId_TeammateId",
                schema: "teammate",
                table: "TeammateProfile");

            migrationBuilder.AddColumn<Guid>(
                name: "FriendAccountId",
                schema: "teammate",
                table: "TeammateProfile",
                type: "uuid",
                nullable: false,
                defaultValue: new Guid("00000000-0000-0000-0000-000000000000"));

            migrationBuilder.AddColumn<DateTime>(
                name: "LastAdoptedAt",
                schema: "teammate",
                table: "TeammateProfile",
                type: "timestamp with time zone",
                nullable: false,
                defaultValue: DateTime.UnixEpoch);

            migrationBuilder.CreateIndex(
                name: "IX_TeammateProfile_FriendId_TeammateId_OldFriendName",
                schema: "teammate",
                table: "TeammateProfile",
                columns: new[] { "FriendId", "TeammateId", "OldFriendName" },
                unique: true);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropIndex(
                name: "IX_TeammateProfile_FriendId_TeammateId_OldFriendName",
                schema: "teammate",
                table: "TeammateProfile");

            migrationBuilder.DropColumn(
                name: "FriendAccountId",
                schema: "teammate",
                table: "TeammateProfile");

            migrationBuilder.DropColumn(
                name: "LastAdoptedAt",
                schema: "teammate",
                table: "TeammateProfile");

            migrationBuilder.CreateIndex(
                name: "IX_TeammateProfile_FriendId_TeammateId",
                schema: "teammate",
                table: "TeammateProfile",
                columns: new[] { "FriendId", "TeammateId" },
                unique: true);
        }
    }
}

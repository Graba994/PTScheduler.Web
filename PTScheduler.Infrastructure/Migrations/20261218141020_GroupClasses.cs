using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace PTScheduler.Infrastructure.Migrations
{
    /// <inheritdoc />
    public partial class GroupClasses : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<int>(
                name: "GroupClassId",
                table: "Sessions",
                type: "integer",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "GroupClasses",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    Name = table.Column<string>(type: "character varying(120)", maxLength: 120, nullable: false),
                    Description = table.Column<string>(type: "character varying(1000)", maxLength: 1000, nullable: true),
                    Location = table.Column<string>(type: "character varying(200)", maxLength: 200, nullable: true),
                    TrainerUserId = table.Column<string>(type: "text", nullable: false),
                    SessionTypeId = table.Column<int>(type: "integer", nullable: false),
                    Kind = table.Column<int>(type: "integer", nullable: false),
                    Day = table.Column<int>(type: "integer", nullable: false),
                    StartTime = table.Column<TimeOnly>(type: "time without time zone", nullable: false),
                    DurationMinutes = table.Column<int>(type: "integer", nullable: false),
                    Capacity = table.Column<int>(type: "integer", nullable: false),
                    PricePerPerson = table.Column<decimal>(type: "numeric(10,2)", precision: 10, scale: 2, nullable: true),
                    StartDate = table.Column<DateOnly>(type: "date", nullable: false),
                    EndDate = table.Column<DateOnly>(type: "date", nullable: true),
                    IsActive = table.Column<bool>(type: "boolean", nullable: false),
                    CancelHours = table.Column<int>(type: "integer", nullable: false),
                    LateCancelCharged = table.Column<bool>(type: "boolean", nullable: false),
                    WaitlistEnabled = table.Column<bool>(type: "boolean", nullable: false),
                    WaitlistCutoffHours = table.Column<int>(type: "integer", nullable: false),
                    BookAheadDays = table.Column<int>(type: "integer", nullable: false),
                    CancelledDates = table.Column<string>(type: "character varying(4000)", maxLength: 4000, nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupClasses", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GroupClasses_SessionTypes_SessionTypeId",
                        column: x => x.SessionTypeId,
                        principalTable: "SessionTypes",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "GroupClassMembers",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    GroupClassId = table.Column<int>(type: "integer", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    FromDate = table.Column<DateOnly>(type: "date", nullable: false),
                    AddedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupClassMembers", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GroupClassMembers_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GroupClassMembers_GroupClasses_GroupClassId",
                        column: x => x.GroupClassId,
                        principalTable: "GroupClasses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateTable(
                name: "GroupWaitlist",
                columns: table => new
                {
                    Id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    GroupClassId = table.Column<int>(type: "integer", nullable: false),
                    ClientId = table.Column<int>(type: "integer", nullable: false),
                    StartTime = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    CreatedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    PromotedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    NotifiedAt = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_GroupWaitlist", x => x.Id);
                    table.ForeignKey(
                        name: "FK_GroupWaitlist_Clients_ClientId",
                        column: x => x.ClientId,
                        principalTable: "Clients",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                    table.ForeignKey(
                        name: "FK_GroupWaitlist_GroupClasses_GroupClassId",
                        column: x => x.GroupClassId,
                        principalTable: "GroupClasses",
                        principalColumn: "Id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_Sessions_GroupClassId_StartTime",
                table: "Sessions",
                columns: new[] { "GroupClassId", "StartTime" });

            migrationBuilder.CreateIndex(
                name: "IX_GroupClasses_SessionTypeId",
                table: "GroupClasses",
                column: "SessionTypeId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupClasses_TrainerUserId_IsActive",
                table: "GroupClasses",
                columns: new[] { "TrainerUserId", "IsActive" });

            migrationBuilder.CreateIndex(
                name: "IX_GroupClassMembers_ClientId",
                table: "GroupClassMembers",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupClassMembers_GroupClassId_ClientId",
                table: "GroupClassMembers",
                columns: new[] { "GroupClassId", "ClientId" },
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_GroupWaitlist_ClientId",
                table: "GroupWaitlist",
                column: "ClientId");

            migrationBuilder.CreateIndex(
                name: "IX_GroupWaitlist_GroupClassId_StartTime_ClientId",
                table: "GroupWaitlist",
                columns: new[] { "GroupClassId", "StartTime", "ClientId" },
                unique: true);

            migrationBuilder.AddForeignKey(
                name: "FK_Sessions_GroupClasses_GroupClassId",
                table: "Sessions",
                column: "GroupClassId",
                principalTable: "GroupClasses",
                principalColumn: "Id",
                onDelete: ReferentialAction.SetNull);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_Sessions_GroupClasses_GroupClassId",
                table: "Sessions");

            migrationBuilder.DropTable(
                name: "GroupClassMembers");

            migrationBuilder.DropTable(
                name: "GroupWaitlist");

            migrationBuilder.DropTable(
                name: "GroupClasses");

            migrationBuilder.DropIndex(
                name: "IX_Sessions_GroupClassId_StartTime",
                table: "Sessions");

            migrationBuilder.DropColumn(
                name: "GroupClassId",
                table: "Sessions");
        }
    }
}

using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeamTrace.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddOutlookCalendarSync : Migration
    {
        private static readonly string[] MeetingKey = ["workspace_id", "id"];
        private static readonly string[] DueIndex = ["status", "available_at"];
        private static readonly string[] ItemIndex = ["user_id", "item_kind", "item_id"];
        private static readonly string[] MeetingIndex = ["workspace_id", "meeting_id"];
        private static readonly string[] UserIndex = ["workspace_id", "user_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<bool>(
                name: "auto_calendar_sync",
                table: "microsoft_connection",
                type: "boolean",
                nullable: false,
                defaultValue: false);

            migrationBuilder.CreateTable(
                name: "outlook_calendar_sync",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    meeting_id = table.Column<Guid>(type: "uuid", nullable: false),
                    item_kind = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    item_id = table.Column<Guid>(type: "uuid", nullable: false),
                    status = table.Column<string>(type: "character varying(16)", maxLength: 16, nullable: false),
                    code = table.Column<string>(type: "character varying(80)", maxLength: 80, nullable: true),
                    attempts = table.Column<int>(type: "integer", nullable: false),
                    available_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    lease_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                    web_link = table.Column<string>(type: "character varying(2048)", maxLength: 2048, nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    completed_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_outlook_calendar_sync", x => x.id);
                    table.CheckConstraint("outlook_calendar_sync_kind", "item_kind IN ('task','meeting') AND (item_kind <> 'meeting' OR item_id = meeting_id)");
                    table.CheckConstraint("outlook_calendar_sync_lease", "(status = 'processing') = (lease_until IS NOT NULL)");
                    table.CheckConstraint("outlook_calendar_sync_status", "status IN ('pending','processing','synced','failed','skipped') AND attempts >= 0");
                    table.ForeignKey(
                        name: "FK_outlook_calendar_sync_app_user_user_id",
                        column: x => x.user_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_outlook_calendar_sync_meeting_workspace_id_meeting_id",
                        columns: x => new { x.workspace_id, x.meeting_id },
                        principalTable: "meeting",
                        principalColumns: MeetingKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_outlook_calendar_sync_status_available_at",
                table: "outlook_calendar_sync",
                columns: DueIndex);

            migrationBuilder.CreateIndex(
                name: "IX_outlook_calendar_sync_user_id_item_kind_item_id",
                table: "outlook_calendar_sync",
                columns: ItemIndex,
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_outlook_calendar_sync_workspace_id_meeting_id",
                table: "outlook_calendar_sync",
                columns: MeetingIndex);

            migrationBuilder.CreateIndex(
                name: "IX_outlook_calendar_sync_workspace_id_user_id",
                table: "outlook_calendar_sync",
                columns: UserIndex);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "outlook_calendar_sync");

            migrationBuilder.DropColumn(
                name: "auto_calendar_sync",
                table: "microsoft_connection");
        }
    }
}

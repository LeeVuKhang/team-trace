using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeamTrace.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddPersonalOutlookIntegration : Migration
    {
        private static readonly string[] MeetingKey = ["workspace_id", "id"];
        private static readonly string[] OutlookSource = ["workspace_id", "outlook_source_key"];
        private static readonly string[] ExportMeeting = ["workspace_id", "meeting_id"];

        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "outlook_source_key",
                table: "meeting",
                type: "text",
                nullable: true);

            migrationBuilder.AddColumn<string>(
                name: "teams_join_url",
                table: "meeting",
                type: "text",
                nullable: true);

            migrationBuilder.CreateTable(
                name: "microsoft_connection",
                columns: table => new
                {
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    connection_id = table.Column<Guid>(type: "uuid", nullable: false),
                    tenant_id = table.Column<Guid>(type: "uuid", nullable: false),
                    object_id = table.Column<Guid>(type: "uuid", nullable: false),
                    issuer = table.Column<string>(type: "text", nullable: false),
                    subject = table.Column<string>(type: "text", nullable: false),
                    account = table.Column<string>(type: "text", nullable: true),
                    scopes = table.Column<string>(type: "text", nullable: false),
                    protected_tokens = table.Column<string>(type: "text", nullable: true),
                    expires_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                    needs_reconnect = table.Column<bool>(type: "boolean", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_microsoft_connection", x => x.user_id);
                    table.ForeignKey(
                        name: "FK_microsoft_connection_app_user_user_id",
                        column: x => x.user_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateTable(
                name: "microsoft_export_operation",
                columns: table => new
                {
                    id = table.Column<Guid>(type: "uuid", nullable: false),
                    user_id = table.Column<Guid>(type: "uuid", nullable: false),
                    workspace_id = table.Column<Guid>(type: "uuid", nullable: false),
                    meeting_id = table.Column<Guid>(type: "uuid", nullable: false),
                    payload_hash = table.Column<string>(type: "text", nullable: false),
                    kind = table.Column<string>(type: "text", nullable: false),
                    status = table.Column<string>(type: "text", nullable: false),
                    code = table.Column<string>(type: "text", nullable: true),
                    created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_microsoft_export_operation", x => x.id);
                    table.CheckConstraint("microsoft_export_kind", "kind IN ('draft','event')");
                    table.CheckConstraint("microsoft_export_status", "status IN ('pending','unknown','rejected','saved')");
                    table.ForeignKey(
                        name: "FK_microsoft_export_operation_app_user_user_id",
                        column: x => x.user_id,
                        principalTable: "app_user",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Restrict);
                    table.ForeignKey(
                        name: "FK_microsoft_export_operation_meeting_workspace_id_meeting_id",
                        columns: x => new { x.workspace_id, x.meeting_id },
                        principalTable: "meeting",
                        principalColumns: MeetingKey,
                        onDelete: ReferentialAction.Restrict);
                });

            migrationBuilder.CreateIndex(
                name: "IX_meeting_workspace_id_outlook_source_key",
                table: "meeting",
                columns: OutlookSource,
                unique: true);

            migrationBuilder.CreateIndex(
                name: "IX_microsoft_export_operation_user_id",
                table: "microsoft_export_operation",
                column: "user_id");

            migrationBuilder.CreateIndex(
                name: "IX_microsoft_export_operation_workspace_id_meeting_id",
                table: "microsoft_export_operation",
                columns: ExportMeeting);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "microsoft_connection");

            migrationBuilder.DropTable(
                name: "microsoft_export_operation");

            migrationBuilder.DropIndex(
                name: "IX_meeting_workspace_id_outlook_source_key",
                table: "meeting");

            migrationBuilder.DropColumn(
                name: "outlook_source_key",
                table: "meeting");

            migrationBuilder.DropColumn(
                name: "teams_join_url",
                table: "meeting");
        }
    }
}

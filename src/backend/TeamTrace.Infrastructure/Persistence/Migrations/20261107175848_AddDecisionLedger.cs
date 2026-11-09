using System;
using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace TeamTrace.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AddDecisionLedger : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<Guid>(
                name: "supersedes_outcome_id",
                table: "outcome",
                type: "uuid",
                nullable: true);

            migrationBuilder.AddUniqueConstraint(
                name: "AK_outcome_workspace_id_id",
                table: "outcome",
                columns: ["workspace_id", "id"]);

            migrationBuilder.CreateIndex(
                name: "UX_outcome_confirmed_replacement",
                table: "outcome",
                columns: ["workspace_id", "supersedes_outcome_id"],
                unique: true,
                filter: "review_status = 'Confirmed' AND supersedes_outcome_id IS NOT NULL");

            migrationBuilder.AddCheckConstraint(
                name: "outcome_supersedes_decision",
                table: "outcome",
                sql: "supersedes_outcome_id IS NULL OR (supersedes_outcome_id <> id AND kind = 'Decision')");

            migrationBuilder.AddForeignKey(
                name: "FK_outcome_outcome_workspace_id_supersedes_outcome_id",
                table: "outcome",
                columns: ["workspace_id", "supersedes_outcome_id"],
                principalTable: "outcome",
                principalColumns: ["workspace_id", "id"],
                onDelete: ReferentialAction.Restrict);
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropForeignKey(
                name: "FK_outcome_outcome_workspace_id_supersedes_outcome_id",
                table: "outcome");

            migrationBuilder.DropUniqueConstraint(
                name: "AK_outcome_workspace_id_id",
                table: "outcome");

            migrationBuilder.DropIndex(
                name: "UX_outcome_confirmed_replacement",
                table: "outcome");

            migrationBuilder.DropCheckConstraint(
                name: "outcome_supersedes_decision",
                table: "outcome");

            migrationBuilder.DropColumn(
                name: "supersedes_outcome_id",
                table: "outcome");
        }
    }
}

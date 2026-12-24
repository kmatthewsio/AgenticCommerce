using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace AgenticCommerce.Infrastructure.Data.Migrations
{
    /// <inheritdoc />
    public partial class AddOrchestrations : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.CreateTable(
                name: "orchestrations",
                columns: table => new
                {
                    id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    organization_id = table.Column<Guid>(type: "uuid", nullable: true),
                    original_task = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    decomposed_tasks = table.Column<string>(type: "text", nullable: true),
                    total_budget = table.Column<decimal>(type: "numeric(18,8)", nullable: false),
                    remaining_budget = table.Column<decimal>(type: "numeric(18,8)", nullable: false),
                    total_spent = table.Column<decimal>(type: "numeric(18,8)", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    result = table.Column<string>(type: "text", nullable: true),
                    error_message = table.Column<string>(type: "text", nullable: true),
                    trace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_orchestrations", x => x.id);
                    table.ForeignKey(
                        name: "FK_orchestrations_organizations_organization_id",
                        column: x => x.organization_id,
                        principalTable: "organizations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.SetNull);
                });

            migrationBuilder.CreateTable(
                name: "worker_executions",
                columns: table => new
                {
                    id = table.Column<int>(type: "integer", nullable: false)
                        .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                    orchestration_id = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                    worker_type = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    subtask = table.Column<string>(type: "character varying(2000)", maxLength: 2000, nullable: false),
                    allocated_budget = table.Column<decimal>(type: "numeric(18,8)", nullable: false),
                    amount_spent = table.Column<decimal>(type: "numeric(18,8)", nullable: false),
                    status = table.Column<string>(type: "character varying(50)", maxLength: 50, nullable: false),
                    result = table.Column<string>(type: "text", nullable: true),
                    error_message = table.Column<string>(type: "text", nullable: true),
                    trace_id = table.Column<Guid>(type: "uuid", nullable: true),
                    execution_order = table.Column<int>(type: "integer", nullable: false),
                    created_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: false),
                    started_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true),
                    completed_at = table.Column<DateTime>(type: "timestamp with time zone", nullable: true)
                },
                constraints: table =>
                {
                    table.PrimaryKey("PK_worker_executions", x => x.id);
                    table.ForeignKey(
                        name: "FK_worker_executions_orchestrations_orchestration_id",
                        column: x => x.orchestration_id,
                        principalTable: "orchestrations",
                        principalColumn: "id",
                        onDelete: ReferentialAction.Cascade);
                });

            migrationBuilder.CreateIndex(
                name: "IX_orchestrations_created_at",
                table: "orchestrations",
                column: "created_at");

            migrationBuilder.CreateIndex(
                name: "IX_orchestrations_organization_id",
                table: "orchestrations",
                column: "organization_id");

            migrationBuilder.CreateIndex(
                name: "IX_orchestrations_status",
                table: "orchestrations",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "IX_orchestrations_trace_id",
                table: "orchestrations",
                column: "trace_id");

            migrationBuilder.CreateIndex(
                name: "IX_worker_executions_orchestration_id",
                table: "worker_executions",
                column: "orchestration_id");

            migrationBuilder.CreateIndex(
                name: "IX_worker_executions_status",
                table: "worker_executions",
                column: "status");

            migrationBuilder.CreateIndex(
                name: "IX_worker_executions_worker_type",
                table: "worker_executions",
                column: "worker_type");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.DropTable(
                name: "worker_executions");

            migrationBuilder.DropTable(
                name: "orchestrations");
        }
    }
}

using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace Studio.Portal.Infrastructure.Persistence.Migrations
{
    /// <inheritdoc />
    public partial class AuditAppendOnly : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            // Auditoría de solo inserción: UPDATE nunca; DELETE solo dentro de la purga de retención (SET LOCAL portal.audit_purge = 'on').
            migrationBuilder.Sql(@"
CREATE OR REPLACE FUNCTION portal.audit_events_guard() RETURNS trigger AS $$
BEGIN
  IF TG_OP = 'DELETE' AND current_setting('portal.audit_purge', true) = 'on' THEN
    RETURN OLD;
  END IF;
  RAISE EXCEPTION 'audit_events es de solo inserción';
END;
$$ LANGUAGE plpgsql;
CREATE TRIGGER trg_audit_events_guard BEFORE UPDATE OR DELETE ON portal.audit_events
FOR EACH ROW EXECUTE FUNCTION portal.audit_events_guard();
");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.Sql("DROP TRIGGER IF EXISTS trg_audit_events_guard ON portal.audit_events; DROP FUNCTION IF EXISTS portal.audit_events_guard();");
        }
    }
}

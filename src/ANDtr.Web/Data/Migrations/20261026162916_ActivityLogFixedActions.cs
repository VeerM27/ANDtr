using Microsoft.EntityFrameworkCore.Migrations;

#nullable disable

namespace ANDtr.Web.Data.Migrations
{
    /// <inheritdoc />
    public partial class ActivityLogFixedActions : Migration
    {
        /// <inheritdoc />
        protected override void Up(MigrationBuilder migrationBuilder)
        {
            migrationBuilder.AddColumn<string>(
                name: "Details",
                table: "ActivityLogs",
                type: "TEXT",
                maxLength: 500,
                nullable: true);

            // Rows from before the fixed set: the known prefixes become their action and the rest of
            // the text moves to Details. Anything else is kept as Other so the page can still load it.
            migrationBuilder.Sql("""
                UPDATE ActivityLogs SET Action = 'DatasetRefreshed', Details = 'From ' || substr(Action, 24)
                WHERE Action LIKE 'Dataset refreshed from %';
                UPDATE ActivityLogs SET Action = 'UserDeactivated', Details = substr(Action, 19)
                WHERE Action LIKE 'User deactivated: %';
                UPDATE ActivityLogs SET Action = 'UserReactivated', Details = substr(Action, 19)
                WHERE Action LIKE 'User reactivated: %';
                UPDATE ActivityLogs SET Action = 'Other', Details = substr(Action, 1, 500)
                WHERE Action NOT IN ('Shared', 'Viewed', 'CommentedInternal', 'CommentedCustomerVisible',
                    'Reassigned', 'DatasetRefreshed', 'UserDeactivated', 'UserReactivated', 'Other');
                """);

            migrationBuilder.CreateIndex(
                name: "IX_ActivityLogs_CreatedAt",
                table: "ActivityLogs",
                column: "CreatedAt");
        }

        /// <inheritdoc />
        protected override void Down(MigrationBuilder migrationBuilder)
        {
            // back to one line of text before Details goes
            migrationBuilder.Sql("""
                UPDATE ActivityLogs SET Action = CASE Action
                    WHEN 'DatasetRefreshed' THEN 'Dataset refreshed' || coalesce(' ' || lower(substr(Details, 1, 1)) || substr(Details, 2), '')
                    WHEN 'UserDeactivated' THEN 'User deactivated: ' || coalesce(Details, '')
                    WHEN 'UserReactivated' THEN 'User reactivated: ' || coalesce(Details, '')
                    WHEN 'Other' THEN coalesce(Details, 'Other')
                    ELSE Action || coalesce(': ' || Details, '')
                END;
                """);

            migrationBuilder.DropIndex(
                name: "IX_ActivityLogs_CreatedAt",
                table: "ActivityLogs");

            migrationBuilder.DropColumn(
                name: "Details",
                table: "ActivityLogs");
        }
    }
}

namespace ANDtr.Web.Models;

// The things the activity log records. Saved as the name, so adding one is fine but renaming one
// breaks the rows already stored with the old name.
public enum ActivityAction
{
    Shared,
    Viewed,
    CommentedInternal,
    CommentedCustomerVisible,
    Reassigned,
    DatasetRefreshed,
    UserDeactivated,
    UserReactivated,

    // only for rows from before the log had a fixed set, the old text is in Details
    Other,
}

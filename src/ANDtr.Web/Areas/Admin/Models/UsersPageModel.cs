using ANDtr.Web.Data;

namespace ANDtr.Web.Areas.Admin.Models;

// The admin's Users list. CurrentUserId is the admin looking at it, so their own row has no Deactivate.
public sealed record UsersPageModel(IReadOnlyList<UserRow> Users, string CurrentUserId);

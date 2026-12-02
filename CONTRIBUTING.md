# Contributing to ANDtr

ANDtr is a web platform for searching a provided dataset of medical device safety and recall
notices. Employees select the notices relevant to a risk review, comment on them, store their
findings and share those findings with customers. Customers see only the findings shared with them,
and can add comments.

Once the core is working, two nice-to-haves are on the table: smarter search, and a PDF report of
findings.

New to the project? Start with [SETUP.md](SETUP.md) — it gets you building and running in about ten
minutes. This file covers the conventions we hold each other to afterwards.

## Stack

- ASP.NET Core MVC on .NET 10. The SDK is pinned in `global.json`, any 10.0.x feature band.
- Entity Framework Core with SQLite. The local dev database is `src/ANDtr.Web/app.db` and is never
  committed.
- ASP.NET Core Identity (individual accounts) with roles.
- xUnit for tests.
- GitHub Actions CI (`.github/workflows/build.yml`): restore, build and test on every pull request
  and on every push to `main`.

## Repository layout

```
ANDtr.sln
src/ANDtr.Web/          MVC app (Controllers/, Views/, Models/, Data/, Areas/)
  Models/               Domain entities, one per file
  Data/ApplicationDbContext.cs
  Data/Migrations/      EF Core migrations
  Data/Roles.cs         Role name constants
  Data/DevDataSeeder.cs Development-only roles, test users, test organisation
  Data/NoticeImporter.cs Development-only dataset import
  Areas/Admin/          Admin MVC area
tests/ANDtr.Tests/      xUnit tests
.config/dotnet-tools.json   local tools (dotnet-ef)
data/FDAdataset.xlsx    client dataset, committed so a fresh clone imports it
```

## Roles and permissions

| Role | Can |
|---|---|
| `Employee` | search notices, select notices for a risk review, comment, create findings, share findings with customers |
| `Customer` | view findings shared with them, add comments; nothing else |
| `Admin` | manage users and customer organisations, manage the dataset, read the activity log |

Three rules, and the third is the one that bites:

- Use the constants in `Roles` (`Roles.Employee`, `Roles.Customer`, `Roles.Admin`) rather than string
  literals.
- Enforce access on the server with `[Authorize(Roles = Roles.Employee)]`, or with a policy. Hiding
  a button in a view is not access control.
- A customer must only ever see findings shared with *their* account. Check ownership in the query
  itself — the role check alone lets one customer read another customer's findings.

## Identity setup and dev seeding

`Program.cs` registers Identity with `.AddRoles<IdentityRole>()`.

`DevDataSeeder` runs **only when the environment is Development**. It applies migrations, creates
the `Employee`, `Customer` and `Admin` roles, creates one test user per role, creates one
`CustomerOrganisation` and assigns the test customer to it. It then calls `NoticeImporter`, which
imports the dataset if the `Notices` table is empty.

Test user credentials come from the `Seed` section of `appsettings.Development.json`, which is
committed on purpose so the whole team and the markers share one set of logins with no setup:

```json
"Seed": {
  "Employee": { "Email": "employee@andtr.local", "Password": "ANDtr-Demo1!" },
  "Customer": { "Email": "customer@andtr.local", "Password": "ANDtr-Demo1!" },
  "Admin":    { "Email": "admin@andtr.local",    "Password": "ANDtr-Demo1!" }
}
```

| Role | Email | Password |
|---|---|---|
| `Employee` | `employee@andtr.local` | `ANDtr-Demo1!` |
| `Customer` | `customer@andtr.local` | `ANDtr-Demo1!` |
| `Admin` | `admin@andtr.local` | `ANDtr-Demo1!` |

These are demo credentials for local development only. Configuration order is unchanged, so
`dotnet user-secrets` still overrides them if you set your own — but the app has to work with no
user-secrets at all. `Seed:DatasetPath` is an optional override, for importing a different copy of
the dataset instead of the committed one.

If a seed key is missing, or Identity rejects the password (minimum 6 characters, with an uppercase
letter, a lowercase letter, a digit and a symbol), the seeder logs a warning and skips that user.
Startup never fails because of seeding. Seeded users get `EmailConfirmed = true`, because
`RequireConfirmedAccount` is on.

There is no Register page. Accounts are made by admins (A1). We have no email sender either, so
Register, forgot password, resend confirmation and external login all redirect to Log in.

## Domain model

The whole model ships in one migration, `InitialDomainModel`, so nobody needs to add a second
migration to start their story. Entities live in `src/ANDtr.Web/Models/`, one per file, and the
relationships, required fields and indexes are configured in `ApplicationDbContext.OnModelCreating`.

| Entity | Fields |
|---|---|
| `ApplicationUser : IdentityUser` | `OrganisationId` (nullable), `IsActive` (defaults to `true`) |
| `CustomerOrganisation` | `Id`, `Name` |
| `Notice` | `Id`, `ProductCode`, `ProductCodeName`, `RegulationNumber`, `WebAddress?`, `RecallNumber`, `ProductDescription`, `TradeName?`, `RecallClass`, `CenterClassificationDate`, `PostedInternetDate?`, `TerminationDate?`, `FeiNumber?`, `FirmName`, `ManufacturerRecallReason` |
| `RiskReview` | `Id`, `Name`, `OwnerId` (employee), `OrganisationId?` (null until shared), `CreatedAt`, `SharedAt?` |
| `ReviewNotice` | `Id`, `RiskReviewId`, `NoticeId`, `AddedAt` |
| `Comment` | `Id`, `RiskReviewId`, `ReviewNoticeId?`, `AuthorId`, `Body`, `IsInternal`, `CreatedAt` |
| `Notification` | `Id`, `UserId`, `RiskReviewId`, `Message`, `CreatedAt`, `IsRead` |
| `ActivityLog` | `Id`, `UserId`, `Action` (an `ActivityAction`), `RiskReviewId?`, `Details?`, `CreatedAt` |

Things worth knowing before you build on it:

- `Notice` mirrors the dataset columns and nothing else. `RecallNumber` is **not** unique — 33 recalls
  appear twice, under two different product codes. The unique key is `(RecallNumber, ProductCode)`,
  which is indexed as such; `RecallNumber` alone has its own non-unique index for search.
- A `Comment` with no `ReviewNoticeId` is a comment on the review as a whole; with one, it is a
  comment on a single notice inside that review. When a comment has a `ReviewNoticeId`, that
  `ReviewNotice` must belong to the same `RiskReviewId`. Set both from the same review in code; the
  database does not enforce this.
- `ReviewNotice` has a unique index on `(RiskReviewId, NoticeId)`, so a notice cannot be added to the
  same review twice.
- Deleting a `RiskReview` cascades to its `ReviewNotice`, `Comment` and `Notification` rows, and
  nulls the `RiskReviewId` on its `ActivityLog` rows. Users and notices are never deleted by a
  cascade — those relationships are restricted.

## Area ownership

One folder or area per feature. Employee and customer features are plain controllers; the admin
features live in the `Admin` MVC area. Every controller carries
`[Authorize(Roles = ...)]`, and every `Index` view is a heading and nothing more until its owner
builds it out.

| Feature | Controller | Role | Owner | Also works here |
|---|---|---|---|---|
| Search | `Controllers/SearchController.cs` | `Employee` | Aman: E1 search and filters | Abdullah: E2 sorting |
| Reviews | `Controllers/ReviewsController.cs` | `Employee` | Aman: E3 create a review and add notices | Abdullah: E4 comments, Josef: E5 sharing |
| Shared reviews | `Controllers/SharedReviewsController.cs` | `Customer` | Josef: C1 the list, C2 viewing a review and the PDF | Aman: C3 customer comments |
| Notifications | `Controllers/NotificationsController.cs` | `Customer` | Abdullah: C4 | |
| Notices | `Controllers/NoticesController.cs` | any signed-in role | Veer: A4, the FDA link for a notice | |
| Admin users | `Areas/Admin/Controllers/UsersController.cs` | `Admin` | Vrunda | Veer: A3 deactivation |
| Admin organisations | `Areas/Admin/Controllers/OrganisationsController.cs` | `Admin` | Vrunda | |
| Admin dataset | `Areas/Admin/Controllers/DatasetController.cs` | `Admin` | Veer: A4 import and refresh the dataset | |
| Admin activity log | `Areas/Admin/Controllers/ActivityLogController.cs` | `Admin` | Veer: A5 activity log | |
| Public pages | `Controllers/HomeController.cs` and `Areas/Identity/` | anyone, signed out | Veer: landing, log in, lockout, access denied | |

After signing in, each role lands on its own page — `HomeController.Index` redirects `Employee` to
Search, `Customer` to Shared reviews and `Admin` to Admin users. The shared layout shows only the
signed-in role's links.

## Working in your area

Your area is one controller plus one views folder, owned by whoever is named for it in the table
above. Work inside your own.

| Area | Controller | Views |
|---|---|---|
| Search | `Controllers/SearchController.cs` | `Views/Search/` |
| Reviews | `Controllers/ReviewsController.cs` | `Views/Reviews/` |
| Shared reviews | `Controllers/SharedReviewsController.cs` | `Views/SharedReviews/` |
| Notifications | `Controllers/NotificationsController.cs` | `Views/Notifications/` |
| Notices | `Controllers/NoticesController.cs` | `Views/Notices/` |
| Admin users | `Areas/Admin/Controllers/UsersController.cs` | `Areas/Admin/Views/Users/` |
| Admin organisations | `Areas/Admin/Controllers/OrganisationsController.cs` | `Areas/Admin/Views/Organisations/` |
| Admin dataset | `Areas/Admin/Controllers/DatasetController.cs` | `Areas/Admin/Views/Dataset/` |
| Admin activity log | `Areas/Admin/Controllers/ActivityLogController.cs` | `Areas/Admin/Views/ActivityLog/` |
| Public pages | `Controllers/HomeController.cs` | `Views/Home/`, `Areas/Identity/Pages/` |

### Areas connect through the database

Areas do not call each other's code. One page writes data, another page reads it, and both go
through the entities in [Domain model](#domain-model).

For example, sharing a review sets `RiskReview.OrganisationId` and `SharedAt`. Shared reviews then
lists the reviews whose `OrganisationId` matches the signed-in customer's
`ApplicationUser.OrganisationId`. Two areas, two owners, no shared code between them — just the
`RiskReview` row.

Build it that way even when calling the other controller looks quicker. It keeps the two areas
independent, so your work doesn't break when the other owner changes their page.

### Cross-area links

A link between areas is anything in your views or actions that points at someone else's action —
for example an "Add to review" button on Search that posts to a Reviews action.

Agree it with the other area's owner first, then add a row here. The point of the table is that the
owner of the receiving action knows it exists, so they don't rename it or change what it takes
without telling you.

| From area | To area | Action (controller and action) | What it receives | Agreed by |
|---|---|---|---|---|
| Any page showing a notice | Notices | `NoticesController.FdaPage` | a recall number in the URL, `/Notices/FdaPage/{recallNumber}` | Josef, for Shared reviews (OK'd on PR #28) |

### Shared files

These are touched by everyone, so they're where our conflicts will come from. Keep your changes to
them as small as you can, and list the ones you changed in your pull request so the reviewer looks
at them properly.

- `Views/Shared/_Layout.cshtml` — navigation
- `Program.cs` — DI registrations and middleware
- `Data/ApplicationDbContext.cs`
- `Data/Migrations/`
- `Data/DevDataSeeder.cs`
- `tests/ANDtr.Tests/WebAppFactory.cs` and `tests/ANDtr.Tests/AuthorizationTests.cs` — every new
  controller needs a route adding here, see [Testing](#testing)

### When you need data an area hasn't built yet

Your page may need rows that only someone else's unbuilt feature would create. Don't build their
feature to get at them. Either add the rows to `DevDataSeeder`, or put them straight into
`src/ANDtr.Web/app.db` with the SQLite Viewer extension. `DevDataSeeder` is a shared file, so keep
seeder additions small and mention them in your pull request.

### The one rule

Never change files in another person's area without their agreement.

## Logging activity

The Admin activity log (A5) shows rows from the `ActivityLogs` table. To log something from your
area, take `ActivityLogger` in your constructor and call it after your own save:

```csharp
await _db.SaveChangesAsync();
await _activity.LogAsync(userId, ActivityAction.Shared, review.Id, details: organisation.Name);
```

`userId` is whoever did it. The review id and `details` are optional. Details is the short bit of
text the log page shows under the action, and anything over 500 characters gets cut.

If the log row has to go in the same save as your own changes, call `Add` instead and save once
yourself. A3 and A4 do it that way.

| Value | Story | Details |
|---|---|---|
| `Shared` | E5, Josef | the organisation name |
| `Viewed` | C2, Josef: a customer opens a shared review, once per page load | |
| `CommentedInternal`, `CommentedCustomerVisible` | E4, Abdullah: pick by `IsInternal` | |
| `CommentedCustomerVisible` | C3, Aman: customer comments | |
| `Reassigned` | A6, Vrunda | `to new.owner@...` |
| `DatasetRefreshed` | A4, Veer | file name and counts |
| `UserDeactivated`, `UserReactivated` | A3, Veer | the user's email |
| `Other` | nobody | only for old rows from before the fixed set |

Values are stored by name, so don't rename one. The rows already saved under the old name would stop
matching. Adding a value is fine and needs no migration, but the page shows it as "Other" until it
has a label in `ActivityLogReader`, so ask Veer to add it.

## Testing

- Tests live in `tests/ANDtr.Tests` and use xUnit. Name them `Method_Scenario_ExpectedResult`.
- Database tests use in-memory SQLite (`DataSource=:memory:`, keeping the connection open), not the
  EF InMemory provider. `DevDataSeederTests` is the example to copy.
- Integration tests built on `WebApplicationFactory` **must** call `builder.UseEnvironment("Testing")`.
  The factory defaults to Development, which would run the dev seeder against a real database.
  `WebAppFactory` already does this and signs in through the real Identity login form, so
  `AuthorizationTests` exercises the actual cookie and role pipeline. Add a route there whenever you
  add a controller.
- New features need tests, and CI has to be green before anything merges.

## Coding conventions

- Follow `.editorconfig`: file-scoped namespaces, `_camelCase` private fields, PascalCase public
  members, `I` prefix on interfaces, `Async` suffix on async methods, LF line endings.
- Nullable reference types are enabled. Fix the warnings rather than suppressing them.
- Use the async EF Core calls (`ToListAsync`, `SaveChangesAsync`) in controllers and services.
- Keep controllers thin. Query and business logic belongs in services registered with DI.
- No real secrets in code or in committed config — use `dotnet user-secrets`. The one deliberate
  exception is the three `Seed:*` demo logins in `appsettings.Development.json`: they are throwaway
  local-development credentials that teammates and the markers need from a fresh clone. Nothing else
  goes in there.
- Give migrations descriptive names — `AddFindingComments`, not `Update1`.
- Never commit a `*.db` file.
- Give each class a short comment saying what it's for, and put a brief comment above each
  section of a method. No commented-out code.

## Branch workflow

`main` is always buildable, and **nobody pushes to it directly**.

- One branch per piece of work: `feature/<short-name>`, `fix/<short-name>` or `chore/<short-name>`.
- Open a pull request. At least one teammate reviews it, and CI has to pass, before it merges.
- Pull requests are squash-merged, so everything in a PR lands on `main` as one commit. Keep each PR
  to one person's work.
- Don't open a PR containing someone else's commits, since squashing would credit them only as a
  co-author.
- Write the PR title as the commit message it is about to become: specific and clear, so `main`'s
  history reads well on its own.
- Delete your local branch after your PR merges with `git branch -D <name>`. A squash merge creates a
  new commit, so `git branch -d` does not see the branch as merged and refuses to delete it.
- Keep commits small and focused, and write your own — individual contributions are assessed from
  the git history. Prefix messages with `feat:`, `fix:`, `chore:`, `docs:`, `test:` or `ci:`.
- Pull `main` and rebase or merge before opening a pull request, so conflicts stay small. Migrations
  conflict easily — tell the team before you add one.
- Add a migration on your own feature branch, one per branch, and merge it before the next one goes in.

## Commands

Run these from the repository root.

```bash
dotnet tool restore                                   # installs dotnet-ef from .config/dotnet-tools.json
dotnet build
dotnet test
dotnet run --project src/ANDtr.Web                    # http://localhost:5156
dotnet ef migrations add <Name> --project src/ANDtr.Web
dotnet ef database update --project src/ANDtr.Web     # optional: the dev seeder migrates on startup
```

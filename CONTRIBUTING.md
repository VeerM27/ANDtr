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
src/ANDtr.Web/          MVC app (Controllers/, Views/, Models/, Data/, Areas/Identity/)
  Data/ApplicationDbContext.cs
  Data/Migrations/      EF Core migrations
  Data/Roles.cs         Role name constants
  Data/DevDataSeeder.cs Development-only roles + test users
tests/ANDtr.Tests/      xUnit tests
.config/dotnet-tools.json   local tools (dotnet-ef)
data/private/           client dataset - git-ignored, never commit
```

## Roles and permissions

| Role | Can |
|---|---|
| `Employee` | search notices, select notices for a risk review, comment, create findings, share findings with customers |
| `Customer` | view findings shared with them, add comments; nothing else |

Three rules, and the third is the one that bites:

- Use the constants in `Roles` (`Roles.Employee`, `Roles.Customer`) rather than string literals.
- Enforce access on the server with `[Authorize(Roles = Roles.Employee)]`, or with a policy. Hiding
  a button in a view is not access control.
- A customer must only ever see findings shared with *their* account. Check ownership in the query
  itself — the role check alone lets one customer read another customer's findings.

## Identity setup and dev seeding

`Program.cs` registers Identity with `.AddRoles<IdentityRole>()`.

`DevDataSeeder` runs **only when the environment is Development**. It applies migrations, creates
the `Employee` and `Customer` roles, and creates one test user per role.

Test user credentials come from `dotnet user-secrets` — never from code, never from committed
config:

```bash
dotnet user-secrets --project src/ANDtr.Web set "Seed:Employee:Email" "employee@andtr.local"
dotnet user-secrets --project src/ANDtr.Web set "Seed:Employee:Password" "<password>"
dotnet user-secrets --project src/ANDtr.Web set "Seed:Customer:Email" "customer@andtr.local"
dotnet user-secrets --project src/ANDtr.Web set "Seed:Customer:Password" "<password>"
```

If a secret is missing, or Identity rejects the password (minimum 6 characters, with an uppercase
letter, a lowercase letter, a digit and a symbol), the seeder logs a warning and skips that user.
Startup never fails because of seeding. Seeded users get `EmailConfirmed = true`, because
`RequireConfirmedAccount` is on.

## Testing

- Tests live in `tests/ANDtr.Tests` and use xUnit. Name them `Method_Scenario_ExpectedResult`.
- Database tests use in-memory SQLite (`DataSource=:memory:`, keeping the connection open), not the
  EF InMemory provider. `DevDataSeederTests` is the example to copy.
- Integration tests built on `WebApplicationFactory` **must** call `builder.UseEnvironment("Testing")`.
  The factory defaults to Development, which would run the dev seeder against a real database.
- New features need tests, and CI has to be green before anything merges.

## Coding conventions

- Follow `.editorconfig`: file-scoped namespaces, `_camelCase` private fields, PascalCase public
  members, `I` prefix on interfaces, `Async` suffix on async methods, LF line endings.
- Nullable reference types are enabled. Fix the warnings rather than suppressing them.
- Use the async EF Core calls (`ToListAsync`, `SaveChangesAsync`) in controllers and services.
- Keep controllers thin. Query and business logic belongs in services registered with DI.
- No secrets in code or in committed config. `appsettings.Development.json` is committed and must
  stay secret-free; use `dotnet user-secrets`.
- Give migrations descriptive names — `AddFindingComments`, not `Update1`.
- Never commit the client dataset or any `*.db` file.

## Branch workflow

`main` is always buildable, and **nobody pushes to it directly**.

- One branch per piece of work: `feature/<short-name>`, `fix/<short-name>` or `chore/<short-name>`.
- Open a pull request. At least one teammate reviews it, and CI has to pass, before it merges.
- Keep commits small and focused, and write your own — individual contributions are assessed from
  the git history. Prefix messages with `feat:`, `fix:`, `chore:`, `docs:`, `test:` or `ci:`.
- Pull `main` and rebase or merge before opening a pull request, so conflicts stay small. Migrations
  conflict easily — tell the team before you add one.

## Commands

Run these from the repository root.

```bash
dotnet tool restore                                   # installs dotnet-ef from .config/dotnet-tools.json
dotnet build
dotnet test
dotnet run --project src/ANDtr.Web                    # https://localhost:7095
dotnet ef migrations add <Name> --project src/ANDtr.Web
dotnet ef database update --project src/ANDtr.Web     # optional: the dev seeder migrates on startup
```

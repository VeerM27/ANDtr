# ANDtr

A web app for ANDtr staff to search medical device recall notices, collect the relevant ones into risk reviews and share their findings with customers.

## What you need

The [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). Works on Windows, macOS and Linux.

## Running it

From the folder with `ANDtr.sln` in it:

```bash
dotnet tool restore
dotnet run --project src/ANDtr.Web
```

Then open <http://localhost:5156>.

The first run creates the database (`src/ANDtr.Web/app.db`) and imports the 616 notices from `data/FDAdataset.xlsx`. There's nothing else to set up.

## Demo logins

All three use the password `ANDtr-Demo1!`.

| Role | Email | Lands on |
|---|---|---|
| Employee | `employee@andtr.local` | Search |
| Customer | `customer@andtr.local` | Shared reviews |
| Admin | `admin@andtr.local` | Users |

Five wrong passwords in a row locks the account for 5 minutes.

## Starting again

Stop the app, delete `src/ANDtr.Web/app.db` and run it again. You get a fresh database with the dataset and logins back.

## Tests

```bash
dotnet test
```

Setting up as a team member (VS Code, git, workflow) is in [SETUP.md](SETUP.md).

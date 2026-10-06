# Setup (about 10 minutes)

If any command below says "command not found", see
[Troubleshooting: command not found](#troubleshooting-command-not-found) at the bottom.

## 1. Install tools

- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0) — any 10.0.x. Check: `dotnet --list-sdks`
- [Visual Studio Code](https://code.visualstudio.com/)
- Git

## 2. Clone and set your git identity

```bash
git clone https://github.com/VeerM27/ANDtr.git
cd ANDtr
git config user.name "Your Name"
git config user.email "you@example.com"   # must be an email on your GitHub account
```

Use the same email as your GitHub account, or your commits won't be credited to you.

## 3. Open in VS Code

```bash
code .
```

Accept the prompt to install the **recommended extensions** (C# Dev Kit, GitLens, Error Lens, SQLite Viewer, and others). You can also find them under Extensions → *Recommended*.

## 4. Restore, build, test

```bash
dotnet tool restore
dotnet build
dotnet test
```

All three should finish with 0 errors, and all tests should pass.

## 5. Add the dataset

Put the client dataset in `data/private/` at the repo root. Git ignores this folder, so never move the dataset anywhere else in the repo.

The app expects `data/private/FDAdataset.xlsx`. If yours sits elsewhere, point at it instead:

```bash
dotnet user-secrets --project src/ANDtr.Web set "Seed:DatasetPath" "/absolute/path/to/FDAdataset.xlsx"
```

On the first run in Development the notices are imported from it into the empty `Notices` table — 616 rows. Later runs skip the import because the table is no longer empty. If the file is missing the console says so and the app still starts, just with no notices.

## 6. Run

```bash
dotnet run --project src/ANDtr.Web
```

Open <http://localhost:5156>. On first run the app creates `app.db`, the three roles, the three shared logins, one test customer organisation, and imports the dataset.

### Shared logins

Everyone on the team uses the same three accounts. They come from
`src/ANDtr.Web/appsettings.Development.json`, which is committed, so there is nothing to set up.

| Role | Email | Password |
|---|---|---|
| Employee | `employee@andtr.local` | `ANDtr-Demo1!` |
| Customer | `customer@andtr.local` | `ANDtr-Demo1!` |
| Admin | `admin@andtr.local` | `ANDtr-Demo1!` |

These are demo credentials for local development only. They are deliberately in the repo so a fresh
clone just works. Real secrets never go in committed config — those go in `dotnet user-secrets`.

Log in as each user. Each one lands on its own page and sees only its own navigation: the employee on Search, the customer on Shared reviews, the admin on Users.

If the console shows `Skipping Employee test user`, `Skipping Customer test user` or
`Skipping Admin test user`, the `Seed` keys are missing from `appsettings.Development.json`.

### Running over HTTPS instead

The default profile is HTTP, so you don't need a development certificate. If you want HTTPS:

```bash
dotnet dev-certs https --trust
dotnet run --launch-profile https --project src/ANDtr.Web
```

Then open <https://localhost:7095>.

On the default HTTP profile the console logs `Failed to determine the https port for redirect.`
once. That's expected and harmless: there's no HTTPS port to redirect to, so requests are served
over HTTP and logging in works normally.

## 7. Switching to the shared logins

Only if you set your own seed passwords in user-secrets before we moved to the shared ones. The
seeder only creates users that don't exist yet, so your old password would otherwise stick:

```bash
dotnet user-secrets clear --project src/ANDtr.Web
rm src/ANDtr.Web/app.db
dotnet run --project src/ANDtr.Web
```

Deleting `app.db` also means the dataset is imported again, which takes a few seconds. If you had
`Seed:DatasetPath` set, `clear` removes it too, so set it again after.

## 8. Workflow

Never push to `main`. For each piece of work:

```bash
git switch main && git pull
git switch -c feature/<short-name>
# ...commit small changes...
git push -u origin feature/<short-name>
```

Then open a pull request on GitHub. It needs one review and a green CI run before merging.

Full conventions are in [CONTRIBUTING.md](CONTRIBUTING.md).

## Troubleshooting: command not found

Two things fix most of these, whatever the tool:

- **Reopen your terminal.** An installer adds the tool to your PATH, but an already-open shell
  doesn't pick that up.
- **Quit VS Code and reopen it** if the problem is in its integrated terminal, for the same reason.

### `dotnet`

Check: `dotnet --version`, then `dotnet --list-sdks` (you need a 10.0.x entry).

- **macOS:** `brew install --cask dotnet-sdk`, or the installer from the
  [.NET 10 download page](https://dotnet.microsoft.com/download/dotnet/10.0).
- **Windows:** `winget install Microsoft.DotNet.SDK.10`, or the same download page.

Installed but not found: the macOS installer puts it in `/usr/local/share/dotnet` and Homebrew
symlinks `/opt/homebrew/bin/dotnet` to it, so check one of those is on your PATH.

If `dotnet --version` works but `dotnet build` complains about the SDK version, it's `global.json`
pinning 10.0.100 with `latestFeature` roll-forward: any 10.0.x works, 9.x doesn't.

### `git`

Check: `git --version`.

- **macOS:** comes with the Xcode Command Line Tools — `xcode-select --install`. Or
  `brew install git` for a newer one.
- **Windows:** `winget install Git.Git`, or
  [git-scm.com/download/win](https://git-scm.com/download/win).

### `code`

Check: `code --version`.

- **macOS:** installing VS Code doesn't add `code` to your PATH. Open VS Code, press
  <kbd>Cmd</kbd>+<kbd>Shift</kbd>+<kbd>P</kbd>, and run
  **Shell Command: Install 'code' command in PATH**. Install VS Code itself with
  `brew install --cask visual-studio-code` or from
  [code.visualstudio.com](https://code.visualstudio.com/).
- **Windows:** `winget install Microsoft.VisualStudioCode`. The installer adds `code` to PATH, so
  reopen your terminal afterwards.

You can always open the folder from VS Code itself instead: **File → Open Folder**.

### `dotnet ef`

Check: `dotnet ef --version` (expect 10.0.12).

There's nothing to install. It's a repo-local tool pinned in `.config/dotnet-tools.json`, so:

```bash
dotnet tool restore
```

Two gotchas: run it from the repo root, and `dotnet ef` only resolves from inside the repo, so it
won't work in an unrelated folder. Same on macOS and Windows.

### `sqlite3` (optional)

Only needed if you want to poke at `app.db` from a terminal. Check: `sqlite3 --version`.

- **macOS:** already there. Homebrew's `sqlite` formula is keg-only, so `brew install sqlite` does
  *not* put `sqlite3` on your PATH — use the one macOS ships.
- **Windows:** `winget install SQLite.SQLite`, or the tools zip from
  [sqlite.org/download.html](https://sqlite.org/download.html).

Easier either way: the **SQLite Viewer** extension is in our recommended extensions, so you can open
`src/ANDtr.Web/app.db` straight from VS Code.

### HTTPS certificate warning

Only applies if you run the `https` profile. If the browser warns the connection isn't private, or
the app refuses to start on HTTPS:

```bash
dotnet dev-certs https --trust
```

On macOS it asks for your login keychain password. Restart the browser afterwards. If you'd rather
skip it, the default `dotnet run` uses HTTP on <http://localhost:5156>.

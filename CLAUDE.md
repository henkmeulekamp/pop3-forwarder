# CLAUDE.md — pop3-forwarder

## Project Overview

`pop3-forwarder` is a minimal .NET 10.0 background service that polls a POP3 inbox and forwards each message via SMTP. It was built to replace Gmail's POP3 access after Google deprecated it in January 2026. The application runs as a single Docker container and is deployed on ARM64/x86_64.

---

## Repository Structure

```
pop3-forwarder/              # Root
├── pop3-forwarder/          # Main .NET project
│   ├── Program.cs                # Host setup, DI registration, DB init
│   ├── EmailForwarderService.cs  # POP3 poll + forward loop
│   ├── SpamRepository.cs         # SQLite CRUD for spam records
│   ├── WeeklyDigestService.cs    # Sends Sunday 10am spam digest email
│   ├── MonthlyCleanupService.cs  # Deletes records >30d on 1st of month
│   ├── appsettings.json          # Config template / defaults
│   └── pop3-forwarder.csproj
├── data/                    # Runtime volume mount — SQLite DB lives here (gitignored)
├── .github/
│   ├── workflows/
│   │   ├── build.yml        # x86_64 CI/CD (push to main → Docker Hub)
│   │   └── build-arm64.yml  # ARM64 build (manual dispatch)
│   └── dependabot.yml       # Weekly dep bumps for NuGet, Actions, Docker
├── README.md                # Setup guide and configuration reference
├── Dockerfile               # Multi-stage: sdk:10.0 → dhi.io/dotnet:10-alpine3.22
├── docker-compose.yml       # Local dev / deployment
├── pop3-forwarder.slnx      # Solution file
├── .gitignore
├── .vscode/settings.json    # dotnet.defaultSolution
└── CLAUDE.md                # This file — AI-assistant codebase guide
```

---

## Technology Stack

| Layer | Technology |
|---|---|
| Language | C# 10+ (implicit usings, nullable enabled) |
| Runtime | .NET 10.0 |
| Email protocols | MailKit 4.18.2 (POP3 + SMTP) |
| DI / Hosting | Microsoft.Extensions.Hosting 10.0.15 |
| Configuration | Microsoft.Extensions.Configuration (JSON + env vars) |
| Logging | Microsoft.Extensions.Logging (console, simple formatter) |
| Spam check | Postmark HTTP API (spamcheck.postmarkapp.com) |
| Spam storage | SQLite via Microsoft.Data.Sqlite 9.0.6 |
| Scheduling | Cronos 0.9.0 (cron expression → precise `Task.Delay`) |
| Container base | dhi.io/dotnet:10-alpine3.22 (hardened, low CVE score) |

---

## Architecture

The application follows the standard .NET hosted-service pattern:

```
Program.cs
  └─ IHostBuilder
       ├─ SpamRepository (singleton) — initialized before services start
       ├─ EmailForwarderService (BackgroundService)
       │    ├─ ExecuteAsync()         – 60-second polling loop
       │    ├─ ForwardEmailsAsync()   – POP3 connect → fetch → spam check → forward → delete
       │    ├─ StoreSpamAsync()       – saves spam record + gzipped body to SQLite
       │    ├─ CheckSpamScoreAsync()  – HTTP POST to Postmark spam API
       │    └─ SendEmailViaSmtpAsync() – SMTP connect → build → send
       ├─ WeeklyDigestService (BackgroundService)
       │    └─ Cronos schedule: Sunday 10:00 local → queries DB → sends HTML email
       └─ MonthlyCleanupService (BackgroundService)
            └─ Cronos schedule: 1st of month 03:00 local → deletes records >30 days old
```

**Key design decisions:**
- POP3 messages are **only deleted after a successful SMTP send** — prevents message loss.
- Spam-check failures are **silently ignored** (score defaults to 0) so email never stalls.
- Malformed `From:` addresses are caught and logged; forwarding continues with a fallback sender.
- All I/O is `async/await`; no blocking calls.
- Scheduled services use **Cronos**: calculate the exact next occurrence, `Task.Delay` until then — no polling loop.
- Spam bodies are stored **gzip-compressed** as BLOBs; not searchable, just archived efficiently.

---

## Configuration

Settings are loaded in this priority order (highest first):
1. Environment variables (double-underscore separator: `Pop3Settings__Host`)
2. `appsettings.json` (ships with defaults, mounted in container)

### Required environment variables

```
Pop3Settings__Host
Pop3Settings__Username
Pop3Settings__Password

SmtpSettings__Username
SmtpSettings__Password
SmtpSettings__ForwardTo
```

### Optional variables with defaults

```
Pop3Settings__Port                       = 995
Pop3Settings__UseSsl                     = true
Pop3Settings__CheckCertificateRevocation = false
Pop3Settings__DeleteSpam                 = false

SmtpSettings__Host                       = smtp.gmail.com
SmtpSettings__Port                       = 465
SmtpSettings__UseSsl                     = true
SmtpSettings__CheckCertificateRevocation = false
SmtpSettings__DigestTo                   =        (empty = digest disabled)

Logging__LogLevel__Default               = Information
Logging__LogLevel__Microsoft             = Warning

DataSettings__Path                       = /data
```

Mount `/data` as a Docker volume to persist the SQLite database across container restarts.

---

## Development Workflow

### Build locally

```bash
cd pop3-forwarder
dotnet build
dotnet run
```

### Run with Docker Compose

```bash
# Edit docker-compose.yml with real credentials first
docker compose up --build
```

### Build Docker images manually

```bash
# x86_64
docker build -t pop3-forwarder:dev .

# ARM64 (cross-compile)
docker buildx build --platform linux/arm64 -t pop3-forwarder:arm64 .
```

### Restore / update dependencies

```bash
dotnet restore
# Dependabot opens PRs weekly; merge those to update packages
```

---

## CI/CD

| Workflow | Trigger | Action |
|---|---|---|
| `build.yml` | Push to `main`, PRs | Build only on PRs; build + push x86_64 image on `main` |
| `build-arm64.yml` | Manual `workflow_dispatch` | Build + push ARM64 image |

Both workflows skip when only `readme.md` changes. Images are tagged with `${GITHUB_SHA}` and an architecture tag (`x86_64` / `arm64`). Dependabot PRs are excluded from the push step.

Registries used: Docker Hub (`henkmeulekamp/pop3-forwarding`) and a secondary `dgu` registry.

---

## Code Conventions

- **Namespaces:** File-scoped (`namespace pop3_forwarder;`)
- **Nullable:** Enabled — handle `null` explicitly; use `?` and null-coalescing where appropriate
- **Private fields:** `_camelCase` prefix (e.g. `_logger`, `_configuration`, `_httpClient`)
- **Methods:** PascalCase, async methods end with `Async`
- **Error handling:** Catch specific exceptions, log with `_logger`, do not swallow errors that affect message integrity
- **No tests exist** — if adding tests, use xUnit and mock MailKit interfaces

---

## Key Files to Understand First

1. `pop3-forwarder/EmailForwarderService.cs` — POP3 polling and forwarding logic
2. `pop3-forwarder/SpamRepository.cs` — SQLite schema and all DB access
3. `pop3-forwarder/WeeklyDigestService.cs` — digest scheduling and HTML email generation
4. `pop3-forwarder/MonthlyCleanupService.cs` — scheduled purge of old spam records
5. `pop3-forwarder/appsettings.json` — shows every configurable option and its default
6. `Dockerfile` — understand the two-stage build and hardened runtime image
7. `.github/workflows/build.yml` — the main CI/CD pipeline

---

## Spam Filtering

The service calls `https://spamcheck.postmarkapp.com/filter` with the raw email body. If the returned score is **>= 4.0**, the message is treated as spam:
- **Always:** stored in the SQLite database (body gzip-compressed)
- If `Pop3Settings__DeleteSpam = true` → also deleted from POP3
- If `Pop3Settings__DeleteSpam = false` (default) → left on POP3, only stored in DB

Any HTTP error from the spam API causes a fallback to score `0.0` (not spam), so the forwarder never blocks legitimate email due to an external service outage.

---

## Scheduled Services

Both scheduled services use **Cronos** to calculate the exact next occurrence of their cron expression, then sleep with `Task.Delay` until that moment. No polling loop — the service wakes up precisely when needed and immediately recalculates the next time after each run.

| Service | Cron | Behaviour |
|---|---|---|
| `WeeklyDigestService` | `0 10 * * 0` | Every Sunday 10:00 **local time** — queries last 7 days of spam, sends HTML email |
| `MonthlyCleanupService` | `0 3 1 * *` | 1st of every month 03:00 **local time** — deletes records older than 30 days |

The digest email is only sent if `SmtpSettings:DigestTo` is set **and** there is at least one spam record in the past 7 days. Leave `DigestTo` empty (the default) to disable the digest entirely — the service still runs but exits its fire immediately.

---

## SQLite Schema

```sql
CREATE TABLE SpamEmails (
    Id         INTEGER PRIMARY KEY AUTOINCREMENT,
    ReceivedAt TEXT    NOT NULL,   -- ISO-8601 UTC
    FromEmail  TEXT,
    FromName   TEXT,
    ToEmail    TEXT,
    Subject    TEXT,               -- full subject stored; truncated to 100 chars in digest display only
    SpamScore  REAL    NOT NULL,
    BodyGzip   BLOB    NOT NULL    -- gzip-compressed raw message string (UTF-8)
);
```

Index on `ReceivedAt` for efficient range queries. Bodies are stored compressed and not indexed — retrieval-only, not searchable.

---

## Dockerfile Constraints — dhi.io has NO shell

**This is the most important thing to know when editing the Dockerfile.**

The runtime image `dhi.io/dotnet:10-alpine3.22` is a hardened, shell-stripped Alpine image. **`/bin/sh` does not exist** in the runtime stage. This means:

- **`RUN` instructions are forbidden in the runtime stage** — there is no shell to execute them. Any `RUN` will fail at build time with `exec: "/bin/sh": stat /bin/sh: no such file or directory`.
- **Shell-form `ENTRYPOINT`** (`ENTRYPOINT dotnet foo.dll`) is forbidden — it invokes `/bin/sh -c`. Always use **exec form**: `ENTRYPOINT ["dotnet", "foo.dll"]`.
- **Shell scripts (`*.sh`) cannot run** in the runtime stage — there is no shell to interpret them.
- `groupadd`, `useradd`, `chmod`, `chown`, `mkdir` etc. **must all go in the build stage** (`FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build`), which is Debian-based and has a full shell. Note: **not** `addgroup`/`adduser` — those are Alpine commands; the SDK image uses Debian's `groupadd`/`useradd`.

### How the user/group and /data directory are set up

All setup that requires a shell is done in the SDK build stage:

```dockerfile
FROM mcr.microsoft.com/dotnet/sdk:10.0 AS build
...
RUN groupadd --gid 10001 appgroup \
    && useradd --uid 10001 --system --no-create-home --gid appgroup appuser \
    && mkdir /datadir

FROM dhi.io/dotnet:10-alpine3.22
# Copy user/group definitions so USER can reference by name
COPY --from=build /etc/passwd /etc/passwd
COPY --from=build /etc/group /etc/group
...
COPY --from=build --chown=10001:10001 /datadir /data
USER 10001
ENTRYPOINT ["dotnet", "pop3-forwarder.dll"]
```

Do **not** add `RUN`, shell-form `ENTRYPOINT`, or shell scripts to the runtime stage.

---

## Security Notes

- Credentials are passed exclusively via environment variables — never commit real values to `appsettings.json`
- The runtime Docker image (`dhi.io/dotnet:10-alpine3.22`) is a hardened image chosen to minimise CVE exposure
- SSL/TLS is enabled by default for both POP3 (port 995) and SMTP (port 465)
- Certificate revocation checking is **disabled by default** for flexibility with self-signed certs; enable with `CheckCertificateRevocation = true` when connecting to public servers

---

## Common Tasks

### Add a new configuration option

1. Add the field to `appsettings.json`
2. Read it from `IConfiguration` in the relevant service (`EmailForwarderService.cs` for POP3/SMTP settings, `SpamRepository.cs` for data settings)
3. Document the new env-var in `readme.md` and this file

### Change the polling interval

Edit the `Task.Delay(TimeSpan.FromMinutes(1), stoppingToken)` call in `EmailForwarderService.cs:ExecuteAsync`.

### Change the spam threshold

Edit the constant comparison `spamScore >= 4.0` in `CheckSpamScoreAsync`.

### Update .NET / package versions

Dependabot handles weekly bumps automatically. To bump manually:
```bash
dotnet add package MailKit --version <new-version>
```
Update `Dockerfile` `FROM` tags to match the new SDK/runtime version.

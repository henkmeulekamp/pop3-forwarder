# pop3-forwarder

A .NET 10 background service that polls a POP3 mailbox, runs spam detection, forwards legitimate email via SMTP, stores spam in a local SQLite database, and sends a weekly digest of flagged messages.

## Features

- POP3 polling on a configurable interval
- Spam scoring via Postmark SpamCheck API
- Forwards non-spam to a configurable address
- Stores spam locally in SQLite (gzip-compressed bodies)
- Weekly digest email every Sunday at 10:00 (opt-in)
- Monthly cleanup of records older than 30 days (1st of month, 03:00)
- Runs as a non-root user inside the container

## Quick start

```sh
docker run -d \
  -e Pop3Settings__Host=mail.example.com \
  -e Pop3Settings__Username=inbox@example.com \
  -e Pop3Settings__Password=secret \
  -e SmtpSettings__Host=smtp.example.com \
  -e SmtpSettings__Username=sender@example.com \
  -e SmtpSettings__Password=secret \
  -e SmtpSettings__ForwardTo=me@example.com \
  -v /path/to/data:/data \
  ghcr.io/henkmeulekamp/pop3-forwarder:latest
```

## Configuration

All settings can be supplied as environment variables using double-underscore (`__`) as the section separator.

| Variable | Default | Description |
|---|---|---|
| `Pop3Settings__Host` | — | POP3 server hostname |
| `Pop3Settings__Port` | `995` | POP3 port |
| `Pop3Settings__UseSsl` | `true` | Enable SSL/TLS |
| `Pop3Settings__Username` | — | POP3 login |
| `Pop3Settings__Password` | — | POP3 password |
| `Pop3Settings__PollingIntervalSeconds` | `300` | How often to check for new mail |
| `SmtpSettings__Host` | — | SMTP server hostname |
| `SmtpSettings__Port` | `587` | SMTP port |
| `SmtpSettings__Username` | — | SMTP login |
| `SmtpSettings__Password` | — | SMTP password |
| `SmtpSettings__ForwardTo` | — | Address to forward legitimate mail to |
| `SmtpSettings__DigestTo` | _(empty)_ | Address for the weekly spam digest; leave empty to disable |
| `SpamSettings__Threshold` | `5.0` | Spam score threshold (Postmark scale) |
| `SpamSettings__DeleteSpam` | `true` | Delete spam from POP3 after storing it |
| `SpamSettings__PostmarkApiKey` | — | Postmark SpamCheck API key |
| `DataSettings__Path` | `/data` | Directory for the SQLite database |

## Data volume

The service writes `spam.db` to `DataSettings__Path` (default `/data`). Mount a host directory there to make the database durable across container restarts:

```yaml
# docker-compose.yml
volumes:
  - ./data:/data
```

### Synology NAS — fixing `/data` write permissions

The container runs as a **non-root user (UID 10001)**. When Docker creates the host folder automatically, it is owned by `root`, so the container cannot write to it. You need to change the owner once.

#### Option A — SSH (recommended)

SSH into your Synology as an administrator and run:

```sh
sudo chown 10001 /volume1/docker/pop3/data
```

Adjust the path to match your actual volume and folder. The command only needs to run once; it survives container recreations.

#### Option B — Synology DSM web UI (no SSH required)

1. Open **File Station** in DSM.
2. Navigate to the data folder (e.g. `docker/pop3/data`).
3. Right-click the folder → **Properties** → **Permission** tab.
4. Click **Create** to add a new entry:
   - **User or group**: type the numeric user ID `10001` — if DSM does not resolve it, type it anyway and confirm.
   - **Type**: Allow
   - **Apply to**: This folder, sub-folders and files
   - Tick **Read**, **Write**, **Execute**.
5. Click **Done** → **Apply**.

> **Note:** DSM File Station sometimes cannot assign ownership to an unknown UID via the UI. If the UI rejects UID 10001, use the SSH method instead.

#### Verifying the fix

After setting permissions, restart the container. The startup log should contain:

```
Database initialised at /data/spam.db
```

instead of `SQLite Error 14: unable to open database file`.

## Weekly digest (opt-in)

Set `SmtpSettings__DigestTo` to an email address to enable the digest. Leave it empty (the default) to disable it. The digest lists all emails flagged as spam in the past 7 days with timestamp, sender, recipient, subject (truncated to 100 chars), and spam score.

## Development

```sh
cd pop3-forwarder
dotnet restore
dotnet run
```

Override the data path locally:

```sh
DataSettings__Path=./data dotnet run
```

See [CLAUDE.md](CLAUDE.md) for architecture details, code conventions, and CI/CD notes.

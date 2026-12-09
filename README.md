# Folio — Library Management System

A full-stack library-management project using ASP.NET Core 10, Razor Pages, EF Core and SQL Server, with authenticated borrowing and administrator-controlled catalogue management.

**Release status:** the live demo at https://prathmesh-library.runasp.net/ runs this application in **read-only mode**: a synthetic catalogue to browse, search and filter, with accounts, borrowing and administration switched off. The full-stack mode described below (accounts, borrowing, returns and administration) is verified locally against SQL Server and is not deployed.

## Purpose

Folio connects a browsable catalogue to real borrowing records: users find a book, borrow an available copy and return it, while administrators maintain the catalogue. This is Prathmesh Pawar's personal engineering project, not commercial client work. The demo catalogue is synthetic; no physical books or payments are involved.

## Implemented features

- Public catalogue: title/author search, dedicated author/category/availability filters, bounded pagination and details.
- Registration with a server-assigned User role, BCrypt hashing and credential validation.
- JWT Bearer authentication for API clients; Secure, HttpOnly browser sessions with CSRF protection.
- Admin-only creation, updates, archival and restoration of book copies, checking the current database role.
- Transactional borrowing/returns, 14-day due dates, three active loans per account and private history.
- Conditional inventory updates, optimistic edit versions, foreign keys and unique active-loan constraints.
- Personal dashboard/profile, current/overdue/returned loan views and private reading history.
- Administrator statistics, copy inventory, library-wide loan/return views and user-role management. Self-role changes are denied; concurrent cross-demotion cannot remove every administrator.
- Structured request logs, request IDs, safe errors, authentication rate limits, health/readiness checks.
- Optional read-only evaluation mode disabling account access and all API writes. Reviewed read actions require explicit endpoint metadata; new controller aliases default to denied.

Each Book record represents **one copy**. Grouped title/quantity inventory, reservations, fines and email delivery are not implemented.

## Screenshots and demonstration

These are captures of the running local application using synthetic data.

![Folio overview](docs/screenshots/overview-desktop.png)

[Mobile catalogue](docs/screenshots/catalogue-mobile.png) · [Borrowing](docs/screenshots/borrowing-desktop.png) · [Administration](docs/screenshots/administration-desktop.png) · [Account](docs/screenshots/account-desktop.png) · [Admin loans](docs/screenshots/admin-loans-desktop.png) · [Mobile user management](docs/screenshots/admin-users-mobile.png) · [Recorded guest tour](docs/demo/guest-tour.webm)

The eight owner-reviewed screenshots show normal mode and are preserved. The recording was refreshed from the real browser run to show the clarified read-only landing page, mobile filters and denied actions. Neither establishes a public deployment.

## Technology

| Area | Verified version / approach |
| --- | --- |
| Language/runtime | C#, .NET 10; SDK 10.0.404 pinned in global.json |
| Web | ASP.NET Core 10.0.15, Razor Pages, same-origin JavaScript/CSS |
| Persistence | EF Core SQL Server 10.0.15; three reviewed migrations |
| Security | JWT Bearer 10.0.15; BCrypt.Net-Next 4.1.0; ASP.NET cookies/antiforgery |
| API documentation | Swashbuckle 6.6.2; Development-only Swagger |
| Backend tests | xUnit 2.9.3, Microsoft.NET.Test.Sdk 17.14.1, SQLite and real SQL Server LocalDB |
| Browser tests | Playwright 1.65.1, axe-core/playwright 4.14.0 |

## Architecture

One deployable modular monolith keeps browser, API and database operations understandable. Razor renders the shell; JavaScript calls the API. Controllers validate requests, LibraryService coordinates lending transactions, and EF Core persists data.

```mermaid
flowchart LR
    Browser[Razor shell and JavaScript] --> HTTPS[HTTPS]
    Client[API client] --> HTTPS
    HTTPS --> Auth[Cookie plus CSRF or JWT Bearer]
    Auth --> Controllers[Controllers and DTO validation]
    Controllers --> Policy[Current Admin policy]
    Controllers --> Service[LibraryService / UserAdministrationService]
    Service --> EF[EF Core]
    EF --> SQL[(SQL Server)]
```

See [architecture](docs/architecture.md), [database design](docs/database-design.md) and [request sequences](docs/sequence.md).

## Authentication and permissions

Registration normalizes emails and hashes passwords; it never accepts a privileged role. Login issues a two-hour JWT or a two-hour browser session. The UI does not store JWTs in local storage. Unsafe cookie requests require an antiforgery header; Bearer requests use token validation.

Catalogue reads are public. Borrowers see their own loans and return their own books. Administrators manage books, view/return library-wide loans and explicitly change other users between User and Admin. Browser sessions are rejected after a stored-role change; promotion requires a new sign-in. Admin bearer permissions also recheck the stored role. Admin access checks the claim and current stored role. This is a shared library, not a multi-tenant product.

Missing/unsafe signing configuration fails startup without displaying the key. The known exposed key is rejected by fingerprint. This does **not** retire it in other applications or erase Git history.

## API overview

| Endpoint | Access / behaviour |
| --- | --- |
| GET /api/catalogue | Public; search, author, category, availableOnly, page, pageSize (1–50) |
| GET /api/catalogue/{id} | Public details; excludes archived books |
| POST /api/auth/register, /api/auth/login | Registration and API JWT login; rate limited |
| GET /api/session, POST /api/session/login, /api/session/logout | Browser session and CSRF flow |
| POST /api/Books, PUT /api/Books/{id} | Admin; update requires version |
| POST /api/Books/{id}/archive, /restore | Admin; eligible copy/current version required |
| GET /api/account | Own identity and loan allowance; no password fields |
| GET /api/loans, POST /api/loans/books/{bookId} | Personal loans (status=all/active/returned/overdue) and borrowing |
| POST /api/loans/{id}/return | Owner or verified Admin |
| GET /api/admin/summary, /api/admin/loans | Verified Admin; loans support status/page |
| GET /api/admin/inventory, /api/admin/users | Verified Admin; paginated copies/accounts |
| PUT /api/admin/users/{id}/role | Verified Admin; role plus expectedRole; no self-edit |
| GET /health, /ready | Liveness and database/schema readiness |

Original authenticated GET /api/Books remains, bounded to 50 records. New clients should use the paginated catalogue. Validation failures return 400; missing credentials 401; denied permissions 403; unavailable/stale inventory 409. Read-only evaluation mode rejects account/private API access and writes with 403.

## Getting started

Prerequisites: .NET SDK 10.0.404 or a compatible patch allowed by global.json, SQL Server, and a development HTTPS certificate. Windows LocalDB is supported. Python 3.12+ and Node.js 24 are needed only for verification tooling.

After publication approval, clone the repository. Until then, use the reviewed isolated checkout; public main contains the older version.

```powershell
git clone https://github.com/prathmeeesh/library-api.git
cd library-api
dotnet restore LibraryApi.sln
dotnet tool restore
dotnet dev-certs https --trust
pwsh -File scripts/configure-local.ps1
```

The setup script creates a random development-only key in ASP.NET Core User Secrets and configures a dedicated LocalDB database. It replaces this project's previous development signing key, invalidating old development JWTs. User Secrets is convenience storage, not an encrypted production vault. Do not use this script for production.

The EF design-time factory reads the connection string from the process environment without starting the web application. For a fresh, dedicated Windows LocalDB database:

```powershell
$env:ConnectionStrings__Default='Server=(localdb)\MSSQLLocalDB;Database=LibraryApiDevelopment;Integrated Security=true;TrustServerCertificate=true'
dotnet ef database update --project LibraryApi.csproj
$env:Maintenance__AllowChanges='true'
dotnet run --project LibraryApi.csproj --launch-profile https -- --maintenance=seed
Remove-Item Env:Maintenance__AllowChanges
dotnet run --project LibraryApi.csproj --launch-profile https
```

Open https://localhost:7134/; Development Swagger is at https://localhost:7134/swagger. Seeding requires an empty catalogue and creates 14 synthetic books, no accounts/passwords. Review [migration safeguards](docs/database-design.md) before using an existing database.

**Existing Folio workspace:** do not rerun setup, migrations or seeding over `FolioLocalDev`. Its current three migrations, 15 books, two users and two loan records were verified without changes. Counts can change through your own development activity. Both launch profiles now include HTTPS; plain HTTP account requests without a redirect target fail clearly instead of causing a session 500. Secure cookies and CSRF remain enabled.

For a local administrator, register the intended account and run the explicit promote-admin maintenance command with Maintenance__AllowChanges and Maintenance__AdminEmail configured locally. Clear both immediately afterwards. There is no anonymous privilege-assignment endpoint or shared admin password. A current Admin can manage other users through the protected user-management screen; initial bootstrap remains an explicit local maintenance operation.

## Configuration

Production requires an explicit true/false Demo__ReadOnly value and exact AllowedHosts names (no wildcard, scheme or port); unsafe mode/host configuration fails startup. This does not prove SQL TLS or storage permissions.

Names are listed in .env.example; .env files are not loaded automatically. Use User Secrets locally and protected per-site environment variables on the host.

- Jwt__Key, Jwt__Issuer, Jwt__Audience
- ConnectionStrings__Default
- ASPNETCORE_ENVIRONMENT, AllowedHosts
- DataProtection__KeyPath, Demo__ReadOnly
- Maintenance__AllowChanges, Maintenance__AdminEmail (explicit maintenance only)

Deployment requires a new random signing key, TLS-validated database access, exact allowed hosts and an appropriate protected key ring. Never put credentials in tracked JSON, publish profiles, JavaScript or command arguments. See [security](SECURITY.md).

## Verification

Executed locally on 9 December 2026 unless dated otherwise:

| Check | Actual result |
| --- | --- |
| Restore / Release build | Successful; 0 warnings, 0 errors |
| xUnit | **100 passed, 0 failed, 0 skipped** |
| Browser (published output) | **8 passed, 0 failed, 0 skipped**, normal and read-only modes |
| Dependency audits | NuGet and npm: no known vulnerabilities reported |
| Local Windows IIS Express (15 November 2026) | Published output passed x64 ANCM smoke checks |
| Workflow validation (15 November 2026) | actionlint 1.7.12 passed; ShellCheck unavailable |

Backend total: 93 unit/HTTP/configuration cases and seven SQL Server cases. Browser tests use a separate SQL Server database and check restart persistence. Accessibility checks cover sampled pages/interactions, not WCAG certification.

```powershell
dotnet build LibraryApi.sln --configuration Release
$env:LIBRARYAPI_TEST_SQLSERVER='Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true'
dotnet test LibraryApi.sln --configuration Release
```

Without the server variable, SQL Server tests are explicitly skipped. Never use a production server. [Testing instructions](docs/testing.md) cover browser tests, published artifacts and generated evidence.

## CI and hosting

CI restores, builds, runs SQL Server/HTTP tests, audits dependencies, scans candidate source, publishes and runs browser checks. Manual release preparation produces checksums after CI and an environment gate. **Neither workflow deploys; hosting uploads are manual.**

The live demo runs on MonsterASP.NET Free hosting over HTTPS in read-only mode with a synthetic catalogue; it is a non-commercial evaluation demo, not production hosting. Hosting the full-stack mode is a separate decision that has not been made.

## Structure

```text
Controllers/       HTTP contracts and access requirements
DTOs/              Request validation and response records
Configuration/     JWT/database settings and signing-key policy
Security/          Admin handler, safe errors, read-only demo boundary
Services/          Tokens, lending and explicit maintenance commands
Data/ Models/      EF context, design-time factory and domain records
Migrations/        SQL Server schema history
Pages/ wwwroot/    Razor shell, CSS and API-driven browser UI
tests/ e2e/        xUnit, SQL Server and Playwright verification
scripts/ docs/     Local tools, release checks and engineering evidence
```

## Limitations and future work

Only the read-only mode is live; full-stack hosting, a hosted writable database and a production restore are not verified. Normal mode lacks email verification, password recovery, account deletion UI, individual JWT revocation and automatic demo reset. Profile details are read-only; email/password editing is not implemented. Rate limits are per process. Search uses SQL substring matching; no full-text index or measured scalability claim. Hosting persistence, proxy configuration and protected key storage need live verification. Free evaluation mode disables accounts and writes.

Future possibilities: isolated demo-user sessions with cleanup, recovery/email flows, richer monitoring, load testing and grouped title/quantity inventory. Multiple copies can already be represented by separate book records. These future ideas are not implemented.

## Author

Prathmesh Pawar · [GitHub](https://github.com/prathmeeesh) · [Portfolio](https://prathmesh-portfolio.vercel.app/)

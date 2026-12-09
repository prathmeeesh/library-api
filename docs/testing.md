# Verification record and reproduction

Verified locally on 15 November 2026; no hosted GitHub Actions run or live deployment is claimed.

| Gate | Result | Evidence (generated and ignored) |
| --- | --- | --- |
| .NET restore | Exit 0 | Executed command output |
| Release build, warnings as errors | Exit 0, 0 warnings, 0 errors | Executed command output |
| xUnit | 100 passed / 0 failed / 0 skipped | TestResults/folio-public-demo.trx |
| Browser normal mode | 7 passed / 0 failed / 0 skipped | TestResults/browser-tests.log |
| Browser read-only mode | 1 passed / 0 failed / 0 skipped | TestResults/browser-readonly-tests.log |
| Published output and restart | Actual portable publish output exercised; 14 catalogue books before/after restart, admin login and archived record persisted | TestResults/browser-verification.json |
| SQL Server | Seven real LocalDB cases included above | SqlServerTests / TRX |
| NuGet / npm audits | No known vulnerabilities reported | TestResults/nuget-public-demo-audit.json, npm-public-demo-audit.json |
| Workflow YAML | actionlint 1.7.12 exit 0; ShellCheck unavailable | Local validator execution |
| Publish inspection | 67 files; no forbidden/private files or non-empty JSON secrets detected | scripts/check-publish.py |
| Windows IIS Express x64 | Actual unchanged publish output starts through ANCM V2; schema, catalogue, Razor/assets and demo denials pass | TestResults/iis-smoke.json |
| Exact historical key | No candidate matches; published process rejected it before listening, without printing it | TestResults/public-demo-security.json |

93 backend cases are unit/HTTP/configuration tests, mostly using isolated in-memory SQLite. Seven explicitly marked SQL Server cases use newly allocated LibraryApiTests_* databases. The browser harness separately uses LibraryApiBrowser_* and deletes only its own database in finally. Never supply a production server.

## Coverage by behaviour

- Existing 58 security/account/book/configuration regression cases remain. Book-create tests now authenticate an Admin because that intentional permission change is separately tested.
- Credential validation, hashing, normalized duplicate registration, default role, JWT algorithm/signature/issuer/audience/expiry checks, retired synthetic key rejection.
- Public catalogue pagination/search/filter/detail; denied ordinary-user administration; role demotion invalidates Admin access.
- Loan ownership, due dates, duplicate operations, active-loan cap, returned capacity, archival, stale edit versions and invalid references.
- Actual SQL migrations, model agreement, duplicate-email/legacy-inventory guards, foreign keys, filtered unique index, concurrent inventory and concurrent per-user caps.
- CSRF, secure cookies/logout, authentication throttling, safe errors and readiness with missing schema.
- Previously issued Admin JWTs and protected browser cookies cannot bypass read-only mode; private reads/writes return 403 and database records remain unchanged. Guest combined search/category/availability/pagination and details remain usable.
- Desktop and 390px mobile flows, keyboard skip link, sampled axe WCAG rules, genuine CRUD/borrowing, network failure recovery, real-response loading state, reduced-motion CSS, category/availability filters and read-only demo denial.
- Persistence across application restart, with the actual published application and static files.
- HTTP account/session transport rejection without weakening Secure cookies; valid HTTPS CSRF/session bootstrap.
- Own-account profile, author filter, loan-state/UTC overdue boundaries, copy restoration and stale role changes.
- SQL Server concurrent cross-demotion preserves one Admin; browser promotion/demotion invalidates old sessions, and Admin can return another reader's loan.
- Existing FolioLocalDev read-only probe: 15 books, 2 users, 2 loans, 3 migrations; complete table hashes unchanged. Evidence: TestResults/folio-local-verification.json. No migration was applied to that database.

No measured coverage percentage, load-test throughput, cross-browser guarantee or accessibility certification is claimed. SQL Server LocalDB testing does not replace host-specific SQL TLS/runtime verification. A synthetic retired token test is not operational credential rotation.

## Commands

From the repository root, with .NET 10 on PATH:

```powershell
dotnet restore LibraryApi.sln
dotnet tool restore
dotnet build LibraryApi.sln -c Release --no-restore -warnaserror
$env:LIBRARYAPI_TEST_SQLSERVER='Server=(localdb)\MSSQLLocalDB;Integrated Security=true;TrustServerCertificate=true'
dotnet test LibraryApi.sln -c Release --no-build --logger "trx;LogFileName=local.trx" --results-directory TestResults
dotnet package list --project LibraryApi.sln --vulnerable --include-transitive --format json > TestResults/nuget-audit.json
python scripts/check-advisories.py TestResults/nuget-audit.json
python scripts/scan-source.py
dotnet publish LibraryApi.csproj -c Release --no-restore -p:UseAppHost=false -o artifacts/publish
python scripts/check-publish.py
npm --prefix e2e ci
npm --prefix e2e audit --audit-level=low
Push-Location e2e
npx playwright install chromium
Pop-Location
dotnet dev-certs https
python scripts/browser-verification.py --published
```

The script generates process-only synthetic secrets, seeds a disposable database, launches only loopback HTTPS, runs tests, checks restart persistence, switches to read-only mode and records a real guest tour. TLS validation is bypassed only for the local development certificate in the test client. Do not reuse this configuration for an external smoke test. It requires database-create permissions on a dedicated test server; database drop is guarded by the generated name. It does not test or drop an existing application database.

Without LIBRARYAPI_TEST_SQLSERVER, the seven SQL Server xUnit cases are marked skipped; do not call them passed. Browser verification defaults to Windows LocalDB if that variable is absent.

Screenshots and the small guest-tour WebM are intentional reviewable assets under docs/. By default new browser captures go to ignored e2e/test-results; only the explicit --update-media option refreshes documentation assets. This prevents routine tests from overwriting owner-reviewed media. Raw test outputs, key files and publish output are ignored and excluded from the release artifact.

For the fixed existing local database (read-only GETs and table hashes only), run `python scripts/verify-folio-local.py`. It neither modifies records nor applies migrations. This is separate from disposable-database workflow verification.

Additional public-demo coverage: route-metadata allow-list, controller aliases outside /api, unusual methods and override headers, casing/trailing-slash routing, explicit Production mode/host validation and real Host-header rejection. Expanded read-only browser coverage includes author/category/availability filters, mobile axe checks and direct POST/PUT/PATCH/DELETE/OPTIONS/TRACE denials.

The first read-only FolioLocalDev inspection attempt in this continuation failed before an application process or database write. Direct connectivity succeeded, and a sequential full retry passed with identical table hashes. The original diagnostic was deliberately generic; its precise transient cause was not established.

## Earlier failures and corrections

The first .NET 10 test run failed because EF10 retained the SQL Server options registration in the SQLite host. Removing that provider registration fixed the test host; production configuration was not weakened. Early browser runs found colour-contrast issues, an asynchronous logout assertion and two corrupted UTF-8 test labels. The colour palette and test synchronization/locators were corrected; final runs have no skipped/flaky cases. An npm audit was temporarily blocked by automatic approval review's usage limit; the resumed approved command succeeded.

## Windows hosting smoke test

After publishing, on Windows with x64 IIS Express and ASP.NET Core Module V2 installed:

```powershell
python scripts/iis-smoke.py
```

This uses a private applicationhost.config under ignored TestResults, the unchanged published web.config, process-only synthetic configuration and a fresh LibraryApiIis_* LocalDB database. It verifies readiness, all 14 seed records, Razor/static assets, denied registration/private reads, anonymous session metadata and absent Production Swagger. It stops only its own process and drops only its generated database. System IIS configuration, URL reservations and remote resources are not changed. Loopback HTTP exercises only a synthetic read-only site; normal-mode cookies/login are tested separately over local HTTPS. No hosted x86, memory-limit, public certificate or production SQL compatibility is implied.

Continuation failures were retained in the work record: an exact getByLabel locator included select-option text and timed out; selecting the combobox by its observed accessible role fixed the test. The initial explicit-IP IIS Express binding failed URL registration; the supported localhost binding succeeded without changing system URL permissions. Final browser result: 7 passed, 0 failed, 0 skipped, 0 flaky. Final IIS smoke: passed. The application implementation was not changed for these harness fixes.

## Publish hygiene and final artifact

The final publish excludes LibraryApi.pdb and global.json. Debug symbols remain available for local development; the SDK selection stays in source. The 67-file release contains only required application/runtime/static/IIS assets and non-secret configuration. The previous 69-file publish remains preserved under ignored artifacts/publish-before-symbol-cleanup-7776e48. The final inspector rejects PDB/global.json if they reappear; no SDK files, local database or private certificates are uploaded. The final source/ZIP identities are in release-candidate-review.md.

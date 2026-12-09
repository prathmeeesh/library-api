# Database design and migration safety

```mermaid
erDiagram
    User ||--o{ BorrowRecord : borrows
    Book ||--o{ BorrowRecord : records
    User {
        int Id PK
        string Email UK
        string PasswordHash
        string Role
    }
    Book {
        int Id PK
        string Title
        string Author
        string Category
        string Description
        bool IsBorrowed
        bool IsArchived
        guid Version
    }
    BorrowRecord {
        int Id PK
        int UserId FK
        int BookId FK
        datetime BorrowDate
        datetime DueDate
        datetime ReturnedAt
    }
```

ReturnedAt is nullable: null means active. Dates are generated in UTC. One Book represents one copy. Restrict-delete foreign keys preserve history. A filtered unique index permits only one active loan per book. Date checks reject due/return dates before borrowing. User/date and archived/category indexes support queries. Normalized email is unique.

Borrow: begin transaction, serialize the account with a no-op user-row update, enforce a three-active-loan cap, conditionally claim an available book, insert a 14-day loan, commit. Return: check owner/current Admin, conditionally mark the loan returned, release inventory, commit. Failed steps roll back. Edits, archival and restoration check the Version GUID; lending changes it too. SQL Server tests exercise competing requests.

## Migrations

1. 20260218000605_InitialCreate: preserved original schema.
2. 20260908021008_EnforceUniqueUserEmails: preserved hardened candidate migration; rejects blank/oversize/duplicate normalized emails, normalizes acceptable records and adds uniqueness.
3. 20261113103407_LibraryWorkflows: adds metadata, archival/version state, due/return dates, relationships, indexes and checks. Generates versions for existing books. Refuses any existing loan records or borrowed inventory because historical return state cannot be safely inferred; also rejects incompatible title/author values before narrowing columns.

The first two migrations were not rewritten during the framework upgrade. The third is a deliberate feature migration. Seven SQL Server tests cover fresh migrations/model agreement, duplicate-email and legacy-inventory rejection, concurrent borrow/return, concurrent loan caps, constraints and cross-demotion of administrators. Existing production data has not been inspected or changed.

## Deployment and recovery

Before changing an existing database: identify its owner, take an encrypted backup outside the website, restore it separately, inspect duplicates and loan state, agree any reconciliation and review generated SQL. Never invent missing historical return dates. A new empty synthetic demo database is the simplest evaluation target. Use a separate schema-change credential; runtime access should have only required DML permissions.

Down drops new fields and is not a safe rollback. Restore the previous application only if schema-compatible; otherwise use the tested pre-upgrade database backup with an approved recovery point. Normalization and newly recorded loans are not recoverable by simply running Down.

No production restore drill has run. LocalDB evidence is not proof of the eventual host's settings or backup service. SQLite HTTP tests use EnsureCreated and do not execute SQL Server migrations.

## Synthetic evaluation seed/reset and recovery procedure

All three migrations ran against fresh disposable SQL Server databases in the backend, browser and IIS checks. The CLI seed inserts 14 synthetic books only into an empty catalogue and creates no users. Startup never migrates or reseeds automatically. There is no public reset endpoint or implemented automatic reset scheduler.

For an approved fresh hosted demo: verify the dedicated target is empty; inspect the generated idempotent SQL; use a temporary schema-change identity; apply the migration chain; verify all three __EFMigrationsHistory rows and constraints; execute the existing seed maintenance command through an approved secure management mechanism; clear maintenance settings; then use a least-privilege runtime identity. If shared hosting cannot run the CLI seed, stop and prepare a separate reviewed seed SQL artifact from the actual seed definitions; do not add a public maintenance route. No such remote operation has run.

For reset, prefer a separately approved fresh disposable database plus the same migrations/seed and a controlled connection switch. Preserve/export the previous database until rollback is accepted. Do not silently truncate or drop an existing database, fabricate return history or run destructive Down migrations.

The provider documents manual Backups → Create BAK file → download, and restore of an uploaded/stored backup. Free has no automatic daily backup. Before an approved change, export to encrypted owner-controlled storage outside the web root, record checksum/time/schema, and rehearse restoration into a separate approved database. Check counts, migration history, constraints and /ready before using restored data. Never restore over a live target without specific approval. The actual restore drill and account-level backup permissions are unverified. Sources: [manual backup](https://help.monsterasp.net/databases/mssql/backup), [restore](https://help.monsterasp.net/databases/mssql/restore).

## Existing FolioLocalDev verification — 15 November 2026

The existing database has all three migrations, 14 books, two users and no loans. Read-only checks found zero broken references, invalid dates, duplicate emails or inventory/loan inconsistencies. Table digests (including all columns and migration history) match before/after HTTPS GET checks. No migration, seed, registration or record mutation was run there. The new account/role/filter/restore features need no schema changes. `scripts/verify-folio-local.py` reproduces this non-destructive check; mutable workflows run in separately allocated disposable test databases.

# Architecture

Current isolated candidate, 15 November 2026. One ASP.NET Core 10 process serves Razor Pages, static assets and JSON APIs. SQL Server stores state. Razor plus plain JavaScript avoids a second deployment and cross-origin authentication. Trade-off: browser routing/state is handwritten and needs regression testing.

```mermaid
flowchart TB
    UI[Razor / JavaScript / CSS] --> HTTPS[HTTPS and request metadata]
    Client[API client] --> HTTPS
    HTTPS --> Demo[Optional read-only boundary]
    Demo --> Auth[Cookie + CSRF or JWT]
    Auth --> Access[Policies and DTO validation]
    Access --> Controllers[Controllers]
    Controllers --> Services[LibraryService / UserAdministrationService / TokenService]
    Services --> EF[AppDbContext]
    EF --> SQL[(SQL Server)]
    Controllers --> Logs[Structured route / status / latency / error-type logs]
```

Controllers own transport concerns; LibraryService owns catalogue queries and lending transactions. Authentication controllers retain direct EF account queries. EF is already a unit-of-work/data-access boundary; there is no redundant repository wrapper.

An explicit Bearer header selects JWT; otherwise authentication uses a browser cookie. JWT validation requires HS256, issuer, audience and expiration. Secure HttpOnly cookies and antiforgery protect browser writes. Account/session HTTP requests require HTTPS; local launch profiles configure redirection and a safe middleware error covers a missing redirect target. Admin policy checks current database privilege as well as claims. Role administration serializes privilege changes in a transaction, rechecks the acting Admin after locking, rejects self/stale updates, and invalidates browser sessions on their next request. Profiles and loan history use the authenticated account ID. Personal loans are restricted by authenticated actor ID; verified Admins may return other users' loans.

The catalogue is shared and public, not tenant-isolated. DTOs exclude role/availability/actor input. Book updates require a matching Version GUID. Conditional SQL writes, per-account serialization, transactions, foreign keys and a unique active-loan index maintain lending integrity.

Normal startup does not migrate or seed data. Maintenance is an explicit process command. Swagger is Development-only. Readiness queries the required schema. Custom logs omit bodies, query values and exception messages; framework/provider output still needs host review.

Read-only evaluation mode allows catalogue reads and anonymous session metadata, uses explicit DemoRead action metadata to allow the catalogue and anonymous session reads; it rejects other/private API reads and all API writes, hides account forms and states the limitation visibly. It is not a tenant sandbox. The guard applies to all controller endpoints (including aliases outside /api) and unknown /api paths. Public Razor routes still render only the public shell/disabled notice; they expose no private API data or forms. Production startup requires an explicit demo mode and exact host names. Host filtering remains enabled.

## Proposed hosting topology — not deployed

```mermaid
flowchart LR
    Git[Approved source] --> CI[Build / SQL tests / browser tests / audits]
    CI --> Artifact[Portable IIS artifact + hashes]
    Artifact --> Gate[Human approval / account / credential gates]
    Gate --> IIS[Proposed shared IIS evaluation host]
    Browser[Visitor] -->|HTTPS| IIS
    IIS -->|Validated TLS| DB[(Dedicated SQL Server demo database)]
    Settings[Protected settings / private key directory] --> IIS
```

Hosted runtime, proxy chain, client IP, SQL TLS, key-directory permissions and persistence remain acceptance checks. IIS integration handles scheme/client-IP forwarding; another proxy requires explicit trusted-proxy configuration, not global trust. [Microsoft IIS guidance](https://learn.microsoft.com/en-gb/aspnet/core/host-and-deploy/iis/?view=aspnetcore-10.0).

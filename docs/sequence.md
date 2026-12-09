# Request flows

```mermaid
sequenceDiagram
    participant Browser
    participant Session as Session API
    participant Auth as Auth API
    participant DB as SQL Server
    Browser->>Session: GET session / CSRF token
    Browser->>Auth: POST register with validated credentials
    Auth->>DB: Store normalized email, BCrypt hash, User role
    Browser->>Session: POST login + CSRF header
    Session->>DB: Verify password
    Session-->>Browser: Secure HttpOnly cookie
    Browser->>Session: GET fresh session / CSRF metadata
```

External clients use /api/auth/login for a two-hour JWT and send it as Bearer. The UI does not store JWTs. Invalid credentials return 401, excess authentication requests 429. Admin operations recheck the stored role. Cookie logout does not revoke JWTs; expiry or key retirement does.

```mermaid
sequenceDiagram
    participant Reader
    participant API as Loans API
    participant Service as LibraryService
    participant DB as SQL Server
    Reader->>API: Borrow (authenticated; CSRF for cookies)
    API->>Service: bookId + authenticated actor
    Service->>DB: Transaction; serialize account
    Service->>DB: Check cap; conditionally claim book
    alt Available and under limit
        Service->>DB: Insert loan and due date; commit
        API-->>Reader: 200 with loan
    else Invalid state
        Service->>DB: Roll back
        API-->>Reader: 409
    end
    Reader->>API: Return loan
    API->>Service: Actor + verified Admin permission
    Service->>DB: Owner check; conditional return and inventory release
    Service->>DB: Commit
    API-->>Reader: 204
```

Read-only evaluation mode rejects accounts and mutations before these flows.

## HTTPS and role changes

HTTP development URLs redirect to the configured HTTPS listener. Without a redirect target, account/session endpoints return a clear 400 before antiforgery tries to create a Secure cookie. Valid HTTPS session bootstrap creates a CSRF cookie/token, followed by registration, protected session login and a refreshed token. No cookie security flag is weakened.

Admin role edit: current Admin policy → validated target/role/expectedRole → reject self-edit → transaction locks current Admin rows → recheck actor → compare target role → conditional update → commit. Concurrent cross-demotion leaves one administrator. Existing browser cookies are rejected on their next request after a stored-role change; JWT Admin requests recheck the current role. A newly promoted user must sign in again to obtain Admin claims.

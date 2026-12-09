# Security status

This candidate externalises JWT/database secrets and rejects the repository's historically exposed signing key by SHA-256 fingerprint. The value remains in public Git history and its use elsewhere is Unknown/potentially compromised. Local configuration rejection is not operational rotation or history cleanup. See [remediation record](docs/security-remediation.md) and [retirement procedure](docs/deployment-runbook.md).

Implemented controls include BCrypt hashing, validated DTOs, safe registration role, strict JWT validation, secure browser cookies/CSRF, current Admin checks, owner-restricted loans, database constraints, authentication rate limiting, generic unexpected errors and Development-only Swagger. Read-only API/controller reads require explicit DemoRead metadata; unmarked aliases, private reads and writes are denied. Production startup requires an explicit Demo:ReadOnly setting and exact AllowedHosts names; missing or wildcard configuration is rejected.

No security audit certification, production deployment or absence-of-all-vulnerabilities claim is made. The candidate scanner is scoped and heuristic; dependency audits report only currently known advisories. There is no individual JWT revocation, password recovery, email verification, distributed rate limiting or automatic demo-data cleanup.

Use independent cryptographically random keys for each environment. Keep deployment configuration in protected site settings, validate database TLS, use exact AllowedHosts and protect persistent Data Protection keys outside the public root. User Secrets is for development only. The current file-backed key mechanism does not itself encrypt files at rest; host protection must be verified before real accounts are enabled.

Do not post credentials, personal records or exploit payloads containing secrets in public issues. Use GitHub's private vulnerability reporting if enabled, or establish a private owner contact before sharing sensitive details. No unverified disclosure email is advertised.

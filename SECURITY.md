# Security Policy

## Reporting a Vulnerability
Please do **not** open a public GitHub issue for security vulnerabilities.
Report security issues privately via GitHub Security Advisories on `AhmedAbdElbary/Hemou` or contact the repository maintainer directly.

Include:
- Affected component/endpoint
- Steps to reproduce
- Impact assessment

## Security Baseline
- Deny-by-default ACLs (`AccessControlList`)
- Magic-byte content sniffing and executable denylist
- No secrets in source control (`gitleaks` in CI)
- Redacted client error responses (`ProblemDetails`)

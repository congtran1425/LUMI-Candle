# Issue #15: Customer password reset

## Configuration

Configure the public application origin and SMTP sender through the hosting environment. Do not put SMTP credentials in `appsettings*.json` or source control.

| Environment variable | Purpose | Example |
| --- | --- | --- |
| `PasswordReset__PublicOrigin` | Trusted HTTPS origin used to build reset links; never taken from the request `Host` header. Configure only the scheme and host. | `https://lumi.example` |
| `Email__Smtp__Host` | SMTP server hostname. | `smtp.example.net` |
| `Email__Smtp__Port` | SMTP server port; defaults to `587`. | `587` |
| `Email__Smtp__EnableSsl` | Enable TLS; defaults to `true`. | `true` |
| `Email__Smtp__From` | Verified sender address. | `no-reply@lumi.example` |
| `Email__Smtp__Username` | Optional SMTP username. | Set in hosting secrets |
| `Email__Smtp__Password` | Optional SMTP password. | Set in hosting secrets |

The application sends a text email with a link using the configured origin. Identity's Data Protection token expires after one hour. A successful password reset rotates the security stamp, so the same token cannot be reused. Production deployments must use HTTPS and persist the ASP.NET Core Data Protection key ring across restarts for issued links to remain valid.

For local testing, use an SMTP test mailbox and a local HTTP origin only in Development. Read secrets into environment variables in the shell that launches the app, then clear them after use. Never print or commit the reset email, token, or SMTP password.

## Routes

| Verb | Route | Behavior |
| --- | --- | --- |
| GET | `/Home/RequestPasswordReset` | Render the email request form. |
| POST | `/Home/RequestPasswordReset` | Validate email, send an Identity reset link when the account exists, and always show the same confirmation. Limited to five requests per client IP per 15 minutes. |
| GET | `/Home/ResetPassword?email=…&token=…` | Validate the Identity token and render the new password form. |
| POST | `/Home/ResetPassword` | Validate the token and new password, update the Identity hash, and redirect to `/Home/SignIn`. |

All POST forms use MVC antiforgery validation. Invalid or expired links show a generic error and a way to request a replacement. SMTP failures are logged with a fixed generic message; the log omits exception details, email addresses, and reset URLs/tokens. The request form does not disclose whether an account exists.

## Verification

The SQL-backed `DatabaseV1.WebIntegration` suite verifies antiforgery rejection, trusted-origin link generation through a recording test mailbox, a successful reset, rejection of the old password, acceptance of the new password, single-use token behavior, and the same confirmation for unknown email addresses. Use a disposable SQL Server/LocalDB database with migrations applied:

```powershell
$env:ConnectionStrings__DefaultConnection = "Server=(localdb)\MSSQLLocalDB;Database=<disposable-db>;Trusted_Connection=True;MultipleActiveResultSets=true;TrustServerCertificate=True"
dotnet test .\tests\DatabaseV1.WebIntegration\DatabaseV1.WebIntegration.csproj
```

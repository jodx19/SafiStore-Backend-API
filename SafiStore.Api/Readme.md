# SafiStore API

ASP.NET Core 8 Web API for the SafiStore platform. See the repository root [`../README.md`](../README.md) for the full architecture, role matrix, endpoint reference, AI assistant design, environment variables, and production checklist.

## Quick start

```powershell
# From SafiStore.Api directory
dotnet tool restore
dotnet user-secrets set "JwtSettings:SecretKey" "<random 48+ character secret>"
dotnet user-secrets set "SEED_ADMIN_EMAIL" "you@example.com"
dotnet user-secrets set "SEED_ADMIN_PASSWORD" "<strong-password>"
dotnet dotnet-ef database update
dotnet run --launch-profile http
```

- API: `http://localhost:5084`
- Swagger (Development): `http://localhost:5084/swagger`
- Health: `http://localhost:5084/health`

No default admin password is seeded; configure `SEED_ADMIN_EMAIL` and `SEED_ADMIN_PASSWORD` to create the first administrator. Tests run from the repository root:

```powershell
dotnet test SafiStore.Api/SafiStore.Api.sln
```

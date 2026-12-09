param([string]$DatabaseName = 'LibraryApiDevelopment')
$ErrorActionPreference = 'Stop'
if ($DatabaseName -notmatch '^LibraryApi[A-Za-z0-9_]+$') { throw 'Use a dedicated LibraryApi development database name.' }
# Run from the repository root. Values travel over stdin, not command-line arguments.
$settings = @{
    'Jwt:Key' = [Convert]::ToBase64String([Security.Cryptography.RandomNumberGenerator]::GetBytes(64))
    'Jwt:Issuer' = 'LibraryApi.Development'
    'Jwt:Audience' = 'LibraryApi.Development.Client'
    'ConnectionStrings:Default' = "Server=(localdb)\MSSQLLocalDB;Database=$DatabaseName;Integrated Security=true;TrustServerCertificate=true"
}
$settings | ConvertTo-Json | dotnet user-secrets set --project LibraryApi.csproj | Out-Null
if ($LASTEXITCODE -ne 0) { throw 'User Secrets configuration failed.' }
$settings.Clear()
Write-Output 'Development configuration saved to ASP.NET Core User Secrets. The signing key was not displayed.'
Write-Output 'This replaces this project''s development signing key and invalidates previously issued development JWTs.'

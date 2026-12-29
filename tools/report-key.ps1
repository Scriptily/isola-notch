<#
.SYNOPSIS
  Makes the source file that lets this build sign its reports to the hub (src\Services\Signed.cs), and returns its
  path; nothing when there's no key, and the build then can't send feedback or crash reports.

.DESCRIPTION
  REPORT_KEY (64 hex digits; a repository secret in GitHub Actions, a user environment variable on the developer's
  PC, and the same value as the hub's secret REPORT_KEY_<APP>) never goes into the build itself. What does is a key
  made from it for this version alone, so one dug out of a release can be turned off on the hub without touching the
  others. It's kept in two halves, so it doesn't sit in the exe as it is. Never print either.
#>
param([Parameter(Mandatory)][string]$Version, [Parameter(Mandatory)][string]$Root)

$file = Join-Path $Root 'obj\Signed.key.cs'
if (Test-Path $file) { Remove-Item $file -Force }
$key = $env:REPORT_KEY
if (-not $key) { $key = [Environment]::GetEnvironmentVariable('REPORT_KEY', 'User') }
if (-not $key) { Write-Host '   no REPORT_KEY: this build can''t send feedback or crash reports' -ForegroundColor Yellow; return }
if ($key -notmatch '^[0-9a-f]{64}$') { throw 'REPORT_KEY must be 64 lowercase hex digits' }

$bytes = [byte[]]::new(32)
for ($i = 0; $i -lt 32; $i++) { $bytes[$i] = [Convert]::ToByte($key.Substring($i * 2, 2), 16) }
$mac = [Security.Cryptography.HMACSHA256]::new($bytes)
$own = $mac.ComputeHash([Text.Encoding]::UTF8.GetBytes($Version))
$mac.Dispose()
$a = [byte[]]::new(32)
$rng = [Security.Cryptography.RandomNumberGenerator]::Create()
$rng.GetBytes($a)
$rng.Dispose()
$b = [byte[]]::new(32)
for ($i = 0; $i -lt 32; $i++) { $b[$i] = $own[$i] -bxor $a[$i] }

New-Item -ItemType Directory -Force (Split-Path $file) | Out-Null
Set-Content -Path $file -Encoding ascii -Value @"
namespace Isola.Services;
static partial class Signed
{
    static partial void Built(ref string version, ref byte[] a, ref byte[] b)
    {
        version = "$Version";
        a = new byte[] { $($a -join ', ') };
        b = new byte[] { $($b -join ', ') };
    }
}
"@
$file

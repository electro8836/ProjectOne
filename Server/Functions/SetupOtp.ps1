# Register the BACKND console 2-step (TOTP) secret key on this PC - run once.
# The key is encrypted with Windows DPAPI (only this Windows user on this PC can decrypt it)
# and stored outside the repository: %USERPROFILE%\.backnd\otp.dat
# (ASCII only: Windows PowerShell 5.1 misreads UTF-8 files without BOM)

$dir = Join-Path $env:USERPROFILE ".backnd"
$path = Join-Path $dir "otp.dat"

if (-not (Test-Path $dir)) {
	New-Item -ItemType Directory -Path $dir | Out-Null
}

$secure = Read-Host -AsSecureString "Paste the OTP secret key (input is hidden)"
if ($secure.Length -eq 0) {
	Write-Host "[CANCELLED] empty input, nothing saved."
	exit 1
}

ConvertFrom-SecureString $secure | Set-Content -Path $path -Encoding ascii
Write-Host "[SAVED] $path"
Write-Host ""

# Show the current code once so it can be compared with the authenticator app
$code = & (Join-Path $PSScriptRoot "GetOtp.ps1")
if ([string]::IsNullOrEmpty($code)) {
	exit 1
}

Write-Host "Current code: $code  <- must match the authenticator app"

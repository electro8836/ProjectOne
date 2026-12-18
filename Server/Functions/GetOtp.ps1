# Print the current 6-digit TOTP code (RFC 6238, SHA1, 30s) from the key saved by SetupOtp.ps1.
# Optional -Secret is for self-test only (e.g. RFC test key); normal use reads the saved key.
# (ASCII only: Windows PowerShell 5.1 misreads UTF-8 files without BOM)
param(
	[string]$Secret = "",
	[long]$UnixTime = -1
)

if ($Secret -eq "") {
	$path = Join-Path $env:USERPROFILE ".backnd\otp.dat"
	if (-not (Test-Path $path)) {
		[Console]::Error.WriteLine("[OTP] key not found: $path  (run SetupOtp.ps1 first)")
		exit 1
	}

	$secure = Get-Content -Path $path | ConvertTo-SecureString
	$bstr = [Runtime.InteropServices.Marshal]::SecureStringToBSTR($secure)
	$Secret = [Runtime.InteropServices.Marshal]::PtrToStringBSTR($bstr)
	[Runtime.InteropServices.Marshal]::ZeroFreeBSTR($bstr)
}

# Base32 decode (spaces, dashes and '=' padding ignored)
$alphabet = "ABCDEFGHIJKLMNOPQRSTUVWXYZ234567"
$clean = ($Secret.ToUpper() -replace "[\s\-=]", "")
$bytes = New-Object System.Collections.Generic.List[byte]
$buffer = 0
$bits = 0
for ($i = 0; $i -lt $clean.Length; $i++) {
	$value = $alphabet.IndexOf($clean[$i])
	if ($value -lt 0) {
		[Console]::Error.WriteLine("[OTP] invalid character in secret key")
		exit 1
	}

	$buffer = (($buffer -shl 5) -bor $value) -band 0xFFFF
	$bits += 5
	if ($bits -ge 8) {
		$bits -= 8
		$bytes.Add([byte](($buffer -shr $bits) -band 0xFF))
	}
}

if ($bytes.Count -eq 0) {
	[Console]::Error.WriteLine("[OTP] secret key is empty")
	exit 1
}

if ($UnixTime -lt 0) {
	$UnixTime = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
	# Less than 5 seconds left in this window: wait for the next code so it does not expire in transit
	$remain = 30 - ($UnixTime % 30)
	if ($remain -lt 5) {
		Start-Sleep -Seconds $remain
		$UnixTime = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
	}
}

$counter = [long][Math]::Floor($UnixTime / 30)
$counterBytes = [BitConverter]::GetBytes($counter)
if ([BitConverter]::IsLittleEndian) {
	[Array]::Reverse($counterBytes)
}

$hmac = New-Object System.Security.Cryptography.HMACSHA1 (, $bytes.ToArray())
$hash = $hmac.ComputeHash($counterBytes)
$offset = $hash[$hash.Length - 1] -band 0x0F
# Cast to int before shifting: shifting a [byte] in PowerShell truncates to 8 bits
$binary = (([int]$hash[$offset] -band 0x7F) -shl 24) -bor ([int]$hash[$offset + 1] -shl 16) -bor ([int]$hash[$offset + 2] -shl 8) -bor [int]$hash[$offset + 3]
$code = $binary % 1000000
Write-Output $code.ToString("000000")

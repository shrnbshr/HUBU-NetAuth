# Run under the publisher's Windows user. The application only embeds update.pub.
param([Parameter(Mandatory)][string]$Notes)
$ErrorActionPreference='Stop'
$dir=Join-Path $PSScriptRoot 'dist'
$file=Get-Item -LiteralPath (Join-Path $dir 'HUBU-NetAuth.exe')
$version=[Reflection.AssemblyName]::GetAssemblyName($file.FullName).Version.ToString(3)
if($file.VersionInfo.ProductVersion -cne "V$version"){throw 'Unexpected product version'}
$body=[IO.File]::ReadAllText((Resolve-Path -LiteralPath $Notes)).Trim()
$body=$body.Replace([string][char]13,'')
if(!$body -or $body.Length -gt 4096 -or $file.Length -gt 32MB){throw 'Invalid update size or notes'}
$hash=(Get-FileHash -LiteralPath $file.FullName -Algorithm SHA256).Hash.ToLowerInvariant()
$manifest=[ordered]@{product='HUBU-NetAuth';version=$version;size=$file.Length;sha256=$hash;notes=$body}
$bytes=[Text.Encoding]::UTF8.GetBytes((ConvertTo-Json -InputObject $manifest -Compress))
if($bytes.Length -gt 32768){throw 'Update manifest too large'}
$key=[Security.Cryptography.CngKey]::Open('shrnbshr.HUBU-NetAuth.Release.v1')
try{
    $public=[Convert]::ToBase64String($key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob))
    if($public -cne (Get-Content -Raw -LiteralPath (Join-Path $PSScriptRoot 'update.pub')).Trim()){throw 'Wrong signing key'}
    $signer=[Security.Cryptography.ECDsaCng]::new($key)
    try{
        $signer.HashAlgorithm=[Security.Cryptography.CngAlgorithm]::Sha256
        $signature=$signer.SignData($bytes)
        if(!$signer.VerifyData($bytes,$signature)){throw 'Invalid signature'}
    }finally{$signer.Dispose()}
}finally{$key.Dispose()}
[IO.File]::WriteAllBytes((Join-Path $dir 'update.json'),$bytes)
[IO.File]::WriteAllBytes((Join-Path $dir 'update.sig'),$signature)
[IO.File]::WriteAllText((Join-Path $dir 'SHA256SUMS.txt'),$hash+'  HUBU-NetAuth.exe'+[char]10,[Text.Encoding]::ASCII)
Write-Output "Signed V$version ($hash)"

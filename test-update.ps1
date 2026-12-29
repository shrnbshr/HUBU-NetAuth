# Called by build.ps1 -TestUpdate. No saved accounts, production signing key or external network.
param([string[]]$Flags,[string[]]$Sources,[string]$Compiler)
$ErrorActionPreference='Stop'
$dir=Join-Path $PSScriptRoot ('obj\update-test-'+[Guid]::NewGuid().ToString('N').Substring(0,8))
New-Item -ItemType Directory -Path $dir | Out-Null
$key=[Security.Cryptography.ECDsaCng]::new(256)
try{
  $key.HashAlgorithm=[Security.Cryptography.CngAlgorithm]::Sha256
  $public=[Convert]::ToBase64String($key.Key.Export([Security.Cryptography.CngKeyBlobFormat]::EccPublicBlob))
  [IO.File]::WriteAllText("$dir\update.pub",$public)
  $common=$Sources | Where-Object {$_ -ne 'App.cs' -and $_ -ne '/resource:update.pub'}
  $app=Get-Content -LiteralPath App.cs -Raw -Encoding UTF8
  $old=$app -replace 'Assembly(File)?Version\("[0-9.]+"\)','Assembly$1Version("1.0.0.0")'
  [IO.File]::WriteAllText("$dir\Old.cs",($old -replace 'AssemblyInformationalVersion\("V[0-9.]+"\)','AssemblyInformationalVersion("V1.0.0")'))
  foreach($kind in 'Old','New'){
    $source=if($kind -eq 'New'){'App.cs'}else{"$dir\Old.cs"}
    dotnet $Compiler @Flags /define:UPDATE_FIXTURE /target:winexe /main:Hubu.UpdateTests "/out:$dir\$kind.exe" @common $source UpdateTests.cs "/resource:$dir\update.pub,update.pub"
    if($LASTEXITCODE){throw 'Fixture build failed'}
  }
  $bytes=[IO.File]::ReadAllBytes("$dir\New.exe")
  $digest=(Get-FileHash "$dir\New.exe").Hash.ToLowerInvariant()
  $version=[Reflection.AssemblyName]::GetAssemblyName("$dir\New.exe").Version.ToString(3)
  $meta=[ordered]@{product='HUBU-NetAuth';version=$version;size=$bytes.Length;sha256=$digest;notes='Local test'}
  $data=[Text.Encoding]::UTF8.GetBytes((ConvertTo-Json $meta -Compress))
  $signature=$key.SignData($data)
}finally{$key.Dispose()}
foreach($mode in 'current','success','rollback','tamper'){
  $work=Join-Path $dir "$mode local"
  New-Item -ItemType Directory -Path $work | Out-Null
  $target=Join-Path $work 'Campus client.exe'
  if($mode -eq 'current'){
    New-Item -ItemType File -Path "$work\current" | Out-Null
    Copy-Item "$dir\New.exe" $target
  }else{Copy-Item "$dir\Old.exe" $target}
  $original=(Get-FileHash $target).Hash
  if($mode -eq 'rollback'){New-Item -ItemType File -Path "$work\fail-start","$work\tray" | Out-Null}
  if($mode -eq 'tamper'){
    New-Item -ItemType File -Path "$work\tamper" | Out-Null
    $bytes[500]=$bytes[500] -bxor 1
  }
  $requests=0
  $server=[Net.Sockets.TcpListener]::new([Net.IPAddress]::Loopback,0)
  $server.Start()
  try{
    $proc=Start-Process -FilePath $target -WorkingDirectory $work -WindowStyle Hidden -PassThru -ArgumentList $server.LocalEndpoint.Port
    $deadline=[DateTime]::UtcNow.AddSeconds(45)
    while(!$proc.HasExited -and [DateTime]::UtcNow -lt $deadline){
      if(!$server.Pending()){Start-Sleep -Milliseconds 25;continue}
      $peer=$server.AcceptTcpClient()
      $requests++
      try{
        $stream=$peer.GetStream()
        $stream.ReadTimeout=5000
        $reader=[IO.StreamReader]::new($stream)
        $url=$reader.ReadLine().Split(' ')[1]
        while($reader.ReadLine()){}
        switch($url){
          '/shrnbshr/HUBU-NetAuth/releases/latest/download/update.json' {$payload=$data}
          '/shrnbshr/HUBU-NetAuth/releases/latest/download/update.sig' {$payload=$signature}
          "/shrnbshr/HUBU-NetAuth/releases/download/v$version/HUBU-NetAuth.exe" {$payload=$bytes}
          default {throw 'Unexpected update URL'}
        }
        $crlf=[Environment]::NewLine
        $header=[Text.Encoding]::ASCII.GetBytes("HTTP/1.1 200 OK"+$crlf+"Content-Length: "+$payload.Length+$crlf+"Connection: close"+$crlf+$crlf)
        $stream.Write($header,0,$header.Length)
        $stream.Write($payload,0,$payload.Length)
      }finally{$peer.Dispose()}
    }
    if(!$proc.HasExited){throw 'Update fixture timed out'}
  }finally{$server.Stop()}
  if($proc.ExitCode){throw "Update fixture failed in $mode. Consult local error.txt"}
  if($mode -eq 'current'){
    if($requests -ne 2 -or (Get-FileHash $target).Hash -ne $original){throw 'Current version unexpectedly downloaded'}
    Write-Output 'Passed: WPF already current, no EXE download'
    continue
  }
  if($requests -ne 3){throw 'Unexpected number of update requests'}
  if($mode -eq 'tamper'){
    if((Get-Content "$work\rejected.txt" -Raw) -ne 'integrity' -or (Get-FileHash $target).Hash -ne $original){throw 'Tamper check failed'}
  }else{
    while(!(Test-Path "$work\result.txt") -and [DateTime]::UtcNow -lt $deadline){Start-Sleep -Milliseconds 100}
    Start-Sleep -Milliseconds 1700
    $result=Get-Content "$work\result.txt" -Raw
    if($mode -eq 'success' -and ($result -ne "--updated $version.0 True" -or (Get-FileHash $target).Hash -ne $digest)){throw 'Update not confirmed'}
    if($mode -eq 'rollback' -and ($result -ne '--restored 1.0.0.0 False' -or (Get-FileHash $target).Hash -ne $original)){throw 'Rollback failed'}
  }
  $until=[DateTime]::UtcNow.AddSeconds(5)
  while(Get-ChildItem -LiteralPath $work | Where-Object Name -like 'Campus client.exe.*'){
    if([DateTime]::UtcNow -gt $until){throw "Update files left behind in $mode"}
    Start-Sleep -Milliseconds 100
  }
  Write-Output "Passed: WPF check, cancel, retry, loopback $mode, original filename and cleanup"
}

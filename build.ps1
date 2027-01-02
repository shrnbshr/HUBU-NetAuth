param([switch]$Tests,[switch]$Icon,[switch]$CompileTests,[switch]$TestUpdate,[switch]$ChangjiangArt)
$ErrorActionPreference="Stop"
Set-Location -LiteralPath $PSScriptRoot
$ref = Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Reference Assemblies\Microsoft\Framework\.NETFramework\v4.8'
$sdk = (dotnet --list-sdks | Select-Object -Last 1)
$compiler = Join-Path ($sdk.Split('[')[1].TrimEnd(']')) ($sdk.Split(' ')[0]+'\Roslyn\bincore\csc.dll')
$refs = 'mscorlib','System','System.Core','System.Xml','System.Net.Http','System.Web','System.Web.Extensions','WindowsBase','PresentationCore','PresentationFramework','System.Xaml','System.Windows.Forms','System.Drawing','System.Configuration' | ForEach-Object { '/reference:'+(Join-Path $ref "$_.dll") }
$metadata=(Get-ChildItem -Path (Join-Path ([Environment]::GetFolderPath('ProgramFilesX86')) 'Windows Kits\10\UnionMetadata\10.*\Windows.winmd') | Sort-Object { [version]$_.Directory.Name } -Descending | Select-Object -First 1).FullName
$refs+=@("/reference:$metadata","/reference:$ref\Facades\System.Runtime.dll","/reference:$ref\Facades\System.Runtime.InteropServices.WindowsRuntime.dll")
if(!$metadata){throw 'Install the Windows 10 or 11 SDK to build the native Wi-Fi integration.'}
New-Item -ItemType Directory -Path 'dist','obj' -Force | Out-Null
$flags = @('/nologo','/nostdlib','/codepage:65001','/langversion:latest','/optimize+','/deterministic+','/debug-','/platform:x64')+$refs
# Render artwork only on explicit request. A normal build embeds the existing files.
if($ChangjiangArt){
  dotnet $compiler @flags /target:exe /out:obj/ChangjiangArt.exe themes/ChangjiangArt.cs
  if($LASTEXITCODE){throw 'Campus artwork tool build failed'}
  Push-Location -LiteralPath themes
  try{
    & ..\obj\ChangjiangArt.exe
    if($LASTEXITCODE){throw 'Campus artwork render failed'}
  }finally{Pop-Location}
}
if($Icon -or !(Test-Path -LiteralPath 'hubu.ico')){
  dotnet $compiler @flags /target:exe /out:obj/Icon.exe Icon.cs
  if($LASTEXITCODE){throw 'Icon tool build failed'}
  & .\obj\Icon.exe
  if($LASTEXITCODE){throw 'Icon render failed'}
}
$sources = @('Portal.cs','Storage.cs','Networks.cs','CampusHttp.cs','CampusPanel.cs','CampusSession.cs','SignIn.cs')
if(Test-Path 'App.cs'){
  $sources+=@('App.cs','Appearance.cs','Motion.cs','LogHistory.cs','LogPanel.cs','/resource:LogPanel.xaml','Tray.cs','Updates.cs','Install.cs','UpdatePanel.cs','/resource:update.pub','/resource:Tray.xaml','/resource:Window.xaml','/resource:day.png','/resource:night.png','/resource:hubu.ico','/win32icon:hubu.ico','/win32manifest:app.manifest')
  foreach($scene in 'wuchang-day','wuchang-night','changjiang-day','changjiang-night'){
    $sources+="/resource:themes/$scene.jpg,$scene.jpg"
  }
  dotnet $compiler @flags /target:winexe /main:Hubu.App /out:dist/HUBU-NetAuth.exe @sources
  if($LASTEXITCODE){throw 'Build failed'}
}
if($Tests -or $CompileTests -or $TestUpdate){
  dotnet $compiler @flags /define:TEST /target:exe /main:Hubu.Tests /out:obj/Tests.exe @sources Tests.cs NetworkTests.cs SignInTests.cs MotionTests.cs LogTests.cs UpdateTests.cs
  if($LASTEXITCODE){throw 'Test build failed'}
  if($Tests){
    & .\obj\Tests.exe
    if($LASTEXITCODE){throw 'Test failed'}
  }
  if($TestUpdate){
    & .\test-update.ps1 -Flags $flags -Sources $sources -Compiler $compiler
  }
}

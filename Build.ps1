param(
    [Parameter(Mandatory=$true)][string]$Kernel,
    [Parameter(Mandatory=$true)][string]$Output,
    [string]$Framework = 'v4.8'
)
$ErrorActionPreference = 'Stop'
$kernelPath = (Resolve-Path -LiteralPath $Kernel).Path
$refs = Join-Path ${env:ProgramFiles(x86)} "Reference Assemblies\Microsoft\Framework\.NETFramework\$Framework"
$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
$stage = [IO.Path]::GetFullPath($Output)
if (Test-Path $stage) { throw 'Choose a new output directory.' }
$source = Join-Path $PSScriptRoot 'src'
$common = Join-Path $stage 'common\bin'
New-Item -Type Directory -Path $common -Force | Out-Null
$argsBase = @('/nologo','/noconfig','/nostdlib+','/target:library','/optimize+',"/r:$kernelPath")
foreach ($assembly in 'mscorlib','System','System.Core','System.Runtime.Serialization','System.Web','System.Xml','System.Configuration','System.Net.Http','System.Web.Extensions') {
    $argsBase += "/r:$refs\$assembly.dll"
}
$contracts = Join-Path $common 'DeliveryDiagnostics.Contracts.dll'
& $csc @argsBase "/out:$contracts" "$source\Transport.cs"
if ($LASTEXITCODE) { throw 'Contracts build failed.' }
# ContentManagement additionally gets Analysis.cs: the heuristic/remote analyzer
# only ever runs on CM, where an admin is looking at already-fetched results.
foreach ($role in 'ContentDelivery','ContentManagement') {
    $bin = Join-Path $stage "$role\bin"
    $config = Join-Path $stage "$role\App_Config\Include\DeliveryDiagnostics"
    New-Item -Type Directory -Path $bin,$config -Force | Out-Null
    $sources = if ($role -eq 'ContentDelivery') { @("$source\Delivery.cs") } else { @("$source\Management.cs", "$source\Analysis.cs") }
    & $csc @argsBase "/r:$contracts" "/out:$bin\DeliveryDiagnostics.$role.dll" @sources
    if ($LASTEXITCODE) { throw "$role build failed." }
    Copy-Item "$PSScriptRoot\config\$role.config" $config
}
$page = Join-Path $stage 'ContentManagement\sitecore\admin'
New-Item -Type Directory $page -Force | Out-Null
Copy-Item "$PSScriptRoot\page\DeliveryDiagnostics.aspx" $page
Copy-Item "$PSScriptRoot\README.md" $stage


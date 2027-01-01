#requires -Version 7.0
<#
.SYNOPSIS
编译本地 Mod，合入官方 DLL 并打包词表。游戏退出后用 -Install 单独安装上次的成品。
.EXAMPLE
.\build.ps1
.\build.ps1 -Install
#>
param(
    [switch]$Install,
    [string]$Mods = (Join-Path $PSScriptRoot '..\Release\Mods'),
    [string]$Base = 'upstream/main'
)

$ErrorActionPreference = 'Stop'
$project = Join-Path $PSScriptRoot 'p5r.accessibility'
$config = Get-Content -LiteralPath "$project\ModConfig.json" -Raw | ConvertFrom-Json
$dll = $config.ModDll
$resources = 'ModConfig.json', 'mod_words.txt', 'screen_words.txt', 'desc_SC.txt', 'desc_TC.txt'
$output = Join-Path $PSScriptRoot 'release\本地成品'

if ($Install) {
    if (Get-Process -Name P5R -ErrorAction SilentlyContinue) { throw '请先保存并退出 P5R。' }
    $destination = Join-Path $Mods $config.ModId
    foreach ($file in @($dll) + $resources) {
        Copy-Item -LiteralPath "$output\$file" -Destination $destination -Force
    }
    Write-Host "已安装 $destination"
    return
}

$ancestor = git -C $PSScriptRoot merge-base HEAD $Base
if ($LASTEXITCODE) { throw "无法确定与 $Base 的共同版本。" }
$upstream = git -C $PSScriptRoot show "$($ancestor):p5r.accessibility/ModConfig.json" | ConvertFrom-Json
$official = Join-Path $PSScriptRoot "release\官方原版-$($upstream.ModVersion)\Mods\$($config.ModId)\$dll"
$stage = Join-Path $PSScriptRoot 'release\本地编译版\p5r.accessibility'
$tool = Join-Path $PSScriptRoot 'database\tools\localbuild'
if (!(Test-Path -LiteralPath $official)) { throw "找不到官方原版 $official" }

$changes = git -C $PSScriptRoot -c core.quotePath=false diff --name-only --diff-filter=ACMR $ancestor -- 'p5r.accessibility/*.cs'
if ($LASTEXITCODE) { throw "无法比较源码与 $Base" }
$added = git -C $PSScriptRoot -c core.quotePath=false ls-files --others --exclude-standard -- 'p5r.accessibility/*.cs'
if ($LASTEXITCODE) { throw '读取新增源码失败。' }
$files = @($changes; $added) | Where-Object { $_ } | ForEach-Object { Join-Path $PSScriptRoot $_ }

dotnet build "$project\p5r.accessibility.csproj" -c Release -o $stage "-p:RELOADEDIIMODS=$Mods" -p:DebugType=portable -p:NuGetAudit=false --nologo
if ($LASTEXITCODE) { throw 'Mod 编译失败。' }
dotnet run --project $tool -c Release -p:NuGetAudit=false -- $official "$stage\$dll" "$stage\merged.dll" $Mods @files
if ($LASTEXITCODE) { throw '合并或检查 DLL 失败。' }

[void][IO.Directory]::CreateDirectory($output)
foreach ($file in $resources) {
    Copy-Item -LiteralPath "$stage\$file" -Destination $output -Force
}
Move-Item -LiteralPath "$stage\merged.dll" -Destination "$output\$dll" -Force
Write-Host "编译完成 $output"

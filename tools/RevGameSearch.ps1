param(
    [ValidateSet("search", "index", "folders")]
    [string]$Mode = "search",
    [string]$Query,
    [string]$Scope = "GameScripts",
    [ValidateRange(1, 100000)]
    [int]$Limit = 60
)

# 从检查器目录启动，沿用仓库固定的 .NET 8 SDK 和 Roslyn，无需加载 Unity。
$repo = (Resolve-Path -LiteralPath (Join-Path $PSScriptRoot "..")).Path
$project = Join-Path $PSScriptRoot "RevPolicy/CSharp"
if ($Mode -eq "search" -and [string]::IsNullOrWhiteSpace($Query)) {
    throw "搜索请传 -Query；列目录或输出完整索引用 -Mode folders 或 -Mode index。"
}
$indexArgs = @($Mode, $repo)
if ($Mode -eq "search") {
    $indexArgs += @($Query, $Scope, $Limit)
} else {
    $indexArgs += $Scope
}
Push-Location -LiteralPath $project
try {
    & dotnet run -- @indexArgs
    $result = $LASTEXITCODE
} finally {
    Pop-Location
}
exit $result

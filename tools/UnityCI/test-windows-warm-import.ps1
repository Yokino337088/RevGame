# 在独立进程中替换预热脚本的进程启动和等待，保留日志判定与清理路径。
$ErrorActionPreference = 'Stop'
$source = Get-Content -LiteralPath "$PSScriptRoot/windows-warm-import.ps1" -Raw
$hook = [scriptblock]::Create($source.Replace('Start-Process -FilePath', 'New-RevMockEditor -FilePath').Replace('Start-Sleep -Seconds', 'Save-RevMockDelay -Seconds'))

# 记录恢复间隔，避免在 CI 的脚本检查中实际等待。
function Save-RevMockDelay([int]$Seconds)
{
    $state.Delays.Add($Seconds)
}

# 每次只写本次启动的日志，退出码随响应变化。
function New-RevMockEditor
{
    $response = $Responses[$state.Index++]
    $text = if ($response -eq 0) { 'Import complete' }
            elseif ($response -eq 2) { 'The .meta file Assets/BattleService.PieceAttacks.cs.meta does not have a valid GUID and its corresponding Asset file will be ignored' }
            elseif ($response -eq 1) { 'error CS1061' }
            else { "An error occurred while resolving packages:`ncom.unity.collections (dependency): Request [GET https://packages.unity.com/com.unity.collections] failed with status code [$response]" }
    Set-Content -LiteralPath $logPath -Value $text
    $process = [pscustomobject]@{ Handle = 1; ExitCode = [int]($response -ne 0) }
    $process | Add-Member ScriptMethod WaitForExit {}
    return $process
}

# 同时检查启动次数、等待序列和最终退出码，防止多重试或吞掉失败。
function Test-RevWarmSequence([int[]]$Responses, [string]$Delays, [int]$ExpectedExit)
{
    $state = @{ Index = 0; Delays = [Collections.Generic.List[int]]::new() }
    $unityArgs = @('-logfile', '-')
    . $hook
    if ($state.Index -ne $Responses.Count -or ($state.Delays -join ',') -ne $Delays -or $BUILD_EXIT_CODE -ne $ExpectedExit)
    {
        throw "Unexpected Windows warm import result for $Responses"
    }
}

Test-RevWarmSequence @(503, 0) '15' 0
Test-RevWarmSequence @(429, 502, 0) '15,45' 0
Test-RevWarmSequence @(503, 503, 503) '15,45' 1
Test-RevWarmSequence @(503, 1) '15' 1
Test-RevWarmSequence @(404) '' 1
Test-RevWarmSequence @(1) '' 1

# 在独立目录模拟本次正式包的真实警告。合法 GUID 只重扫一次，坏 GUID 不得靠重试掩盖。
$previousRoot = $env:UNITY_PROJECT_PATH
$fixture = Join-Path ([IO.Path]::GetTempPath()) ("RevMeta-" + [Guid]::NewGuid().ToString("N"))
$assets = Join-Path $fixture 'Assets'
$file = Join-Path $assets 'BattleService.PieceAttacks.cs'
try
{
    [IO.Directory]::CreateDirectory($assets) | Out-Null
    $env:UNITY_PROJECT_PATH = $fixture
    Set-Content -LiteralPath $file -Value '// fixture'
    Set-Content -LiteralPath "$file.meta" -Value 'guid: b0d141332d2100249ab9baed882c465f'
    Test-RevWarmSequence @(2, 0) '' 0
    Test-RevWarmSequence @(2, 2) '' 1
    Test-RevWarmSequence @(2, 1) '' 1
    Set-Content -LiteralPath "$file.meta" -Value 'guid: invalid'
    Test-RevWarmSequence @(2) '' 1
}
finally
{
    $env:UNITY_PROJECT_PATH = $previousRoot
    [IO.File]::Delete("$file.meta")
    [IO.File]::Delete($file)
    if ([IO.Directory]::Exists($assets)) { [IO.Directory]::Delete($assets) }
    if ([IO.Directory]::Exists($fixture)) { [IO.Directory]::Delete($fixture) }
}

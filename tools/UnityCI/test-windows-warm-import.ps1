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

# 在 Windows 预热和 Player 构建容器中执行。Unity 偶尔会在初次扫描时跳过有合法 GUID 的脚本。
# 只复核日志点名的文件，不生成 GUID，不改写任何脚本或元数据内容。
function Get-RevWarmScriptMetadata([string]$LogPath, [string]$ProjectRoot) {
    $pattern = 'The \.meta file (Assets/[^\r\n]+?\.cs\.meta) does not have a valid GUID and its corresponding Asset file will be ignored'
    $warnings = Select-String -LiteralPath $LogPath -Pattern $pattern -Encoding UTF8
    $paths = @($warnings | ForEach-Object { $_.Matches[0].Groups[1].Value } | Sort-Object -Unique)
    foreach ($relative in $paths) {
        if ($relative -match '(^|/)\.\.(/|$)|[:\\]') { throw 'Invalid Unity asset path' }
        $meta = Join-Path $ProjectRoot $relative
        $scriptPath = $meta.Substring(0, $meta.Length - 5)
        $lines = @(Get-Content -LiteralPath $meta -Encoding UTF8 -ErrorAction Stop | Where-Object { $_ -match '^guid:' })
        if ($lines.Count -ne 1 -or $lines[0] -cnotmatch '^guid: (?!0{32})[0-9a-f]{32}\s*$' -or
            !(Test-Path -LiteralPath $scriptPath -PathType Leaf)) {
            throw "Invalid script or GUID on disk: $relative"
        }
        $meta
    }
}

# 仅识别 Unity 官方包源在依赖解析阶段返回的限流或临时服务错误。
function Test-RevWarmRegistryFailure([string]$LogPath)
{
    $pattern = 'Request \[GET https://packages\.unity\.com/[^\]\s]+\] failed with status code \[(429|500|502|503|504)\]'
    return (Select-String -LiteralPath $LogPath -SimpleMatch 'An error occurred while resolving packages:' -Quiet -Encoding UTF8) -and
        (Select-String -LiteralPath $LogPath -Pattern $pattern -Quiet -Encoding UTF8)
}

# 每次独立记录编辑器输出，避免读取之前的包源故障或 GUID 警告。
$logIndex = [array]::IndexOf($unityArgs, '-logfile')
$BUILD_EXIT_CODE = 1
# 网络恢复和合法 GUID 复扫各有独立次数上限，最多启动四次。
$registryRetries = 0
$metadataRetried = $false
for ($attempt = 1; $attempt -le 4; $attempt++) {
    $logPath = $null
    try {
        if ($logIndex -lt 0 -or ($attempt -eq 1 -and $unityArgs[$logIndex + 1] -ne '-')) {
            throw 'Unexpected Unity log arguments'
        }
        $logPath = [IO.Path]::GetTempFileName()
        $unityArgs[$logIndex + 1] = '"' + $logPath + '"'
        $unityProcess = Start-Process -FilePath "$Env:UNITY_PATH/Editor/Unity.exe" -ArgumentList $unityArgs -PassThru -NoNewWindow -ErrorAction Stop
        # 在进程退出前持有句柄，确保 Windows PowerShell 能读到真实退出码。
        $unityHandle = $unityProcess.Handle
        $unityProcess.WaitForExit()
        $BUILD_EXIT_CODE = $unityProcess.ExitCode
        Get-Content -LiteralPath $logPath -Encoding UTF8 -ReadCount 256 | ForEach-Object { Write-Output $_ }
        $metas = @(Get-RevWarmScriptMetadata $logPath $Env:UNITY_PROJECT_PATH)
        if ($BUILD_EXIT_CODE -eq 1 -and $registryRetries -lt 2 -and (Test-RevWarmRegistryFailure $logPath))
        {
            # 在同一容器内复用已下载的包，重试耗尽后保留 Unity 的失败码。
            $delaySeconds = @(15, 45)[$registryRetries]
            $registryRetries++
            Write-Output "Unity registry temporarily unavailable. Retrying Windows import in $delaySeconds seconds ($registryRetries/2)."
            Start-Sleep -Seconds $delaySeconds
            continue
        }
        if (!$metas.Count) { break }
        if ($BUILD_EXIT_CODE -ne 1 -or $metadataRetried) {
            if ($BUILD_EXIT_CODE -eq 0) { $BUILD_EXIT_CODE = 1 }
            break
        }
        # 让下次 AssetDatabase 扫描重新读取受影响的条目，保留其它导入缓存。
        $metadataRetried = $true
        foreach ($meta in $metas) {
            Write-Output "Retrying Windows import once after verifying $meta"
            [IO.File]::SetLastWriteTimeUtc($meta, [DateTime]::UtcNow)
        }
    }
    catch {
        # 交回 GameCI 统一归还许可证，再让入口以失败码退出。
        $BUILD_EXIT_CODE = 1
        Write-Output "Windows import check failed: $($_.Exception.Message)"
        break
    }
    finally {
        if ($logPath) { Remove-Item -LiteralPath $logPath -Force -ErrorAction SilentlyContinue }
    }
}

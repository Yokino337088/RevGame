# 所有路径相对脚本位置，仓库换盘符或其他开发者克隆后无需修改协议工具配置。
$ErrorActionPreference = 'Stop'
$protocolToolDirectory = Join-Path $PSScriptRoot 'Tools/ProtocolExportTool'
Push-Location $protocolToolDirectory
try
{
    dotnet Fantasy.ProtocolExportTool.dll export --silent
    if ($LASTEXITCODE -ne 0)
    {
        throw 'Fantasy 协议导出失败。'
    }
    # 导出器的池化提前返回为单行语句。只整理新增推送类及内网已有规范化区域，保持再次导出可复现。
    foreach ($relative in @('Server/Entity/Generated/Protocol/InnerMessage.cs',
        'Server/Entity/Generated/Protocol/OuterMessage.cs',
        '../../RevGame_Client/UnityProject/RevGame.Unity/Assets/GameScripts/Pvp/Protocol/OuterMessage.cs'))
    {
        $file = Join-Path $PSScriptRoot $relative
        $source = [System.IO.File]::ReadAllText($file)
        $pattern = if ($relative.EndsWith('InnerMessage.cs')) { 'G2B_GoDuelRequest|B2G_GoDuelResponse|G2B_GoDuelSeatChanged|G2B_GoBattleReadyRequest|B2G_GoBattleReadyResponse|B2G_DuelPush' } else { 'G2C_DuelPush|C2G_DuelStream|G2C_DuelStream' }
        $source = [regex]::Replace($source, "(?ms)^    public partial class ($pattern) : .*?^    }", {
            param($match)
            $body = $match.Value -replace '[ \t]+(?=\r?\n)', ''
            if ($match.Groups[1].Value -match '_Duel(Push|Stream)$')
            {
                $body = $body.Replace('if (!IsPool()) return;', "if (!IsPool())`n            {`n                return;`n            }")
            }
            return $body
        })
        [System.IO.File]::WriteAllText($file, $source, [System.Text.UTF8Encoding]::new($false))
    }
}
finally
{
    Pop-Location
}

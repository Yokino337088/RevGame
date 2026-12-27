<#
.SYNOPSIS
    生成测试渠道签名补丁并在指定私网地址只读共享，按 Ctrl+C 结束。
.EXAMPLE
    ./tools/RevPatchPreview.ps1 -Platform PC
.EXAMPLE
    ./tools/RevPatchPreview.ps1 -Platform Android -Address 192.168.1.20
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)][ValidateSet("Android", "PC")][string]$Platform,
    [string]$Address = "127.0.0.1",
    [ValidateRange(1,65535)][int]$Port = 8765,
    [string]$KeyFile = "",
    [string]$Notes = "局域网签名预览，仅替换游戏逻辑。"
)

$ErrorActionPreference = "Stop"
$root = Split-Path -Parent $PSScriptRoot
$venv = Join-Path $root ".codex/work/revpatch/py"
$python = Join-Path $venv "Scripts/python.exe"

# 签名工具只装到本机忽略目录，不改变项目的 Unity 依赖、用户的全局 Python 或系统防火墙。
if (-not (Test-Path -LiteralPath $python -PathType Leaf))
{
    & py -3 -m venv $venv
    if ($LASTEXITCODE -ne 0)
    {
        throw "创建预览环境失败，请安装 64 位 Python 3.11 或更高版本。"
    }
}
& $python -B -c "import importlib.util,sys;sys.exit(0 if importlib.util.find_spec('cryptography') else 1)"
if ($LASTEXITCODE -ne 0)
{
    & $python -m pip install --disable-pip-version-check --no-input --only-binary=:all: cryptography==46.0.5
    if ($LASTEXITCODE -ne 0)
    {
        throw "安装签名工具失败，未启动预览服务。"
    }
}

# 输入只能是密钥文件的路径。没有显式路径时由 Python 调用当前用户的 DPAPI。
$arguments = @("-B", (Join-Path $PSScriptRoot "UnityCI/revpatch_preview.py"), "--platform", $Platform,
    "--host", $Address, "--port", $Port, "--notes", $Notes)
if ($KeyFile)
{
    $arguments += @("--key-file", (Resolve-Path -LiteralPath $KeyFile).Path)
}
& $python @arguments
if ($LASTEXITCODE -ne 0)
{
    throw "RevPatch 预览未能完成，请检查本机地址、端口和独立的预览密钥。"
}

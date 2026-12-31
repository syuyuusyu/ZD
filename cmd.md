# ZD 常用命令

在项目根目录 `C:\code\project\ZD` 打开 PowerShell。开发环境为 .NET 10 SDK 和 Godot 4.8 .NET。

## 编译并启动

日常开发用这两行，无需设置环境变量。第一行编译成功后再运行第二行。把两条命令用空格拼在同一行会报 `MSB1008`。

```powershell
dotnet build ZD.csproj
godot --path .
```

已编译时可单独使用以下命令，按需选一条。

```powershell
# 窗口模式启动
godot --path . --windowed --resolution 1280x720

# 打开 Godot 编辑器
godot --editor --path .

# 运行已经导出的 Windows 版
.\build\windows\ZD.exe
```

同机联机试玩时，在两个 PowerShell 窗口各运行一次窗口启动命令。按 F2，房主创建新局，来宾填写 `127.0.0.1` 和相同端口，默认端口为 `24680`。

## 导出 Windows 版

先安装与 Godot 4.8 .NET 匹配的导出模板，关闭正在运行的发布版。使用项目已有的 `Windows Desktop` 预设。本机无窗口导出曾崩溃，以下命令使用窗口模式。

```powershell
New-Item -ItemType Directory -Path .\build\windows -Force
godot --windowed --path . --export-release "Windows Desktop" build/windows/ZD.exe
```

确认导出成功后，打包整个发布目录。以下命令会覆盖同名 ZIP。发给队友后需要完整解压，保留 EXE、PCK 和数据目录。

```powershell
Compress-Archive -Path .\build\windows\* -DestinationPath .\build\ZD-Windows-x64.zip -Force
```

## 单项测试 · PowerShell

先编译。测试时在单独的 PowerShell 窗口运行第一行，避免占用编辑器 MCP 端口。其余命令按需选择，关闭该窗口后设置失效。

```powershell
$env:GODOT_MCP_RUNTIME = '0'

# 启动冒烟，正常输出 ZD_BOOT_OK
godot --headless --path . --quit-after 2

# 随机地图、双人布局、联机房间
godot --headless --path . res://tests/RandomMapTests.tscn
godot --headless --path . res://tests/RandomMapTests.tscn -- --coop
godot --headless --path . res://tests/LanTests.tscn -- --random-room

# 建造、战斗、尸潮、跃尸翻墙
godot --headless --path . res://tests/BuildingTests.tscn
godot --headless --path . res://tests/CombatTests.tscn
godot --headless --path . res://tests/HordeTests.tscn
godot --headless --path . res://tests/VaultTests.tscn

# 打开翻墙演示，空格播放或暂停，英文句点单步，R 重置
godot --path . --windowed res://tests/VaultDemo.tscn
```

## 自动回归 · Git Bash

在项目根目录打开 Git Bash。使用本机 WinGet 版 Godot 时，先在当前 Git Bash 窗口执行一次以下代码，让脚本能调用控制台程序并正确读取 Windows 日志。

```bash
godot() {
    set -o pipefail
    "$(cygpath -u "$LOCALAPPDATA")"/Microsoft/WinGet/Packages/GodotEngine.GodotEngine.Mono_*/Godot_v4.8-stable_mono_win64/Godot_v4.8-stable_mono_win64_console.exe "$@" | sed -u 's/\r$//'
}
export -f godot
```

```bash
# 启动冒烟、网络回环、确定性回放
bash tests/smoke.sh
bash tests/loopback.sh
bash tests/replay.sh

# 双进程联机，依次为分区、同区、同区性能采样
bash tests/lan-match.sh --random
bash tests/lan-match.sh --random --shared
bash tests/lan-match.sh --random --shared --side=200 --profile

# 纯模拟性能基线，去掉 --headless 可同时测绘制
bash tests/performance.sh --headless
```

## PowerShell 找不到 godot 时

本机通过 WinGet 安装了 Godot 4.8 .NET。若提示找不到 `godot`，可在当前 PowerShell 窗口设置临时别名，再检查版本。

```powershell
Set-Alias -Name godot -Value (Resolve-Path "$env:LOCALAPPDATA\Microsoft\WinGet\Packages\GodotEngine.GodotEngine.Mono_*\Godot_v4.8-stable_mono_win64\Godot_v4.8-stable_mono_win64_console.exe").Path
godot --version
```

# Windows x64 构建与测试

## 准备环境

- Windows 10 或 11 x64，.NET Framework 4.8。原有脚本使用系统自带的 64 位 .NET Framework C# 编译器。
- Python 3.10 或更高版本。打包脚本只用标准库。若本机没有 `py` 启动器，可以把 `py -3` 换成对应的 `python`。
- [Rust 工具链](https://rustup.rs/)。核心使用 Rust 2024 edition，`Cargo.toml` 中的最低版本为 1.99。默认构建目标是 `x86_64-pc-windows-msvc`，需要 Visual Studio C++ 构建工具和 Windows SDK。
- 从 [Npcap 官网](https://npcap.com/#download) 分别取得驱动与 SDK。驱动用于网卡访问，SDK 提供编译所需的导入库。示例用 SDK 1.15，传给脚本的是包含 `Lib\x64\Packet.lib` 和 `Lib\x64\wpcap.lib` 的根目录。
- 首次构建需要联网下载 `core/Cargo.lock` 锁定的依赖。请在正常的 Windows 桌面会话中运行 GUI 自检。

## 构建

在项目根目录打开 PowerShell，确认本机 SDK 路径后执行。

```powershell
rustup target add x86_64-pc-windows-msvc --toolchain stable
py -3 tools\build.py --sdk "C:\SDK\npcap-sdk-1.15" --test
```

脚本调用 Cargo 的 `--locked --release` 构建，将新核心、两份许可文本和构建信息放入 ZIP。它只替换临时目录中 `Storage.cs` 的校验值，然后调用 `src\build.cmd test`。原始源码保持不变。省略 `--test` 可跳过桌面端自检。

成功后在 `dist` 中查看产物。

| 文件 | 用途 |
| --- | --- |
| `Wired.exe` | 运行入口 |
| `drcom4scut-0.6.1-scut23-x64.zip` | 与本次编译匹配的独立核心 |
| `LICENSE` 和 `COPYING3` | 随附许可文本 |

请始终配套使用同一次构建的两个运行文件。单独运行 `src\build.cmd` 会保留 2.4 原包的固定校验值，无法加载任意新编译的核心。遇到校验错误时重新构建整套文件，保留校验逻辑。自行发布二进制时请同时提供对应版本的完整源代码、修改记录、构建脚本和许可。

原 2.3 核心用 Rust 1.100.1 的 Windows GNU 工具链构建。要复用该路线，请在已配置 MinGW-w64 的环境中指定 `--target x86_64-pc-windows-gnu`。需要目标对应的 Rust 标准库和可链接的 `libsynchronization.a`。历史环境见 [核心修改记录](../core/LOCAL-CHANGES.md)。这里的默认 MSVC 构建不承诺与历史二进制逐字节相同。

## 分层测试

在任意支持 Python 3.10+ 的环境中，可先检查打包逻辑，无需驱动或校园网。

```powershell
py -3 -m unittest discover -s tests -v
```

Windows 桌面端的 `--test` 会运行虚拟凭据、临时设置、模拟掉线恢复、界面和网卡枚举等检查。不会提交校园网账号。网卡枚举检查依赖本机网卡和 Npcap 权限。

要单独运行 Rust 测试，在 PowerShell 中配置导入库。以下命令使用 MSVC 目标。

```powershell
$env:LIBPCAP_LIBDIR = "C:\SDK\npcap-sdk-1.15\Lib\x64"
$env:LIB = "$env:LIBPCAP_LIBDIR;$env:LIB"
Push-Location core
try {
    cargo test --locked --target x86_64-pc-windows-msvc --no-fail-fast
} finally {
    Pop-Location
}
```

历史版本有 3 项 Windows 更新器权限测试未通过。不要通过放宽权限检查来隐藏问题，详情见 [测试记录](CHANGES.md)。

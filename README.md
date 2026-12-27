# SCUT Wired · 华工有线

面向华南理工大学有线校园网的第三方 Windows 托盘客户端。选择网卡后可以手动连接，也可以在登录 Windows 后自动连接。窗口分别显示 EAP 认证和 UDP 会话状态，方便判断连不上网时该从哪里查起。

**桌面端 2.5 测试版 · 认证核心 2.3 · Windows 10/11 x64 · LGPL-3.0-or-later**

本项目由社区独立维护，与华南理工大学及上游项目无官方隶属关系。请在获准使用的校园网内用自己的账号连接，遵守学校的网络管理规定。

**[下载 Windows x64 成品 ZIP](https://github.com/whyn0t123/SCUT-Wired/releases/download/v2.5.0-beta.1/SCUT-Wired-2.5.0-beta.1-windows-x64.zip)** · [发布说明与 SHA-256](https://github.com/whyn0t123/SCUT-Wired/releases/tag/v2.5.0-beta.1) · [全部版本](https://github.com/whyn0t123/SCUT-Wired/releases)

## 第一次使用

1. 确认已在[学校网上营业厅](https://net.scut.edu.cn/)开通宿舍校园网，按学校分配的信息配置电脑的有线 IPv4 地址、网关和 DNS。
2. 确认电脑有 .NET Framework 4.8。下载上方成品 ZIP，完整解压到固定文件夹。`Wired.exe` 和 `drcom4scut-0.6.1-scut23-x64.zip` 必须在同一目录，内层 ZIP 无需解压。GitHub 的 **Source code** 压缩包供自行编译使用。
3. 双击 `Wired.exe`。客户端会自动检测 Npcap。若提示缺少驱动，按[下方图示](#安装-npcap)安装。检测到可用的安装时可直接继续。
4. 接好网线，让其他认证客户端正常下线并退出。选择接网线的以太网卡，点击 **离线自检**。自检使用模拟账号，不会登录校园网。
5. 输入宿舍校园网账号和密码，点击 **连接校园网**。看到“完整认证成功”后，用浏览器验证联网。

需要自动连接时，先断开，在个人电脑上勾选 **在本机加密记住密码** 和 **登录 Windows 后在托盘自动连接**，点击 **保存设置**，再连接。关闭窗口后程序仍在托盘运行。要主动下线，请先点 **断开连接**，再点 **退出程序**。

## 安装 Npcap

点击客户端的 **打开 Npcap 官网**，或直接访问 [Npcap 官方下载页](https://npcap.com/#download)。在免费版下载列表中，点红圈里的第一项 **Npcap 1.90 installer**。版本号可能更新，认准 **installer** 即可。下面的 SDK、调试符号和源码 ZIP 都不用下载。

[![Npcap 官网下载示意图，红圈标出第一行 Npcap 1.90 installer](docs/npcap-download.svg)](https://npcap.com/#download)

1. 运行下载的安装程序，保留 **Install Npcap in WinPcap API-compatible Mode** 选项。安装期间网络可能短暂中断。
2. 安装结束后回到华工有线，点 **重新检测**。如果已经关闭提示窗口，可在主界面右下角打开 **Npcap 引导**。
3. 检测通过后返回主界面，选网卡并手动连接。客户端不会自动下载或安装驱动。

暂时无法上网时，可以用手机热点下载，或用另一台电脑从官网下载后拷贝过来。已安装却提示服务异常时，先看[连接与排查](docs/USAGE.md)。

## 从源码构建

请先阅读 [Windows 构建与测试](docs/BUILD.md)。在配好 Rust、C++ 构建工具和 Npcap SDK 的 Windows x64 电脑上，从项目根目录运行以下命令。请把 SDK 路径换成本机位置。

```powershell
py -3 tools\build.py --sdk "C:\SDK\npcap-sdk-1.15" --test
.\dist\Wired.exe
```

## 它会做什么

| 场景 | 客户端行为 |
| --- | --- |
| 开机或网线恢复 | 核对网卡和 IPv4 网关，连续 5 次就绪后再启动认证。网络变化时暂停，等待用户确认。 |
| 暂时没有流量 | 不据此重拨。能否维持会话由认证核心的协议状态判断。 |
| EAP 已通过，UDP 心跳超时 | 保留已有的 EAP 状态，让 UDP 独立重试。收到明确拒绝或新认证请求时按协议处理。 |
| TUN 开启时认证域名解析异常 | 可手动启用固定认证地址。此选项只影响认证服务器的选择，默认关闭。 |
| 需要定位卡顿 | 点击 **标记卡顿**，再导出近期网卡流量、错误、丢弃和事件。分享前先脱敏。 |

“已在线”只表示客户端观测到完整认证。游戏延迟、丢包和其他应用能否访问网络还取决于各自的连接。常见问题见 [连接与排查](docs/USAGE.md)。

## 源码导航

| 路径 | 内容 |
| --- | --- |
| [src](src/) | C# WinForms 界面、会话管理、设置与离线测试 |
| [core](core/) | 基于 [SeaLoong/drcom4scut v0.6.1](https://github.com/SeaLoong/drcom4scut/tree/v0.6.1) 的 Rust 核心和锁定依赖清单 |
| [tools/build.py](tools/build.py) | 从源码构建核心、生成 ZIP，在临时副本中固定 SHA-256 并编译桌面端 |
| [tests](tests/) | 基于 Python 标准库的离线打包测试 |
| [版本和上游变更](docs/CHANGES.md) | 上游提交、修改范围、历史测试结果和已知限制 |

## 反馈与许可

欢迎提交复现步骤、脱敏的错误提示和改进建议。请勿把账号、密码、网卡标识、运行目录或整份诊断记录贴到公开 Issue。参见 [隐私与反馈](SECURITY.md) 和 [贡献指南](CONTRIBUTING.md)。

本项目使用 **GNU Lesser General Public License v3.0 or later**。详见 [LICENSE](LICENSE) 和 [COPYING3](COPYING3)。核心原作者为 SeaLoong 及上游贡献者，保留其署名和许可。Npcap 驱动与 SDK 由其提供方单独分发，本仓库不包含二者。

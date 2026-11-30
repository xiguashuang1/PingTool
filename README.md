# PingTool · IP 批量检测工具

> 导入 IP 列表批量 ping，判断设备在线状态与延迟；还能扫描网段找设备、用 ARP 找出禁 ping 的设备、查看并修改本机网卡 IP。
>
> **单文件 154 KB，零安装**：目标电脑只要是 Windows 7 SP1 及以上，拷过去双击就能用。
> 不需要装 .NET / Python / Office，不需要管理员权限（仅改网卡和抓包需要，会自动弹 UAC）。

![批量检测](docs/screenshots/02-批量检测.png)

---

## 功能

| 页签 | 能做什么 |
|---|---|
| **单IP测试** | 敲一个（或几个）IP 测连通性与延迟；**路由追踪**看数据包经过哪些路由器、卡在哪一跳 |
| **批量检测** | 读 Excel / CSV / 文本里的 IP 列表批量 ping；结果可导出，也可**直接回写到原表**并记录检测时间 |
| **网段扫描** | 扫一整段网段，找出所有在线设备（`192.168.1.0/24` 这种写法，不写掩码按 /24 处理） |
| **ARP 发现** | 找出**禁 ping 但在线**的设备，并能拿到 MAC 地址与厂商（需同网段） |
| **被动嗅探** | 抓包看链路上到底在发什么、发给了谁（需管理员，用系统自带 pktmon，不用装 Wireshark） |
| **网卡配置** | 查看/修改本机网卡的 IP、掩码、网关、DNS；支持 DHCP 切换、单 IP 增删、**自动备份 + 一键恢复** |
| **使用说明** | 程序内自带完整手册，各功能的操作步骤、限制与常见问题 |
| **赞赏** | 扫码赞助支持继续开发（收款码随 exe 分发，仓库里不含图片） |

所有功能都提供图形界面和命令行两种用法。

## 截图

| 单IP测试 + 路由追踪 | 网段扫描 | ARP 发现 | 网卡配置 |
|---|---|---|---|
| ![](docs/screenshots/01-单IP测试与路由追踪.png) | ![](docs/screenshots/03-网段扫描.png) | ![](docs/screenshots/04-ARP发现.png) | ![](docs/screenshots/05-网卡配置.png) |

## 快速开始

**图形界面**：双击 `PingTool.exe` → 选文件或粘贴 IP → 开始检测。

**命令行**：

```cmd
REM 批量检测（Excel 的第 6 列是 IP，每个发 10 包）
PingTool.exe -i 设备清单.xlsx --col 6 -c 10 -t 1500 -o 结果.csv

REM 测试单个地址
PingTool.exe -p 192.168.1.88 -c 4

REM 扫描网段找在线设备
PingTool.exe --scan 192.168.1.0/24 -o 扫描结果.xlsx

REM 找出禁 ping 的设备（同网段专用）
PingTool.exe --arp 192.168.1.0/24

REM 路由追踪
PingTool.exe --trace 114.114.114.114 --hops 20

REM 查看本机网卡配置
PingTool.exe --nic
```

完整参数见 [`使用说明.md`](使用说明.md) 或程序内的【使用说明】页签。

## 环境要求

| 项 | 要求 |
|---|---|
| 操作系统 | Windows 7 SP1 / 8 / 10 / 11（被动嗅探需 Windows 10 1809+，因为要用 `pktmon`） |
| 运行时 | 仅需系统自带的 .NET Framework 4.5+ |
| 权限 | 大部分功能不需要；【改网卡 IP】和【被动嗅探】需要管理员（程序会自动弹 UAC 提权） |
| 网络 | 测内网地址必须在能访问该网段的机器上运行 |

**零第三方依赖**：没有 NuGet 包，没有外部库。xlsx 的读写是直接操作 zip + XML 实现的。

## 从源码编译

只需要 Windows 自带的 C# 编译器：

```cmd
build.cmd
```

会在 `dist\` 下生成 `PingTool.exe`。源码是 C# 5 语法（`csc.exe` 只支持到 C# 5），不需要装 Visual Studio 或任何 SDK。

打包：

```cmd
python make_package.py
```

## 测试

三套验证脚本，改完代码可以直接重跑：

| 脚本 | 作用 |
|---|---|
| `test/cross_validate.py` | **交叉验证**：用系统 `ping`/`tracert`/`arp`、注册表、`openpyxl` 等独立实现核对工具的结果（xlsx 逐格比对） |
| `test/edge_cases.py` | **健壮性**：空文件、损坏文件、非法参数、超大输入等，验证不崩溃且提示清晰 |
| `test/PingTool.Test.exe` | **回归**：42 项断言，覆盖全部页签；`test/build_test.cmd` 编译 |

```cmd
cd test
build_test.cmd && build_xval.cmd && build_shots.cmd
python cross_validate.py
python edge_cases.py
```

## 目录结构

```
src/            源码（23 个文件，约 7900 行）
├─ Program.cs         入口：无参开界面，有参走命令行
├─ CliRunner.cs       命令行参数与输出
├─ GuiMainForm.cs     WinForms 界面（7 个页签）
├─ PingEngine.cs      ICMP / TCP 探测引擎
├─ TargetExtractor.cs 宽松目标提取（兼容各种手写格式）
├─ IpListLoader.cs    列表解析（txt/csv/Excel）
├─ XlsxReader.cs      xlsx 读取（zip + XML 自解析）
├─ XlsxWriter.cs      xlsx 写出
├─ XlsxEditor.cs      原地修改 xlsx（回写结果用）
├─ WriteBack.cs       结果回写原表
├─ ArpScanner.cs      ARP 扫描
├─ Sniffer.cs         被动嗅探（pktmon）
├─ Traceroute.cs      路由追踪（tracert）
├─ ScanRunner.cs      网段扫描
├─ NicConfig.cs       网卡配置读写
├─ Elevation.cs       UAC 提权
├─ HelpText.cs        程序内使用说明文本
└─ ...

test/             测试资产与脚本
docs/sponsor/     赞赏码替换说明
docs/screenshots/ 界面截图
tools/crop_qr.py  收款码裁剪脚本（换码时用）
使用说明.md        详细使用手册
build.cmd         一键编译
make_package.py   一键打包
```

## 已知限制

- Windows 的 ICMP 等待粒度是 500ms：把超时设成 100ms，实际仍会等满 500ms
- ARP 扫描只在**同一网段**内有效（ARP 是二层协议）
- 被动嗅探需要 Windows 10 1809 以上（`pktmon`）
- 只支持 `.xlsx`；老式 `.xls` 请先在 Excel 里另存为 `.xlsx`

## 赞赏

如果这个工具帮到你了，欢迎扫码赞助支持我继续开发 ↓

软件内最后一个页签就是【赞赏】，点一下二维码可以复制原图，方便直接粘贴。

> 收款码图片在**编译时嵌进 exe**，仓库里不含任何图片，
> 所以别人 clone 源码也看不到你的收款码，但发布出去的 exe 带着它。



**启用方式**（三选一）：

1. **放收款码**：把图片放进 [`docs/sponsor/`](docs/sponsor/)，然后取消下面注释并改成你的链接
2. **仓库右上角按钮**：编辑 [`.github/FUNDING.yml`](.github/FUNDING.yml)，把 `custom:` 改成你的赞助地址
3. **GitHub Sponsors**（面向国际用户）：把 `FUNDING.yml` 改成 `github: 你的GitHub用户名`

<!-- 收款码图片（图片放进 docs/sponsor/ 后取消注释，并把链接换成你的）：
<p align="center">
  <a href="你的赞助链接"><img src="docs/sponsor/wechat.png" width="200" alt="微信"></a>
  &nbsp;&nbsp;&nbsp;
  <a href="你的赞助链接"><img src="docs/sponsor/alipay.png" width="200" alt="支付宝"></a>
  &nbsp;&nbsp;&nbsp;
  <a href="https://afdian.com/a/你的爱发电主页"><img src="docs/sponsor/afdian.png" width="200" alt="爱发电"></a>
</p>
-->

## 许可证

[MIT](LICENSE)

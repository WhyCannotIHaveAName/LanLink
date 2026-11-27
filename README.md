# LanLink · 同网传

在一台 Windows 电脑上复制文字或截图，到另一台按 **Ctrl+V**。需要传文件时，把文件拖进窗口，对方确认后即可保存。两台电脑可以通过局域网或经典蓝牙直连，无需账号或中转服务器。

**[下载 Windows 便携版 v1.2（ZIP）](https://github.com/WhyCannotIHaveAName/LanLink/raw/refs/heads/main/downloads/LanLink-1.2-Windows.zip)** · [English guide](#english-guide)

## 第一次连接

两台电脑都解压完整的 ZIP，保留 `LanLink.exe` 旁边的两个 DLL，分别运行程序。支持 Windows 10 / 11，需要 .NET Framework 4.6.1 或更高版本。

| 使用场景 | 等待方 | 加入方 |
| --- | --- | --- |
| 两台电脑在局域网内可以互访 | 选中正在使用的 WLAN 或以太网网卡，点「等待连接」 | 输入等待方的 IPv4 地址和四组配对码 |
| 同一 Wi-Fi 下连接超时，两台电脑相距较近 | 先在 Windows 蓝牙设置中配对两台电脑。两端都勾选「蓝牙直连」，等待方点「等待连接」 | 输入等待方显示的 12 位蓝牙地址和四组 LanLink 配对码 |

加入方点「连接此地址」。两边显示「已配对」后就能互发，任一台都可以是等待方。每次重新等待会生成新的配对码。

## 复制和传输

- **文字和截图**　两端勾选「自动同步剪贴板文字和截图」。连接后复制新内容，对端即可粘贴。想发送连接前复制的内容，点「发送当前剪贴板」。
- **文件**　拖入一个或多个文件，或点「发送文件」。接收端逐个确认，默认保存到用户目录下的 `Downloads\同网传`，可更改位置。重名文件自动编号。文件夹可先压缩再传。
- **核对同步状态**　发送端显示「已发送文字」或「已发送图片」，接收端显示「已写入本机剪贴板」后即可粘贴。日志记录类型和大小。Windows 暂时占用剪贴板时，1.2 会自动重试。

局域网模式监听等待方所选地址的 TCP `43827` 端口。如果连接超时，先确认等待方已开始监听，并允许 LanLink 通过当前网络的 Windows 防火墙。校园或访客 Wi-Fi 可能隔离终端，蓝牙模式下两台电脑可以继续使用原来的 Wi-Fi 上网。

剪贴板单次支持最多 2 MiB UTF-8 文字或 12 MiB PNG 图片。大图可作为文件传输。网络和蓝牙模式共用同一套配对及 TLS 加密传输协议。

## 从源码构建

在 Windows 上克隆或解压源码，从仓库根目录运行：

```powershell
.\build.cmd
```

脚本从本仓库的 v1.2 便携包提取原版依赖，并用 Windows 自带的 .NET Framework C# 编译器编译 `src\`。生成的 `LanLink.exe` 和两个 DLL 位于仓库根目录。第三方组件为 Bouncy Castle 2.7.0 和 32feet.NET 3.5.0.3，附带声明见 [third-party](third-party/)。

## English guide

LanLink shares text, screenshots, and files directly between two Windows PCs over LAN or Bluetooth Classic. Download the portable ZIP above, extract it on both PCs, and launch `LanLink.exe` with both DLLs beside it. The application interface is in Chinese.

1. **LAN:** On one PC, select its active network adapter and click **等待连接** (wait for connection). On the second PC, enter the first PC’s IPv4 address and four-part pairing code, then click **连接此地址** (connect).
2. **Bluetooth:** Pair the PCs in Windows Settings first. Select **蓝牙直连** on both PCs, then follow the same steps using the host’s 12-digit Bluetooth address. This also works when Wi-Fi clients cannot reach each other.
3. **Transfer:** After pairing, copy new text or a screenshot and paste it on the other PC. **发送当前剪贴板** sends the current clipboard on demand. Drop files onto the window to offer them to the other PC for acceptance.

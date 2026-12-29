<p align="center">
  <img src="previews/icon.png" width="96" height="96" alt="HUBU NetAuth 图标">
</p>

<h1 align="center">HUBU NetAuth</h1>

<p align="center">湖北大学校园网自动认证工具 · Windows 11</p>

<p align="center">
  <a href="https://github.com/shrnbshr/HUBU-NetAuth/stargazers"><img src="https://img.shields.io/github/stars/shrnbshr/HUBU-NetAuth?style=flat-square&amp;logo=github&amp;label=Stars" alt="GitHub Stars"></a>
  <a href="https://github.com/shrnbshr/HUBU-NetAuth/releases/latest"><img src="https://img.shields.io/github/v/release/shrnbshr/HUBU-NetAuth?style=flat-square&amp;label=Release&amp;color=06847C" alt="最新版本"></a>
  <a href="#从源码构建"><img src="https://img.shields.io/badge/C%23-WPF-5268A5?style=flat-square" alt="C# 和 WPF"></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-337C60?style=flat-square" alt="MIT License"></a>
</p>

<p align="center">
  <strong><a href="https://github.com/shrnbshr/HUBU-NetAuth/releases/latest/download/HUBU-NetAuth.exe">下载 Windows x64 单文件版</a></strong>　·
  <a href="https://github.com/shrnbshr/HUBU-NetAuth/releases">更新记录</a>　·
  <a href="https://github.com/shrnbshr/HUBU-NetAuth/issues">反馈问题</a>
</p>

寝室电脑一直插着网线。手机、平板先后连上校园网，回到电脑前才发现，网页又跳回了熟悉的认证页面。

**HUBU NetAuth** 就是为这种情况写的。平时它待在系统托盘里。学校认证系统确认这台电脑已经离线后，它会帮你重新登录，再检查拨号结果。电脑已经在线时，可以直接关掉主窗口，继续用网。

<p align="center">
  <img src="previews/HUBU-NetAuth-preview.gif" width="820" alt="电脑重新认证、等待拨号、恢复在线，随后查看日志并切换到深色模式">
  <br>
  <sub>一次自动重连的界面演示。IP、时间和日志均为模拟数据，演示时长不代表实际重连速度。</sub>
</p>

## 第一次连接

1. 下载 [HUBU-NetAuth.exe](https://github.com/shrnbshr/HUBU-NetAuth/releases/latest/download/HUBU-NetAuth.exe)，放在一个固定的文件夹里。接好寝室网线或连上 `HUBU-STUDENT`，双击运行。
2. 打开 **账户**，核对「自动认证范围」里的网络信息，填入平时在校园网登录页使用的上网账号和密码。点击 **保存并启用**，确认当前网络可信后再授权。
3. 回到 **概览**，确认「自动重连」已开启。希望下次登录 Windows 后也能自动运行，可以在 **设置** 里打开「开机启动」。

从网线换到 Wi-Fi，或换了网卡、网关后，如果出现「确认网络」，请到 **账户 → 信任当前网络** 重新确认。程序只在你信任的网络上提交登录信息。

> [!IMPORTANT]
> 学校的认证接口使用 HTTP，账号和密码会以明文传输。请为校园网单独设置密码，只在确认可信的校园网络上启用自动认证。

## 想把名额留给手机或平板？

右键托盘图标，关掉 **自动重连**，再到校园网认证页注销电脑。只关主窗口，程序仍会在后台运行。想让电脑重新接入时，把开关打开即可。

<p align="center">
  <img src="previews/tray-light.png" width="230" alt="浅色托盘菜单">
  <img src="previews/tray-dark.png" width="230" alt="深色托盘菜单">
</p>

学校的同时在线设备数限制仍然有效。电脑重新登录时，同一账号的其他设备可能下线。**退出程序** 会停止检测，保留当前连接。

## 什么时候会重新登录？

默认每 10 秒查询一次学校的认证状态，电脑从休眠中唤醒或网络地址变化后也会重新检测。第一次发现离线，程序会等 2 秒复查，再新建会话确认。如果这时网络已经恢复，就不会提交密码。

| 界面提示 | 可以怎么做 |
| --- | --- |
| 等待连接 | 检查网线或 Wi-Fi。当前版本识别带默认网关、IPv4 为 `10.x.x.x` 的以太网或无线网络。 |
| 状态未知 | 打开右下角的「校园网认证页」检查能否访问。使用 Clash Verge 时，确认认证地址 `122.204.223.188` 走直连，再点「重新检测」。 |
| 等待重试 | 程序会逐步延长重试间隔，运行期间每 5 分钟最多尝试 3 次。 |
| 认证暂停 | 在学校网页核对账号、处理验证码或改密要求，随后回到「账户」重新保存。 |
| 拨号异常 | 校园网认证已通过，请在认证页查看运营商的拨号状态。 |

程序不修改代理、TUN 或系统路由。概览里的「已连接」表示学校返回的认证和拨号状态正常。个别网站打不开时，程序不会因此反复登录。

## 账户、日志与更新

- **账号与密码** 由本机 Windows 凭据管理器保存，条目名为 `HUBU-NetAuth/Portal`。可在「账户」里点击「移除账户」删除。
- **偏好设置、网络信任记录和最近 200 条日志** 位于 `%LOCALAPPDATA%\HUBU-NetAuth`。日志不记录密码、Cookie 或认证响应正文。
- **检查更新** 在「设置」最下方。默认会在校园网连接后每天检查一次，有新版时「设置」旁会亮起一个小圆点。你也可以关掉自动检查，随时手动检查。
- **安装新版** 前可以先看更新内容和下载大小。点击「下载并更新」后，程序会从 GitHub 下载、校验并在原位置重启，保留账户和设置。下载途中可以取消。
- 如果旧版里没有更新入口，或程序所在的文件夹无法写入，请从托盘退出，用页首下载的 EXE 替换旧文件。移动或重命名 EXE 后，请重新开关一次「开机启动」。
- **彻底移除** 时先关闭开机启动、移除账户，再退出程序，删除 EXE 和上述本地数据目录。

提交 [Issue](https://github.com/shrnbshr/HUBU-NetAuth/issues) 时，说明版本号、网络类型和界面提示即可。请遮住姓名、学号、IP 和 MAC 地址，勿上传密码、认证请求、Cookie、令牌或抓包文件。

## 从源码构建

在 Windows 上安装 .NET SDK 和 .NET Framework 4.8 Targeting Pack，在项目根目录打开 PowerShell。

```powershell
.\build.ps1 -Tests
```

输出文件为 `dist\HUBU-NetAuth.exe`。构建时会嵌入图标、日夜插画和界面资源，测试使用模拟认证数据。运行 `.\obj\Tests.exe --motion` 可进一步检查界面过渡和托盘交互。

运行 `.\build.ps1 -TestUpdate` 可使用临时密钥和本机回环服务测试更新。测试在 `obj` 下完成，涵盖取消、重试、原位重启、回滚和文件篡改，不会替换日常使用的程序。

<details>
<summary>更新校验与发布</summary>

客户端内置 `update.pub` 公钥，先验证更新清单的 ECDSA P-256 签名，再核对 EXE 的大小、SHA-256 和版本。仅接受更高的正式版本。检查和下载均使用独立的 HTTPS 请求，不附带校园网账户、Cookie 或日志。

维护者构建后，在持有发布密钥的 Windows 账户下运行 `.\sign.ps1 -Notes <更新说明文件路径>`。说明文件使用 UTF-8 纯文本，内容会显示在更新窗口。将 `dist` 下的 `HUBU-NetAuth.exe`、`SHA256SUMS.txt`、`update.json` 和 `update.sig` 一起上传到对应的 `v主版本.次版本.修订号` 标签，附件齐全后再发布为 Latest。

</details>

<details>
<summary>只读自检与资源生成</summary>

接入校园网后，可用下面的命令检查程序启动、托盘和学校返回的在线状态。自检会访问学校认证接口，不读取已保存的密码，也不会发起登录。

```powershell
(Start-Process .\dist\HUBU-NetAuth.exe -ArgumentList '--diagnose' -PassThru -Wait).ExitCode
```

返回 `0` 表示已识别网关且学校报告本机在线，`12` 表示未确认在线或未取得网关标识，其他非零值表示自检未完成。

修改 `Icon.cs` 后运行 `.\build.ps1 -Icon` 重新生成图标。若需重绘日夜插画，可安装 Pillow 和 NumPy 后运行 `python art.py`。日常构建不依赖 Python。

</details>

---

由 [shrnbshr](https://github.com/shrnbshr) 维护，采用 [MIT 许可证](LICENSE)。本项目为个人开发的非官方工具。请仅使用自己的校园网账号，并遵守学校的网络使用规定。

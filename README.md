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
  <img src="previews/HUBU-NetAuth-preview.gif" width="820" alt="校园网掉线后从「正在重连」到「正在连接」，再变为「已连接」，随后查看日志并切换到深色模式">
  <br>
  <sub>一次自动重连的界面演示。IP、时间和日志均为模拟数据，演示时长不代表实际重连速度。</sub>
</p>

## 第一次连接

1. 下载 [HUBU-NetAuth.exe](https://github.com/shrnbshr/HUBU-NetAuth/releases/latest/download/HUBU-NetAuth.exe)，放在一个固定的文件夹里。通过网线接入校园网，或连接 `HUBU-STUDENT`、`HUBU-WLAN`，双击运行。**首次连接时，概览可能显示「网络待确认」。** 请确认已接入校园网，再按第 2 步登录。点击登录前，程序不会通过这条新连接访问学校认证服务器。
2. 在 **账户** 填入校园网账号和密码，点 **登录并启用**。程序先检查连接，确认校园网认证和拨号成功后，才会保存账户、记住这个网络并开启自动重连。平时不用打开浏览器。
3. 想让电脑开机后自己连上校园网，可以在 **设置** 打开「开机启动」。

在 **设置 → 外观** 中，可以选择默认主题、武昌校区或长江新区校区，再选择浅色、深色或跟随系统。校区主题只改变界面外观，不影响校园网识别和登录。

**更换校园网连接后如何登录？** 如果已保存账户，确认接入校园网后，在 **概览** 点击 **登录校园网** 即可，无需重新输入密码。此前已关闭的自动重连会保持关闭。

**电脑已经在线？** 程序会核对在线账号，跳过重复登录。此时无法验证新输入的密码，所以不会保存它或替换原密码。等电脑离线后，重新输入密码并点「登录并启用」即可。

**切换网络时无需手动设置。** 程序仅在已记住的校园网上自动检测。切换至其他网络后，检测自动暂停。即使新网络也使用 `10.x.x.x` 网段，程序也不会仅凭 IP 地址访问学校认证服务器。重新连接已记住的校园网后，检测自动恢复。

在 **账户 → 管理网络**，只有尚未记住的可用连接旁会显示「选择」。点选后，回到「账户」点「登录并启用」。已记住的网络可以添加备注或单独移除。每台电脑独立记忆。IP 地址或网卡编号变化、在同一网关下切换无线接入点，都无需重新授权。更换网卡、网关或无线安全设置后，或看到「旧版待确认」时，请确认已接入校园网，再点击「登录校园网」。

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

在已信任的校园网内，默认每 10 秒查询一次学校的认证状态。**关闭「自动重连」后，程序仍会检查登录状态，但不会自动登录。** 休眠唤醒、插拔网线或切换网络后，程序会先重新确认当前连接。开启自动重连时，第一次发现离线，程序会等 2 秒复查，再新建会话确认。如果这时网络已经恢复，就不会提交密码。

| 界面提示 | 可以怎么做 |
| --- | --- |
| 网络待确认 | 这条连接尚未验证。如已接入校园网，请点击「登录校园网」。使用其他网络时，无需操作。 |
| 检测已暂停 | 当前 Wi-Fi 不在支持列表中，或程序暂时无法读取网络信息。连接已记住的校园网后，检测会自动恢复。 |
| 未连接网络 | 连接 Wi-Fi 或插上网线。 |
| 未登录 | 点击「登录校园网」。已保存账户时，无需重新输入密码。 |
| 正在登录、正在重连、正在连接 | 等几秒就好，不用反复点登录。 |
| 已连接 | 电脑已经登录校园网。想让电脑掉线后自己连回来，打开「自动重连」。 |
| 等待重试 | 程序会按页面显示的时间重试。 |
| 检测失败 | 暂时查不到登录状态，程序会自动再查。 |
| 登录失败、登录暂停 | 按提示检查账号和密码。需要验证码或改密码时，点右下角「校园网认证页」。 |
| 联网失败 | 账号已登录，但没能连上网。点「校园网认证页」查看原因。 |
| 已取消、登录已停止 | 确认仍连接校园网后，再点击「登录校园网」。 |

同时连着网线和 Wi-Fi 时，优先选用已信任的有线校园网。程序将认证连接绑定到所选物理网卡和本机 IPv4，无法确认时暂停，不修改代理、TUN、DNS 或系统路由。需要网页验证时，请确认浏览器使用同一条连接。概览里的「已连接」表示学校返回的认证和拨号状态正常。个别网站打不开时，程序不会因此反复登录。

## 账户、日志与更新

- **账号与密码** 由本机 Windows 凭据管理器保存，条目名为 `HUBU-NetAuth/Portal`。点击「移除账户」会删除保存的账号和密码，**同时清空这台电脑记住的所有校园网记录**。只想移除一个网络时，请到「账户 → 管理网络」操作。
- 在 **日志** 左侧按日期选择一次登录、重连或检测异常，右侧会按时间顺序显示每一步的状态和结果。
- **偏好设置、网络信任记录和最近 200 条日志** 位于 `%LOCALAPPDATA%\HUBU-NetAuth`。日志不记录密码、Cookie 或认证响应正文。
- **检查更新** 在「设置」最下方。默认会在校园网连接后每天检查一次，有新版时「设置」旁会亮起一个小圆点。你也可以关掉自动检查，随时手动检查。
- **安装新版** 前可以先看更新内容和下载大小。点击「下载并更新」后，程序会从 GitHub 下载、校验并在原位置重启，保留账户和设置。下载途中可以取消。
- 如果旧版里没有更新入口，或程序所在的文件夹无法写入，请从托盘退出，用页首下载的 EXE 替换旧文件。如果原来开启了「开机启动」，移动或重命名 EXE 后，请在「设置」里把它关掉再打开。
- **彻底移除** 时先关闭开机启动、移除账户，再退出程序，删除 EXE 和上述本地数据目录。

提交 [Issue](https://github.com/shrnbshr/HUBU-NetAuth/issues) 时，说明版本号、网络类型和界面提示即可。请遮住姓名、学号、IP 和 MAC 地址，勿上传密码、认证请求、Cookie、令牌或抓包文件。

## 从源码构建

在 Windows 上安装 .NET SDK、.NET Framework 4.8 Targeting Pack 和 Windows 10 或 11 SDK，在项目根目录打开 PowerShell。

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

用下面的命令检查程序启动、托盘和本机网卡读取。自检不启动监测、不访问学校服务器，也不读取账户或写入日志。

```powershell
(Start-Process .\dist\HUBU-NetAuth.exe -ArgumentList '--diagnose' -PassThru -Wait).ExitCode
```

返回 `0` 表示自检正常且发现已连接的物理网卡，`12` 表示未找到已连接的物理网卡，其他非零值表示自检未完成。自检结果不代表校园网在线状态。

日常构建直接嵌入已有资源，无需安装 Python。需要更新图标或插画时，可按以下方式处理。

- **应用图标**　修改 `Icon.cs` 后运行 `.\build.ps1 -Icon`。
- **默认主题**　安装 Pillow 和 NumPy 后运行 `python art.py`。
- **武昌校区**　替换 `themes/wuchang-day.jpg` 和 `themes/wuchang-night.jpg`。
- **长江新区校区**　修改 `themes/ChangjiangArt.cs` 后运行 `.\build.ps1 -ChangjiangArt`。

</details>

---

由 [shrnbshr](https://github.com/shrnbshr) 维护，采用 [MIT 许可证](LICENSE)。本项目为个人开发的非官方工具。请仅使用自己的校园网账号，并遵守学校的网络使用规定。

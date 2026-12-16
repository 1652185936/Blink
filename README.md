# <img src="Brand/Zhazha.png" width="54" alt="眨眨"> 闪记 Blink

一个用键盘就能随手记事的 Windows 桌面小窗。按 `Ctrl + Alt + Space` 唤起，直接打字，按 `Enter` 追加到清单。勾选后记录留在原位，想换顺序就拖动。

**[下载 Windows 安装包 0.3.0](https://github.com/1652185936/Blink/raw/refs/heads/main/Preview/Blink-Setup-0.3.0.msi)** · [免安装版 Blink.exe](https://github.com/1652185936/Blink/raw/refs/heads/main/Preview/Blink.exe) · [更新记录](CHANGELOG.md) · [操作说明](PRODUCT.md)

<p>
  <img src="Preview/desktop.png" alt="闪记清单与底部输入框" width="45%" align="top">
  <img src="Preview/light.png" alt="浅色模式与重要记录" width="45%" align="top">
</p>

## 开始使用

双击 MSI 安装到当前用户的开始菜单，或直接运行 `Blink.exe`。两种版本共享本地记录，切换版本前请从托盘退出闪记。当前为未签名的 Windows 预览版，需要 .NET Framework 4.8。

| 想做什么 | 操作 |
| --- | --- |
| 唤起闪记 | `Ctrl + Alt + Space` 或单击托盘图标 |
| 连续记录 | `Enter` 发送，`Shift + Enter` 换行 |
| 附图 | 在输入框或详情里连续粘贴截图，或在资源管理器多选图片后一次粘贴。点缩略图旁的 × 单独移除 |
| 记住文件位置 | 在资源管理器里复制文件或文件夹，回到闪记粘贴。点击文件名定位到原文件，点击文件夹进入该目录 |
| 查看和补充 | 点记录标题打开[详情窗](Preview/details.png)，可改标题、写正文、改期或粘贴附件。按 `Ctrl + S` 保存，`Esc` 取消 |
| 改上一条 | 输入框为空时按 `↑` 打开最近一条的详情，改完标题按 `Enter` 保存 |
| 找记录 | `Ctrl + F` 搜索，`Ctrl + D` 查看日历 |
| 整理 | 右键记录标为重要、归档或放入回收站。点击左上角「闪记」切换清单 |
| 自定义 | 点击右上角齿轮或按 `Ctrl + ,`，可修改唤起快捷键、主题、字号、贴边和发送方式 |
| 备份 | 打开「设置 → 数据」，保存完整 ZIP 备份或导出 Markdown、TXT、JSON |
| 换电脑 | 在「设置 → 账号」连接同一个闪记服务，使用相同邮箱的验证码登录 |
| 安排日期 | 输入“周五下午三点去取样”，或将记录拖到日历中的日期上 |
| 贴边收起 | 拖到屏幕左边、右边或顶部松开，移开鼠标收起，移回边缘展开 |
| 暂时隐藏或退出 | 点击 × 隐藏至托盘，右键托盘图标选择“退出闪记” |

默认在本机使用，无需登录。新用户的数据目录为 `%LOCALAPPDATA%\Blink\Notes`，旧版用户沿用 `%LOCALAPPDATA%\PocketList\Prototype`。本机记录和图片未加密，卸载会保留数据。

## 可选的账号同步

此预览版没有预设公共服务器。使用邮箱登录需要先[部署闪记服务并配置发信邮箱](Server/README.md)。在「设置 → 账号」填写可信的 HTTPS 根地址，也可通过 Windows 环境变量 `BLINK_API_URL` 指定默认地址。只在服务器上配置 SMTP 密码。

首次登录可选择复制本地记录，退出后仍可查看原件。登录后记录、日期、子任务、图片、归档和回收站自动同步。普通文件和文件夹保留在原设备，同步文件名、设备标识及引用编号。草稿和窗口设置留在本机。服务端可读取同步内容，包括正文里写下的路径。请定期另存 ZIP 备份。

<p>
  <img src="Preview/calendar.png" alt="日历与所选日期的清单" width="45%" align="top">
  <img src="Preview/account.png" alt="闪记账号与同步，使用演示账号" width="45%" align="top">
</p>

## 从源码构建

使用 Windows、Visual Studio Build Tools 中的 Roslyn C# 编译器和 .NET Framework 4.8 目标包。退出正在运行的闪记，在仓库根目录打开 PowerShell 执行以下命令。

```powershell
.\Prototype\build.ps1
.\Prototype\build.ps1 -Test
.\Installer\build.ps1
```

第一条命令生成 `Preview\Blink.exe`。第二条需要 Python 3.11 及以上，使用隔离数据、临时回环服务和模拟邮箱测试存储、窗口交互与跨设备同步。最后一条通过 Windows Installer 和 makecab 构建 MSI，并解包核对程序内容。

吉祥物是小飞鼠「眨眨」。如果修改了[滑翔姿势](Brand/Zhazha.png)或[眨眼头像](Brand/Zhazha-face.png)，编译前用 Windows PowerShell 运行 `powershell.exe -STA -File .\Brand\build-icon.ps1` 重新生成 Windows 图标和窗口用的高清头像。

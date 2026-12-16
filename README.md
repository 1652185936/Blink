# 闪记 Blink

一个用键盘就能随手记事的 Windows 桌面小窗。按 `Ctrl + Alt + Space` 唤起，直接打字，按 `Enter` 追加到清单。勾选后记录留在原位，想换顺序就拖动。

**[下载 Blink.exe](https://github.com/1652185936/Blink/raw/refs/heads/main/Preview/Blink.exe)** · [操作说明](PRODUCT.md) · [界面设计](DESIGN.md)

<p>
  <img src="Preview/desktop.png" alt="闪记清单与底部输入框" width="45%" align="top">
  <img src="Preview/calendar.png" alt="日历与所选日期的清单" width="45%" align="top">
</p>

## 开始使用

下载后双击 `Blink.exe` 即可运行。当前为未签名的 Windows 预览版，需要 .NET Framework 4.8。

| 想做什么 | 操作 |
| --- | --- |
| 唤起闪记 | `Ctrl + Alt + Space` 或单击托盘图标 |
| 连续记录 | `Enter` 发送，`Shift + Enter` 换行，`Ctrl + V` 可粘贴图片 |
| 改上一条 | 输入框为空时按 `↑`，编辑后按 `Enter` 保存 |
| 找记录 | `Ctrl + F` 搜索，`Ctrl + D` 查看日历 |
| 安排日期 | 输入“周五下午三点去取样”，或将记录拖到日历中的日期上 |
| 贴边收起 | 拖到屏幕左边、右边或顶部松开，移开鼠标收起，移回边缘展开 |
| 暂时隐藏或退出 | 点击 × 隐藏至托盘，右键托盘图标选择“退出闪记” |

记录、草稿和图片只存放在本机，未加密。新用户的数据目录为 `%LOCALAPPDATA%\Blink\Notes`，旧版用户沿用 `%LOCALAPPDATA%\PocketList\Prototype`。备份时请先退出闪记，再复制整个数据目录。当前版本没有云同步或定时提醒。

## 从源码构建

使用 Windows、Visual Studio Build Tools 中的 Roslyn C# 编译器和 .NET Framework 4.8 目标包。退出正在运行的闪记，在仓库根目录打开 PowerShell 执行以下命令。

```powershell
.\Prototype\build.ps1
.\Prototype\build.ps1 -Test
```

第一条命令生成 `Preview\Blink.exe`，第二条在独立的临时目录中测试窗口交互，使用示例数据生成截图。

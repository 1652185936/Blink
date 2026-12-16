---
name: "闪记 Blink · Windows 桌面版"
description: "Windows 轻量便签，主色随用户选择，默认深色与琥珀黄。"
colors:
  primary: "#FFD479"
  primary-hover: "#FFE09D"
  frame: "#121315"
  composer: "#1E2024"
  hover: "#FFFFFF"
  ink: "#F6F6F7"
  arrow: "#101011"
  complete: "#545457"
typography:
  body:
    fontFamily: "Segoe UI, Microsoft YaHei UI"
    fontSize: "15px"
    fontWeight: 400
  input:
    fontFamily: "Segoe UI, Microsoft YaHei UI"
    fontSize: "15px"
    fontWeight: 400
  day:
    fontFamily: "Segoe UI, Microsoft YaHei UI"
    fontSize: "12.5px"
    fontWeight: 400
rounded:
  frame: "19px"
  composer: "18px"
  tool: "24px"
  day: "12px"
spacing:
  inset: "10px"
  gutter: "11px"
components:
  toolbar-button:
    backgroundColor: "transparent"
    rounded: "{rounded.tool}"
    width: "36px"
  composer:
    backgroundColor: "{colors.composer}"
    rounded: "{rounded.composer}"
    typography: "{typography.input}"
    padding: "8px 9px"
  send:
    backgroundColor: "{colors.primary}"
    textColor: "{colors.arrow}"
    size: "35px"
  date-picker:
    padding: "0px 8px"
    rounded: "{rounded.tool}"
  day-selected:
    backgroundColor: "{colors.primary}"
    textColor: "#000000"
    size: "23px"
    rounded: "{rounded.day}"
  day-selected-hover:
    backgroundColor: "{colors.primary-hover}"
---

# 闪记 Blink · 界面设计

## Overview

**唤起就写，发一条记一件事。**

闪记的吉祥物「眨眨」是一只金黄色的小飞鼠。滑翔姿势呼应贴边面板的滑入动作，标志表情是歪头眨眼。两撮翘毛、奶油色脸颊和栗色圆耳是两种尺寸共用的特征。

<img src="Brand/Zhazha.png" width="160" alt="眨眨的滑翔姿势"> <img src="Brand/Zhazha-face.png" width="100" alt="眨眨的托盘头像">

40–256 像素的图标保留全身和卷尾，16–32 像素使用单独绘制的头像。空清单里，眨眨带着一小段弯曲的飞行轨迹出现在输入提示旁，左上角是一颗橡果。写下第一条记录后，眨眨的头像接替橡果，和清单名称一起打开清单菜单。设置页的版本号旁沿用同一张头像。

跨天清单用一颗小橡果标记「今天」分隔线的末端。勾完一项时，头像旁的星光短暂亮起，跟随 Windows 动画设置。全部记录完成后，眨眨切换到滑翔姿势。日历按选中日期判断，搜索结果不触发全部完成的姿势。图案不单独接受点击，不改变行高或输入框位置。

默认使用深色浮窗和暖黄色强调色。用户可切换浅色或跟随系统。薄荷、晴蓝、淡紫是可选强调色，浅色模式下的文字用更深的同色系。
- 上方查看清单，底部随时输入。
- 日期用圆底标出，完成情况看圆点。

## Colors

黑底衬出灰白文字。月历用暖黄圆底配黑字标出所选日，未选中的今天用黄字。日期下方有黄点表示还有待办，灰点表示全部完成，无点表示当天没有记录。

## Typography

西文用 Segoe UI，中文回退到 Microsoft YaHei UI。输入文字比正文略大，今天和所选日期用半粗体。

## Layout

初始宽度 402 DIP。高度随内容伸缩，清单和月历都可以用满当前屏幕的工作区。用户拖动顶边或右下角设定的高度单独保存，双击即可恢复自动伸缩。尺寸标记中的 1 px 对应 WPF 的 1 DIP。月历从周一开始，分七列，按实际周数排布。输入区在底部，展开时窗口尽量向上生长。长待办的手写编号独立对齐，子项缩进一层，进度条显示完成比例。

## Elevation & Depth

外框用细边和轻阴影与桌面分开。输入区靠稍亮的底色区分层次。

## Components

菜单使用独立的不透明底色，跟随深浅主题。外框圆角 12 DIP，内边距 5 DIP。分组图标在左，数量与快捷键在右。键盘焦点用细实线标示，选中项沿用用户的主题色。[深色菜单](Preview/menu.png) · [浅色菜单](Preview/menu-light.png)

顶栏左侧用清单标题展开分组与设置，右侧依次为日历、搜索、置顶、设置和关闭。悬停时图标变亮，背景保持透明。日历打开和置顶生效时，对应图标显示强调色。控件名称供屏幕阅读器使用，悬停时不弹出提示。

输入框默认一行，右侧只留纸飞机发送按钮。圆面直径 32 DIP，点击范围 36 × 36 DIP，四周各留 2 DIP。纸飞机的两道尾迹呼应眨眨耳边的短线。输入文字或添加附件后，圆面由灰色变为主题色。

输入多行文字时向上扩展，超出可视高度后出现[细滚动条](Preview/composer-scroll.png)。滑块可见宽度为 3 DIP，拖动区域为 10 DIP。右键可选图，附图时在文字上方展示[图片预览](Preview/picture.png)。按 `Enter` 发送，焦点留在输入框。按 `Shift+Enter` 换行。选日后连续发送的待办都归入该日。

[记录详情](Preview/details.png)默认居中，窗口为 990 × 690 DIP，含四周各 8 DIP 的阴影留白。工作区较小时自动缩小，右下角可手动调整。标题完整保留快速输入的文字。标题下的日期和时间共用一行，正文直接写在分隔线下方。内容过长时中间区域滚动，底部保留附件、取消和保存。[浅色详情](Preview/details-light.png)

多图按追加顺序排列，缩略图宽度不足时自动换行。[草稿](Preview/multi-draft.png)和[详情](Preview/multi-details.png)里可以逐张移除，[清单](Preview/multi-list.png)里点击缩略图可预览截图或定位本地文件。

### 账号

设置中的「账号」页承载登录、个人资料和同步状态。主清单保留快速输入。[本地模式](Preview/account-local.png)沿用滑翔的眨眨，未配置服务时展开地址栏。[登录后](Preview/account.png)头像和最近同步时间显示在页首，设备列表按需展开。其他设备的文件引用用次要文字标明「仅原设备可打开」。

主清单按原有顺序排列。相邻同日记录共用一个日期标题，只有当天记录时省略标题。月历已标明所选日，清单里只保留各条记录的具体时间。勾选框对齐正文首行，长文自然换行，手写编号保持悬挂缩进。[混合清单](Preview/mixed.png) · [窄窗口大字号](Preview/mixed-narrow.png)

图片、文件和链接排在说明下方，缩略图与正文左侧对齐。没有说明时，附件直接占用标题行。网址用末尾的小箭头表示可以打开，标题过长时优先保留域名和末段路径。文件以类型图标和文件名显示。[文件粘贴预览](Preview/files.png) · [窄窗口预览](Preview/files-small.png)

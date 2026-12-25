# Xxh-s-NAS

> 个人仓库 · 当前收录：**黑神话·像素版 修改器**

## 🎮 黑神话·像素版 修改器

为《黑神话·像素版》（PC 1.0）打造的**独立修改器 + 游戏内 BepInEx 插件**。修改器是一个置顶、不抢游戏焦点的 WinForms 窗口；点开关、拖滑杆即时生效，游戏里也可以按 `F1` 直接呼出内置面板。

适配环境：Windows 10/11 · Unity 2021.3 Mono x64 · BepInEx 5.4.23.6 · .NET Framework 4.x

![修改器预览](wukong-pixel-trainer/preview.png)

### 📦 下载

[**⬇️ 下载 v1.0.0 发布包（修改器 + 插件，约 0.7 MB）**](https://github.com/Xxh91/Xxh-s-NAS/releases/latest)

> 发布包**只包含修改器、BepInEx 插件和源码，不包含游戏本体**。游戏本体请自行准备解包版，或通过原作者「火山哥哥」的官方渠道获取。

### ✨ 功能

| 分组 | 功能 |
|---|---|
| 战斗 | 无敌模式、无限生命、一击必杀、十倍攻击、攻击倍率 1–100× |
| 身法 | 无限法力、无限气力、无限葫芦、三豆满棍势、十倍移速 |
| 成长 / 世界 | 经验倍率 1–50×、游戏速度 0.2–2.0× |
| 一键操作 | 回满状态、+10000 经验、解锁全部技能、葫芦拉满 |

游戏内热键：`F1` 面板 · `F2` 无敌 · `F3` 无限生命 · `F4` 十倍攻击 · `F5` 三豆 · `F6` 一击必杀

### 🚀 快速开始

> **本仓库不包含游戏本体。** 修改器仅适用于可加载 BepInEx 插件的「解包版」游戏（Unity 2021.3 Mono x64）；桌面上的单文件自解压 `黑神话像素版1.0PC版.exe` 不会加载插件。

1. 准备解包版游戏，把游戏文件夹命名为 `game`，确保里面有 `黑神话像素版.exe`。
2. 下载发布包（或直接下载本仓库），把 `plugin\` 里的所有内容复制到 `game\` 根目录。
3. 把 [`黑神话像素版 修改器.exe`](<wukong-pixel-trainer/黑神话像素版 修改器.exe>) 放到 `game\` 的**同级目录**。
4. 双击修改器 exe，等待顶部状态由「等待游戏…」变成「已连接」，然后就可以点开关了。

目录结构：

```text
任意文件夹\
├─ 黑神话像素版 修改器.exe
└─ game\
   ├─ 黑神话像素版.exe
   ├─ BepInEx\
   ├─ winhttp.dll
   ├─ doorstop_config.ini
   └─ .doorstop_version
```

### 📁 仓库结构

```text
Xxh-s-NAS/
├─ README.md                          本简介
└─ wukong-pixel-trainer/
   ├─ 黑神话像素版 修改器.exe          独立修改器窗口
   ├─ plugin/                         BepInEx 运行库 + 修改器插件
   ├─ src/                            修改器与插件源码（C#）
   ├─ preview.png                     界面预览
   └─ README.md                       完整使用说明 / 原理 / 常见问题
```

### 📖 更多

- 完整教程、通信原理、热键、常见问题与还原方法 → [`wukong-pixel-trainer/README.md`](wukong-pixel-trainer/README.md)
- 修改器窗口源码 → [`src/TrainerExe.cs`](wukong-pixel-trainer/src/TrainerExe.cs)
- BepInEx 插件源码 → [`src/WukongTrainer.cs`](wukong-pixel-trainer/src/WukongTrainer.cs)

### ⚠️ 说明

- 仅供单人离线娱乐与学习交流，请勿用于商业用途或任何破坏游戏公平性的场景；使用前建议备份存档。
- 修改器不修改游戏本体文件；注入内容仅为 `BepInEx\`、`winhttp.dll`、`doorstop_config.ini`、`.doorstop_version`，删除后即可恢复纯净版。
- 游戏本体版权归原作者「火山哥哥」所有，本仓库不包含游戏本体。

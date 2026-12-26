# Crystalfall 修改器 · 锁定版（Locked Edition）

[![release](https://img.shields.io/badge/release-v1.4-blue)](../../releases/latest)
[![platform](https://img.shields.io/badge/platform-Windows%2010%2F11-lightgrey)](../../releases/latest)

![界面预览](https://aka.doubaocdn.com/s/1FUBVtJssl)

《Crystalfall》单机存档修改器（C# / WinForms，.NET Framework 4.x，单文件编译，无需安装运行时）。

**这一版只开放界面红圈内的功能**：货币与等级、属性（力量/敏捷/智力）、生命与以太、应用修改。
下半部分（仓库/背包与传送门、钥匙与材料数量、核心数量、技能与伤害、人物移动速度、外观与特效、掉落爆率、天赋树）**整体锁定，灰色显示、点击无响应**，程序内不含这些功能的实现代码。

窗口最下方新增 **「解锁全部功能 / Unlock All Features」** 一栏：微信扫二维码加好友，说明来意即可开通下方全部锁定功能。

---

## 下载 / Download

到 [Releases](../../releases/latest) 下载 `CrystalfallTrainer_v1.4_locked.exe`（约 46 KB，绿色单文件，双击即用）。

> 程序清单要求管理员权限（要读写游戏进程内存，必须提权），首次运行请在 UAC 弹窗点“是”。

---

## 解锁全部功能 · 扫码加好友 / Unlock All Features

<img src="https://aka.doubaocdn.com/s/5VNC8EqyDs" width="200" alt="WeChat QR - add me to unlock">

**微信扫一扫加好友 → 说明来意 → 发你完整功能版**：仓库/背包与传送门、钥匙与材料、核心数量、技能与伤害、移动速度、外观与特效、掉落爆率、天赋树全部开放。

**WeChat:** scan the QR code to add me, tell me you want the full build, and I'll send it over — every locked section below gets unlocked.

> 同一个二维码也贴在修改器窗口最下方，打开程序拉到底部即可直接扫。
> The same QR code is also pinned at the bottom of the trainer window.

---

## 功能对照

| 功能区 | 状态 | 说明 |
| --- | --- | --- |
| 刷新/重新连接、备份存档、窗口置顶 | ✅ 可用 | 连接游戏服务器进程、备份 `save_data.json`、窗口置顶 |
| 货币与等级（Shards、天赋点、等级、升一级） | ✅ 可用 | 写入 Shards / 天赋点 / 等级，并按经验表同步总经验 |
| 属性（力量 / 敏捷 / 智力） | ✅ 可用 | 接管属性公式，面板数值不再被游戏重算覆盖 |
| 生命与以太（最大/当前、回满血蓝、锁定血蓝与属性） | ✅ 可用 | 写入血蓝上限与当前值，可 0.8 秒自动重应用 |
| 应用修改 | ✅ 可用 | 一次性把上面所有数值写进服务器端并同步客户端 |
| 底部「解锁全部功能」二维码 | ✅ 可用 | 微信扫码加好友，说明来意可开通下方锁定功能 |
| 仓库/背包、商城与传送门 | 🔒 锁定 | 灰色不可用 |
| 钥匙与材料数量（技能/解密/传送门/基础元素） | 🔒 锁定 | 灰色不可用 |
| 核心数量（堆叠） | 🔒 锁定 | 灰色不可用 |
| 技能与伤害（无冷却、伤害倍率） | 🔒 锁定 | 灰色不可用 |
| 人物移动速度 | 🔒 锁定 | 灰色不可用 |
| 外观与特效 | 🔒 锁定 | 灰色不可用 |
| 掉落爆率 | 🔒 锁定 | 灰色不可用 |
| 天赋树 | 🔒 锁定 | 灰色不可用 |

---

## 使用说明（中文）

1. **先开游戏，后开修改器**：启动《Crystalfall》，进入游戏世界并让角色真正出现在场景里。
2. 双击 `CrystalfallTrainer_v1.4_locked.exe`，UAC 提示时点“是”（必须以管理员身份运行，否则读不到游戏内存）。
3. 窗口顶部状态栏显示“未找到游戏服务器进程”是正常的，点 **刷新/重新连接**；连接成功会显示 `已连接：服务器 PID xxx，角色等级 x，Shards x`。
4. 在 **货币与等级 / 属性 / 生命与以太** 里填写想要的数值（等级 1–200，属性 0–65535，血蓝不能超过上限）。
5. 点 **应用修改**，状态栏出现“修改已应用并同步到客户端”即生效；回到游戏里看面板确认。
6. 想让血蓝和属性不被游戏慢慢扣掉，勾选 **锁定血蓝与属性**，程序每 0.8 秒重新写一次（只锁玩家自己，怪物照常掉血）。
7. 改之前建议先点 **备份存档**，会在存档目录生成 `save_data.json.bak_时间戳`；改坏了把备份改回原名即可回滚。
8. 换区域、重开游戏、重进世界后，点一次 **刷新/重新连接** 再点 **应用修改**。
9. **要解锁下方灰色功能**：把窗口拉到底部，用微信扫 **「解锁全部功能 / Unlock All Features」** 里的二维码加好友，说明来意即可获取完整功能版。

注意事项：

- 只用于**离线单机**存档，联机/排行榜场景不要用。
- 数值修改是直接写进存档的服务器端数据，改大以后不会自动还原。
- 下半部分灰色区域是锁定功能，**没有实现代码**，点击不会有任何反应，不是程序坏了。

---

## Usage (English)

1. **Start the game first.** Launch *Crystalfall*, load into the world and make sure your character is actually spawned.
2. Run `CrystalfallTrainer_v1.4_locked.exe` and accept the UAC prompt — it must run as administrator, otherwise it cannot read the game process memory.
3. The status line may say "no server process found" at first. Click **Refresh / Reconnect**; on success it shows `connected: server PID xxx, level x, Shards x`.
4. Fill in the values you want under **Currency & Level**, **Attributes** (Strength / Agility / Intellect) and **Life & Aether** (level 1–200, attributes 0–65535, current life/aether cannot exceed the max).
5. Click **Apply Changes**. The status line turns to "applied and synced to client" when it worked — check the in-game panel to confirm.
6. To stop the game from draining your life/aether, tick **Lock life, aether & attributes**. The tool re-writes them every 0.8 s and only affects your own character; monsters still take damage normally.
7. Click **Backup Save** before editing — it creates `save_data.json.bak_<timestamp>` next to your save; rename it back to `save_data.json` to roll back.
8. After changing zones, restarting the game or re-entering the world, click **Refresh / Reconnect** and then **Apply Changes** again.
9. **To unlock the greyed-out features**: scroll to the bottom of the window and scan the QR code in **"Unlock All Features"** with WeChat to add me as a friend; tell me what you need and I'll hand over the full-feature build.

Notes:

- Offline single-player saves only. Do not use it in multiplayer or on leaderboards.
- Values are written straight into the server-side save data; there is no automatic revert.
- The greyed-out lower half is **locked and not implemented**; clicks do nothing there. This is expected, not a bug.

---

## 关于源码 / About the source

本仓库**只公开界面红圈内功能的实现**（进程连接、角色数据扫描、货币/等级/属性/生命与以太读写、属性公式接管、血蓝锁定、存档备份）。
下半部分锁定功能在本仓库中只保留灰色占位控件（`MakeLockedBox` / `GroupBox.Enabled = false`），**没有任何实现代码**；底部二维码只是内联的 PNG 图片（`UnlockQrBase64`），同样不含锁定功能代码。因此任何人都能审阅、复现和重新编译出与本 Release 完全一致的 EXE。

This repository publishes **only the implementation behind the red-circled area** (process attach, stat scanning, currency/level/attribute/life-aether R/W, attribute formula takeover, life locking, save backup).
Every locked section below is merely a grey placeholder control (`MakeLockedBox` / `GroupBox.Enabled = false`) with **no implementation code**; the QR code at the bottom is just an inlined PNG (`UnlockQrBase64`) and contains no locked-feature code either. The released EXE can be fully audited and rebuilt from this source.

```
src/Memory.cs               进程连接、内存读写、角色数据扫描、货币/等级/属性/生命与以太读写
src/Trainer.cs              属性公式接管、存档备份、主界面（含灰色锁定占位与底部加好友二维码）
src/app.manifest            requireAdministrator 清单
build.bat                   csc 一键编译
.github/workflows/          push 后自动编译并发布 Release
```

### 自己编译 / Build yourself

需要 Windows + .NET Framework 4.x（系统自带 csc，不需要 Visual Studio）：

```bat
build.bat
```

或手动：

```bat
%WINDIR%\Microsoft.NET\Framework64\v4.0.30319\csc.exe /target:winexe /optimize+ /unsafe ^
  /win32manifest:src\app.manifest /out:out\CrystalfallTrainer_v1.4_locked.exe ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Management.dll ^
  src\Memory.cs src\Trainer.cs
```

---

## 免责声明

仅供个人离线单机存档修改与学习内存读写原理使用。请自行承担使用风险；因使用本工具造成的存档损坏、游戏异常或账号问题，作者不承担责任。请勿用于商业用途或在线服务。

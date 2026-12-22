# ak-rain —— 明日方舟「雨爱」外部视觉小工具

只读《明日方舟》游戏窗口画面做识别，在**本人单人兜底**时自动播放《雨爱》并循环，
**四人团灭**时改放《关羽之歌》（固定 15 秒）。

> 个人兴趣项目，非官方工具，与鹰角网络（Hypergryph）无关。

## 它做什么

| 条件 | 行为 |
| --- | --- |
| 屏幕出现【联防阶段】+ 只有「我」这一格有省略号（本人单人兜底） | 淡入播放《雨爱》并循环 |
| 四人团灭 | 播放《关羽之歌》，15 秒后自动结束 |
| 进入下一回合 / 退出战斗 | 淡出停止 |

识别靠「模板 NCC + 区域亮度/颜色统计 + 状态去抖」，没有任何注入或内存读取。

## 工作方式与边界

- 只截取游戏窗口的屏幕画面（游戏窗口位于前台时才抓屏）
- **不注入、不读内存、不改游戏文件、不联网、不发送任何输入**
- **不附带任何音频文件**（版权原因）。请自备：
  - `music/rain.mp3`
  - `music/guanyu.mp3`
  （可在 `config.json` 的 `Audio.Rain` / `Audio.Guanyu` 改成自己的路径）
- 无数字签名，首次运行可能被 Windows SmartScreen / Defender 提示，处理方式见 `Windows拦截解决.txt`

## 当前版本

**v20**（`ConfigVersion = 19`）

- 自测：`ak-rain.exe --selftest` → 61 项通过
- 实机验证：单人兜底触发正常
- 主要修复历史：

| 版本 | 内容 |
| --- | --- |
| v11 | 单人视角判据（SoloView），修队友兜底误触发 |
| v12 | 触发延迟调整（400ms） |
| v13 | 箭头亮度门槛收紧 |
| v14 | 「我在哪格」5 帧平滑 |
| v15 | 部署/选人界面排除（LEVEL 模板 NCC） |
| v16 | P1 战斗 / P2 休息区分（暖色判据） |
| v17 | 死格上的省略号不采信 |
| v19 | Unknown 格上的省略号不采信（只认 Alive 格） |
| v20 | 失焦提示浮层（左上角，不抢焦点/点击穿透）+ 托盘图标变色；修复程序把自己的窗口错锁为目标窗口 |
| — | 修复闪退（ROI 越界裁剪）、关羽漏检（压暗分支）、真「离开」图标识别 |

（v18 曾试验「槽位状态多帧投票」，实测零收益，已移除。）

## 构建

只需要 Windows 自带的 .NET Framework 4.8 编译器（`csc.exe`），**不需要 Visual Studio 或 .NET SDK**。

```bat
build.cmd
```

产物：`ak-rain.exe`（x64，winexe）。

## 运行

1. 先放好音频：`music/rain.mp3`、`music/guanyu.mp3`
2. 双击 `启动.bat`（推荐，可绕开 SmartScreen 对 exe 的拦截）或 `ak-rain.exe`
3. 把游戏窗口切到前台
4. 可右键托盘图标退出

`安装.bat` 是可选的：复制到 `%LOCALAPPDATA%\ak-rain` 并建桌面快捷方式。

## 配置（config.json）

首次运行会在 exe 同目录生成 `config.json`，常用项：

| 键 | 默认 | 说明 |
| --- | --- | --- |
| `Fps` | 10 | 抓帧频率 |
| `DebounceMs` | 400 | 槽位状态去抖（毫秒） |
| `EnableGuanyu` | true | 是否启用「团灭 → 关羽之歌」 |
| `GuanyuPlayMs` | 15000 | 关羽之歌播放时长 |
| `Audio.Volume` | 0.8 | 音量 |
| `RequireCoopPhase` | true | 需要先出现【联防阶段】 |
| `RequireSoloView` | true | 需要单人视角（自己标签 + 无翻页箭头） |
| `RequireNotDeploy` | true | 排除部署/选人界面 |
| `RequireBattlePhase` | true | 只认 P1 战斗态 |
| `IgnoreEllipsisOnDead` | true | 死格的省略号不算 |
| `RequireAliveForEllipsis` | true | 只认 Alive 格上的省略号 |
| `ShowFocusHint` | true | 窗口失焦时显示左上角提示浮层 + 托盘变色；false = 关闭 |
| `AllowBackgroundPrintWindow` | false | 失焦时是否尝试 PrintWindow（实测游戏窗口抓不到） |

## 目录结构（源码仓）

```
├── README.md
├── build.cmd              # 用系统自带 csc.exe 编译
├── src/
│   ├── Vision.cs          # 截图分析：槽位状态、省略号、模板 NCC、P1/P2
│   ├── Logic.cs           # 判定状态机（雨爱 / 关羽 / 回合切换）
│   ├── Config.cs          # 配置与迁移
│   ├── Capture.cs         # 窗口查找与抓屏
│   ├── Monitor.cs         # 抓帧循环、日志、触发快照
│   ├── MainForm.cs        # 主窗体、托盘、失焦提示
│   ├── ToastForm.cs       # 左上角提示浮层（WS_EX_NOACTIVATE + WS_EX_TRANSPARENT）
│   ├── Audio.cs / Mci.cs  # 双轨音频播放（MCI）
│   ├── Program.cs         # 入口与命令行诊断（--selftest / --replay / --image 等）
│   ├── SelfTest.cs        # 61 项自测
│   ├── Native.cs          # Win32 P/Invoke
│   ├── CoopTemplate.cs / DeployTemplate.cs / DeathTemplate.cs  # 内嵌识别模板
│   └── ...
├── 使用说明.txt            # 面向用户的中文说明（GBK 编码）
├── Windows拦截解决.txt     # SmartScreen / Defender 处理方式
├── 启动.bat                # 绿色启动
└── 安装.bat                # 安装到 %LOCALAPPDATA%\ak-rain
```

不进仓库的内容：`music/`（音频版权）、`captures/` 与 `samples/`（游戏截图）、`versions/`、`tools/`（ffmpeg 等）、编译产物、日志与个人配置。

## 命令行诊断

```
ak-rain.exe --selftest                     # 61 项自测
ak-rain.exe --replay <帧目录> 1000 1       # 回放一组帧
ak-rain.exe --image <截图.jpg>             # 分析单张截图
ak-rain.exe --windows                      # 列出可见窗口
```

## 已知限制

- **仅支持 2560×1600 分辨率**（ROI 和阈值按此分辨率标定，其他分辨率需要重新标定）
- **游戏窗口必须位于前台**：实测该 Unity/D3D 窗口在后台用 PrintWindow / BitBlt 抓不到实时画面（PrintWindow 返回 False；失焦时 BitBlt 只拿到静止缓存）
- 某些特殊界面仍可能误判，例如「作战结束」画面里「返回战场」按钮的白色特效可能被当成省略号（该格被判 Alive，现有规则挡不住）
- 仅在 Windows 10/11 上使用 .NET Framework 4.8 测试过
- 同一时间只能运行一个实例

## 免责声明

- 本项目为个人学习/兴趣用途，**非官方**，与鹰角网络及《明日方舟》开发、运营方无任何关联
- 《明日方舟》游戏画面、名称及相关素材版权归鹰角网络所有；仓库中不包含游戏音频文件
- 使用本工具产生的一切后果由使用者自行承担；请遵守游戏用户协议与相关法律法规

## 许可

本项目采用 [MIT License](LICENSE) 开源。

Copyright (c) 2026 guguluan

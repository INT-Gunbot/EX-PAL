# EX-PAL 帕尔桌宠

[English](README.md) · **简体中文**

EX-PAL 是一款 Windows 3D 桌宠。帕尔会随着音乐做动作、看视频时吃爆米花、检测到游戏时拿起手柄，也可以通过气泡和你聊天。

项目是受《盖亚奥特曼》角色帕尔启发的非官方同人作品，建模参考了 [B 站视频 BV1VN41177VT](https://www.bilibili.com/video/BV1VN41177VT)。

## 模型与动作展示

![帕尔的机械舞](docs/media/robot-dance.gif)

| 模型正面 | 表情一览 |
| --- | --- |
| ![帕尔模型正面](docs/media/front.png) | ![帕尔的多种表情](docs/media/expressions.png) |

[机械舞视频（MP4）](docs/media/robot-dance.mp4)

## 在 Windows 上运行

项目面向 Windows 10/11 x64。下载或克隆源码后，在项目目录打开 PowerShell，运行以下命令编译并启动桌宠。

```powershell
.\build_desktop.ps1
.\start-pet.cmd
```

仓库已附带运行所需的模型文件。修改模型后，可用 Blender 5.3 或更新版本运行 `.\build.ps1` 重新导出。若 Blender 未加入 PATH，可通过 `-Blender` 指定 `blender.exe` 的完整路径。

## 常用操作

| 操作 | 功能 |
| --- | --- |
| 左键单击 | 轮流播放互动动作 |
| 左键拖动 | 移动桌宠 |
| 滚动鼠标滚轮 | 调整朝向 |
| Ctrl + 滚轮 | 调节大小 |
| 鼠标中键或 Ctrl + N | 打开对话框 |
| 右键 | 选择动作、表情或打开设置 |

对话可在设置中使用自己的 API 密钥，也可接入本机的 WorkBuddy 或 DSH。语音、工作状态联动和开机启动的配置见[详细使用说明](desktop/使用说明.txt)。

## 本地数据与许可

设置、聊天记录和下载的语音模型保存在 `%LOCALAPPDATA%\EX-PAL`。API 密钥使用 Windows DPAPI 加密保存。桌宠会按你的设置与所选聊天后端通信。

项目源码采用 [MIT 许可证](LICENSE)。第三方角色形象、名称、音频和视频的权利归各权利方。随附的 Zstandard DLL 使用其[上游许可证](desktop/zstd-LICENSE.txt)。

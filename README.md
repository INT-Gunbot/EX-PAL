# EX-PAL

**English** · [简体中文](README.zh-CN.md)

**A Windows desktop companion with an animated, rigged 3D robot.** EX-PAL can react to music, video, games and local agent activity; chat, voice, expressions and motion controls are optional.

EX-PAL is an unofficial fan-made project inspired by PAL as shown in the Bilibili modeling video [BV1VN41177VT](https://www.bilibili.com/video/BV1VN41177VT). It is not affiliated with or endorsed by the rights holders of Ultraman or Gaia.

## Gallery

![EX-PAL robot dance](docs/media/robot-dance.gif)

| Front view | Expressions |
| --- | --- |
| ![Front view of EX-PAL](docs/media/front.png) | ![EX-PAL expression sheet](docs/media/expressions.png) |

[Robot dance video (MP4)](docs/media/robot-dance.mp4)

## Build and run

The repository contains source code, the editable Blender scene and the runtime character mesh. The executable and release archives are not committed.

1. Use Windows 10/11 x64 and PowerShell. To build the Windows app from the included runtime mesh, run:

   ```powershell
   .\build_desktop.ps1
   .\start-pet.cmd
   ```

2. Blender 5.3 or newer is only needed to regenerate the model and its runtime mesh. Put Blender on `PATH`, then run:

   ```powershell
   .\build.ps1
   ```

   To specify Blender explicitly:

   ```powershell
   .\build.ps1 -Blender "C:\Program Files\Blender Foundation\Blender 5.3\blender.exe"
   ```

   Or pass Blender's full path with `-Blender`. This creates `EX-PAL.blend`, exports `desktop\pal-model.bin`, and compiles `desktop\EX-PAL.exe`.

The C# app uses the Windows .NET Framework compiler and Windows WPF APIs provided by the OS. If launched from PowerShell 7, the build script automatically reruns the compiler step in Windows PowerShell 5.1.

## Optional features

- **AI chat:** Add your own API key in the app settings. Keys are stored per Windows user with DPAPI and are not part of this repository. No API key is required to build or launch the pet.
- **Local agent chat:** WorkBuddy and DSH integrations use the corresponding tools installed on the user's own computer. They are optional and are not bundled.
- **Voice:** Optional voices download their models to the user's LocalAppData folder. Online voices need an internet connection; local voices need the optional runtime/model setup described in the app's Chinese usage guide. FFmpeg must be installed and available on `PATH` for voice options that convert audio.

## Controls

The app has a Chinese usage guide at [`desktop/使用说明.txt`](desktop/使用说明.txt). Common controls include left-click for an interaction, middle-click or `Ctrl+N` to open chat, mouse wheel to rotate, and `Ctrl` + mouse wheel to resize.

## Privacy and local data

API preferences, chat transcripts, agent sessions and downloaded voice models are stored in the current user's `%LOCALAPPDATA%\EX-PAL` folder. The app does not commit or upload this data. Integrations with local agents can read files or run tools according to the user's settings and confirmations.

## Model and other asset rights

The Blender scene and runtime mesh are included at the project owner's request. The MIT license below applies to the source code only; it does not grant rights to third-party characters, names, audio, video or other artwork. The project is an unofficial fan-made recreation; confirm applicable rights before redistributing its model or packaged builds.

The bundled Zstandard DLL retains its upstream license in [`desktop/zstd-LICENSE.txt`](desktop/zstd-LICENSE.txt).

## License

Source code is released under the MIT License. See [`LICENSE`](LICENSE).

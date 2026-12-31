# Tune
**A professional desktop music player, for playing music the way a mixing engineer or a DJ does**

![Preview](https://raw.githubusercontent.com/f13T2ach/Tune/refs/heads/master/image.png)

![Platform](https://img.shields.io/badge/Platform-Windows-0078D4?style=flat-square)
![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square)
![UI](https://img.shields.io/badge/UI-WPF-68217A?style=flat-square)
![License](https://img.shields.io/badge/License-MIT-green?style=flat-square)
![Status](https://img.shields.io/badge/Status-Preview-orange?style=flat-square)

Tune is an extensible music player built on .NET. The move to Avalonia for cross-platform
support has to wait for TuneII, or for TuneLite, the C++ version.

简体中文的 README 在 English 版本结尾处。

## Getting started

Windows 10 or newer and the .NET 10 SDK. A sound card with WASAPI or DirectSound is recommended;
the player uses the system default output device.

```bash
git clone https://github.com/f13T2ach/Tune.git
cd Tune
dotnet build Tune.slnx -c Release
dotnet run --project Tune/Tune.csproj
```

To publish:

```bash
dotnet publish Tune/Tune.csproj -c Release -p:PublishProfile=FolderProfile
```

## Interface

The main screen is the player. The buttons along the bottom open the current playlist, the
playlist library, the sound tools and the settings page. The panel area on the right shows the
extra components available as `ExView`. Two triangles in its corners turn the pages, and the
header shows the name of the current panel and where it sits in the set.

ExtendView pages are real installable plugins, not types wired into the host. The bundled Jog
Wheel, Peak Meter and Spectrum examples are `.tuneplugin` packages seeded into a new plugin store
on first run. Open **Settings > Plugins** to install another package or uninstall an existing one;
both operations take effect immediately without restarting Tune. Selecting a plugin offers
**Disable (hide this page)**, which removes only its ExtendView page and keeps the package ready to
enable again. Plugins can also contribute full
application pages below their ExtendView title; `Esc` returns to the host page that opened them.
WebView2 plugins packaged as plain `.zip` archives use the same ExView and application-page experience,
including a live host bridge. Import the sample from **Settings > Developer tools**, where **LLM
support** configures the optional loopback MCP server and **Debug** provides the single toggle that
enables F12 developer tools for the current WebView2 page. Native plugins can also call
`context.Analysis.AttachMusicAsync`, run host-backed NWaves STFT/iSTFT, and execute ONNX models
through a scoped, task-queued host boundary. See
[ExtendView plugin guide](docs/extendview-plugins.md) and the
[audio analysis and ONNX host guide](docs/plugin-analysis.md) for package formats and examples.

## Operations

### Loading and playing

Press the button next to LOAD to choose a file. It shows the title of the current track and opens
the picker again when clicked. The button labelled STOP MUSIC unloads the track and leaves the
player with nothing loaded.

### Loop modes

The loop button steps through no loop, list loop, single loop and shuffle. The small icon in the
white strip under the buttons shows the current mode; clicking it resets the player to no loop.

### Two playlist buttons

The button marked LIST opens the current playlist, the one the player is playing from. The wide
button at the bottom right, showing the playlist name, opens the playlist library. They are two
different pages, and easy to confuse.

### The playlist library

Each cover in the library has two targets. Clicking the cover only opens that playlist without
starting it; the play key in the corner starts it and sets the loop mode to list loop. The empty
cover at the end is the exception: its cover opens the new playlist dialog, and its play key
clears playback and falls back to the history playlist.

### History playlist

The button next to the track title opens the history playlist. It does not appear in the library
and fills itself: each track played moves to the front, one entry per track. Starting playback
from the history page makes the history the current playlist.

### Editing a playlist

On the current playlist page, `+` adds a track from a file or from what is playing. Hovering a
row reveals its action buttons. Delete moves the track out of the playlist and saves it; the
other three are not connected yet. The buttons that play, rename, update or delete the playlist
itself are idle as well.

### Equalizer

The equalizer page has two tabs: the ten-band equalizer, and a second tab that is still empty.
The left panel edits the current preset. The pencil turns the name into an input box with confirm
and cancel; Save writes the current gains to storage and only lights up once a band has moved;
Remove applies to saved presets only; New starts an empty preset.

The picker under the name lists the saved presets plus one empty entry. Choosing the empty entry
switches the equalizer off without losing a preset. The faders on the right are the bands, with a
scale beside them for gain and centre frequency. The range of the faders follows the band limits
in the settings page.

### Effects

The effects page is a rack. Audio enters at the top and leaves at the bottom; the list in between
is the order the effects run in. Selecting a node shows its parameters on the right, each with a
control that suits its type. The row buttons move it up, down or out, and the checkbox bypasses
it. Pick an effect in the list under the rack and press `+` to add it.

The equalizer is not one of these nodes. It is a fixed processor and stays in the chain even when
the rack is empty. The ON/OFF button in the toolbar bypasses the whole chain, equalizer included,
which is the fastest way to hear the difference your changes make.

### Lyrics

Put a `.lrc` file in the same folder as the audio and give it the same name; Tune loads it by
itself. Up to three lines can be shown at once, parsed as the main lyric, the secondary lyric
(translation) and the third lyric (reading).

## Development tasks

- The analysis, song and help pages have no content yet, and neither does the second tab of the
  equalizer page.
- Sound analysis: tempo, key and repeated sections.
- Separating a track into stems and remixing it. The approach is written down in
  [Demucs_RemixEngine_ImportSolution.md](Demucs_RemixEngine_ImportSolution.md).
- Folder playlists. The playlist type exists; the import button does not.
- The playlist page needs play, rename, update and delete.
- The track row needs play next, add to playlist and more information.
- Errors and confirmations still open a message box. In-app notices would sit better in this
  interface.
- The project has no test project. Playlists, lyrics and equalizer presets are the first places
  worth covering.

## Contributing

Fork the repository, work on a branch and open a pull request. Follow the style of the code
around you (see `CRITICAL.md`), avoid new build warnings, and add tests for new behaviour where
it is practical.

## License

MIT. See [LICENSE.txt](LICENSE.txt).

## Attribution

Modified versions and distributed versions must credit the author `Sokasne Redmaple` in the
source code, and the interface of modified and distributed versions must carry a clear
attribution, or an author notice that is easy to reach.

## Contact

Repository: <https://github.com/f13T2ach/Tune>
Issues: <https://github.com/f13T2ach/Tune/issues>
Email: f12fds@163.com

---

# Tune
**像调音师或 DJ 一样播放音乐的专业桌面播放器**

![预览](https://githubproxy.cc/https://raw.githubusercontent.com/f13T2ach/Tune/refs/heads/master/image.png)

![Platform](https://img.shields.io/badge/Platform-Windows-0078D4?style=flat-square)
![.NET](https://img.shields.io/badge/.NET-10.0-512BD4?style=flat-square)
![UI](https://img.shields.io/badge/UI-WPF-68217A?style=flat-square)
![License](https://img.shields.io/badge/License-MIT-green?style=flat-square)
![Status](https://img.shields.io/badge/Status-Preview-orange?style=flat-square)

Tune 是一款专业的可拓展音乐播放器，支持声学分析、流式节目等声音功能。

## 开始使用

需要 Windows 10 或更新版本，以及 .NET 10 SDK。建议声卡支持 WASAPI 或 DirectSound；播放器使用系统默认输出设备。

```bash
git clone https://github.com/f13T2ach/Tune.git
cd Tune
dotnet build Tune.slnx -c Release
dotnet run --project Tune/Tune.csproj
```

发布命令：

```bash
dotnet publish Tune/Tune.csproj -c Release -p:PublishProfile=FolderProfile
```

## 界面

主页面右下方功能区按钮分别打开当前歌单、歌单库、声效工具和设置。主界面右侧的面板区展示了插件页面。

你可以按安装原生插件或者 WebView2 插件。包格式与开发步骤见 [ExtendView 插件指南](docs/extendview-plugins.md)，音频分析与 ONNX 接入见 [插件音频分析与 ONNX 宿主指南](docs/plugin-analysis.md)。

## 操作

### 加载与播放

按 LOAD 旁边的按钮选择文件。这个按钮显示当前曲目名，再点一次会重新打开选择框。按标着 STOP MUSIC 的按钮会停止播放。

### 循环模式

循环按钮依次切换不循环、列表循环、单曲循环、随机播放。按钮下方白色条的居中小图标始终显示当前模式，点击它会把模式换为成不循环。

### 两个歌单按钮

标着 LIST 的按钮打开当前歌单。按右下角显示歌单名的宽按钮打开歌单库。

### 歌单库

歌单库展示歌单。点击歌单封面右下播放按钮顺序播放歌曲。点击末尾的空歌单创建歌单。

### 历史歌单

曲目名旁边的按钮打开历史歌单。从历史页开始播放会把历史设为当前歌单。

### 编辑歌单

在当前歌单页，`+` 可以从文件或正在播放的曲目添加一首，该页面也可以配置歌单。

### 均衡器

均衡器页展示了可用的基础均衡器。

### 效果器

效果器页展示了一条效果链。音频从上方输入、下方输出。选中一个节点后，右侧会
出现它的参数，每种参数用各自合适的控件。行上的按钮负责上移、下移和移除，复选框旁通。在机架下方
的下拉框里选中效果，按 `+` 添加。

顶栏的 ON/OFF 按钮旁通整条链，包括均衡器。

### 歌词

把 `.lrc` 文件和音频放在同一目录、取同一个名字，Tune 会自动加载。支持最多三行的同时歌词，分别解析为主歌词，副歌词（翻译），第三歌词（经常被用显示于罗马音）。

## 开发任务

- 把曲目分离成音轨再重混，方案见
  [Demucs_RemixEngine_ImportSolution.md](Demucs_RemixEngine_ImportSolution.md)。

- 流式节目

## 参与贡献

Fork 仓库，在分支上修改，然后提交 Pull Request。跟随附近的代码风格（参照`CRITICAL.md`），不要引入新的编译警告，新增行为尽量带上测试。

## 许可证

MIT，见 [LICENSE.txt](LICENSE.txt)。

## 署名要求

要求修改版和分发版必须在源代码署作者名 `Sokasne Redmaple`，并在修改版和分发版的 UI 必须有明显署名或者不复杂可达的作者提示。

## 联系方式

仓库：<https://github.com/f13T2ach/Tune>
问题反馈：<https://github.com/f13T2ach/Tune/issues>
邮箱：f12fds@163.com

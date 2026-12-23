# DEADFRONT 1.2.0

Tune ExtendView 的 WebView2 分析面板。纯黑 dead-front 工业风格、全英文、跟随 Tune 当前曲目；原生宿主 ONNX 推理，**不再默认分析**，只有用户点击 `ANALYZE` 才启动。

![DEADFRONT 1.2.0 打开后默认待机：已有曲目，但没有分析、没有音频上下文](docs/v1.2-armed.png)

## 1.2.0 改动

### 1. 进度条加粗，状态与百分比写在条内

- 进度条从 3 px 细线改为 **30 px 高的全宽仪表条**（当前 Tune 542×446 CSS 面板实测宽 514 px）；宽窗口档位 38 px。
- 状态文字 `TRACK LOADED — Press ANALYZE`、`BEAT THIS! SMALL — Window x of y on host`、`READY — …` 和右端百分比直接排在条内，字号 10 px 粗体。
- 填充仍是**纯橙 `rgb(241,90,34)`、`background-image:none`**。文字用双层墨色：未填充区浅字，已填充区用 `clip-path` 裁出同一行深墨字，所以进度边界切过文字时两边都清楚。

![分析进行到 25%：橙色填充左段为深墨字，未填充右段为浅字](docs/v1.2-progress.png)

实测中间态：`--progress:25%`、`#progressBar.width:25%`、浅字 `rgb(221,215,204)`、反色字 `rgb(25,11,5)`，两层文本内容与百分比完全一致。

### 2. 大小节拍器：两个拍音、强拍更亮、图标随拍闪动

- 每个分析后的拍点都会驱动节拍器；重拍使用 **1760 Hz / 峰值增益 0.19 / 衰减 58 ms** 的高音重拍；普通拍使用 **1047 Hz / 峰值增益 0.085 / 衰减 40 ms** 的低音轻拍。两个短 triangle 包络音由 Web Audio 直接合成，不需要外部音频文件。
- 声音按宿主 `positionSeconds` 的插值时钟触发；接近拍点时预留 0–50 ms 的 AudioContext 调度提前量。暂停、取消、切歌、拖动位置都不会补播过去的拍子。
- 节拍器图标 `.icon-metronome` 在每次 `beat-hit` 时从熄灭态摆起并点亮；重拍 `downbeat-hit` 旋转幅度、缩放、亮度和光晕更强。旁边 `CLICK ON` 的蓝色 LED 也随拍闪。
- `CLICK ON / CLICK OFF` 是真实工作的静音开关（`aria-pressed` 同步）；关闭后图标与轨迹继续闪，但不再调度拍音。
- `AudioContext` 不随页面加载创建；仅在用户点击 `ANALYZE` 或 `CLICK ON` 的用户手势内懒创建/恢复，避免默认占用音频资源。

### 3. 分析必须手动触发

- 页面打开、插件重载、Tune 切歌时只同步曲目和时钟：清掉上一首读数，相位 `idle`，进度 `00%`，按钮显示 `ANALYZE`。
- 只有点击 `ANALYZE` 才创建宿主分析 job；按钮分析中变 `CANCEL`，完成后 `RE-ANALYZE`，失败 `RETRY`。
- 已实测：在 Tune 已暂停于某首真实曲目时重载插件，`phase:"idle", result:null, progress:"00%", button:"ANALYZE", click.context:"uninitialized"`，宿主时钟仍显示 `01:43.16 / 03:40.00`，没有任何推理。

## 实测证据

环境：Tune Debug 宿主（含上一轮新增的原生分析 bridge）、WebView2 `159.0.4402.78`、插件 `tune.web.deadfront` **1.2.0**。UI 文案无中文；`buttons=["analyzeBtn","clickBtn"]`，无 `masthead/fileInput/audio`。

1. **手动门控**：用 CDP 可信鼠标点击 `ANALYZE` 后，`AudioContext.state` 从 `uninitialized` 变 `running`，宿主才开始解码。当前真实曲目 220 s / 44.1 kHz FLAC，8 个窗口，原生宿主 ONNX 单次总耗时 **6.90 s**；界面读出 `115`、`115.38 BPM`、397 拍、104 重拍、4/4、Grid Lock 100%、`B MINOR`、Camelot `10A`、`FIT 61%`，`runtime:"Tune native ONNX Runtime (host)"`。
2. **中段进度**：推理中捕获 `KEY — Host chroma extraction`，进度 25%，橙条与浅/深双层文字均正确；结束后 `100%`，整条橙底深字。
3. **节拍器调度**：可信点击后 AudioContext 为 `running`。用与宿主相同格式的播放时钟消息推进 2.6 s，观测到 **5 次 beat-hit、2 次 downbeat-hit**；Web Audio 记录 **strong=2、weak=3、total=5**，一一对应。观测到图标计算样式在两类拍点分别为 `brightness(1.6)` 与 `brightness(1.95)`，并有不同旋转缩放矩阵。
4. **静音开关**：点 `CLICK ON → CLICK OFF`，`aria-pressed=false`、标签 `CLICK OFF`；推进同样时钟仍出现 3 次可视拍点，但已调度拍音计数保持 `5 → 5`；再点恢复 `CLICK ON`、`aria-pressed=true`。
5. **最终状态**：用 MCP `plugin_reload` 回到默认待机并重新选中页面。最终 Tune 保留用户当前曲目且保持暂停，DEADFRONT 显示 `TRACK LOADED — Press ANALYZE`、`00%`、`ANALYZE`、`CLICK ON`、`HOST ONNX · IDLE`；无结果、无 AudioContext、无推理在跑。

数值化记录：[verification-v1.2-armed.json](docs/verification-v1.2-armed.json)、[verification-v1.2-runtime.json](docs/verification-v1.2-runtime.json)；上一轮宿主 ONNX 与真实播放同步的公开测试音轨快照仍在 `docs/verification-*-host.json`。

## 版本、安装与结构

| 项 | 值 |
| --- | --- |
| manifest id / version | `tune.web.deadfront` / `1.2.0` |
| name / page title / order | `Deadfront` / `DEADFRONT` / 50 |
| 包 | [tune.web.deadfront-1.2.0.zip](../dist/tune.web.deadfront-1.2.0.zip) |
| 大小 / 条目 / 展开 | 8,066,148 字节 / 17 / 10,910,765 字节 |
| SHA-256 | `f5915274f8bebef0b67ce5cab393611db6837d3f1baab6599407164db51210c1` |
| 安装状态 | `isEnabled:true, isLoaded:true, error:null` |

```text
Tune.WebPlugins.Deadfront/
├─ plugin.json                 Deadfront 1.2.0
├─ web/
│  ├─ index.html               纯英文；加粗进度条内含双层墨字；一个分析按钮 + CLICK 开关
│  ├─ styles.css               30 px 橙条、双层剪裁字、metronome LED 动效、CLICK 键
│  ├─ js/app.js                手动分析门控；宿主时钟→拍点→AudioContext 双拍音；LED 轨迹
│  ├─ js/host-analysis.js      WebView2 Promise RPC 客户端
│  ├─ js/key-detect.js         24 调模板相关度；Node 单测
│  ├─ models/*.onnx            包内模型，由 Tune 宿主原生 ONNX Runtime 加载
│  ├─ data/readout.js          EP–133 十段官方提取向量
│  └─ icons/*.svg              KO II / EP–133 参考图标
├─ scripts/{fetch_models.py,pack_plugin.py}
├─ tests/{key-detect.test.mjs,make_fixture.py,fixtures/deadfront-120-am.wav}
└─ docs/                       1.2 截图、实测及 1.1 宿主引擎验证快照
```

插件包内**没有** ORT JS/WASM、Worker 或本地媒体播放器；只保留模型文件，由 Tune 原生宿主执行。宿主改动与性能优化详见上一轮仍有效的实现：

- `IExtendViewContext.cs`：播放状态新增曲目/位置/长度/`TrackRevision`。
- `PlaybackStatusService.cs`：宿主曲目元数据、50 ms 播放时钟事件。
- `WebView2AnalysisBridge.cs` + `HostMonoResampler.cs` + `ChromaExtractor.cs`：scoped `IAudioAnalysisHost` 的 handle RPC、WDL 重采样、宿主 chroma。
- `WebView2PluginHost.cs`：回传 `state.playback`，转发 `type:"analysis"`；文档 `docs/plugin-analysis.md`、`docs/extendview-plugins.md` 已更新。
- `dotnet build Tune.slnx -c Debug --no-restore`：0 warning / 0 error；xUnit ExtendView + Analysis **53/53**、JS 调性测试 **9/9** 通过。

重建插件：

```powershell
node --check D:\Tune\WebPlugins\Tune.WebPlugins.Deadfront\web\js\app.js
node --test D:\Tune\WebPlugins\Tune.WebPlugins.Deadfront\tests\key-detect.test.mjs
python D:\Tune\WebPlugins\Tune.WebPlugins.Deadfront\scripts\pack_plugin.py
```

1.2.0 依赖上一轮重建的 Tune Debug 宿主；旧宿主没有分析 RPC/播放时钟。宿主源码改动保留在工作树未提交。最终 MCP 调试开关恢复 `false`；用户原有其他插件启停状态未改。

## 来源与边界

- Beat This! small / mel ONNX 来自 `padenot/beat-this-rs`（MIT，许可在 `web/licenses/BeatThis-MIT.txt`）；原生 ONNX Runtime 由 Tune 宿主提供。
- KO II 图标 / EP–133 十段几何来自 `E:\KOII\ep133-atlas`，权利归 teenage engineering，本插件为独立集成。
- 节拍器是宿主时钟驱动的分析叠加音，不是独立音乐播放器；FIT 为色度模板相关系数而非概率，低拟合用沙橙色提示；节拍估计可能有一半/两倍的速度感知歧义，界面显示模型拍速。

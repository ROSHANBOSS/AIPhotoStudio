# 版本记录 / Changelog

## 0.5.1-dev.5 · Windows x64 预发布版 / Pre-release

[Windows 免安装包与校验值 / Windows ZIP and checksum](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.1-dev.5) · [升级 / Upgrade](docs/portable.md) · [上一版 / Previous release](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.0)

**从 0.5.0 更新。** 图库升级到格式 18。首次启动新版之前，请在旧版备份整库，并另存外部原片。可让新版打开独立副本试用。保存后的裁切、画笔和隐私遮挡草稿，以及已应用的编辑历史都保存在图库里。

| 变化 | 可操作的内容 |
| --- | --- |
| 图库和草稿 | 从资源管理器打开照片，拖图或粘贴截图。未完成草稿可回到相应工具；新草稿还可恢复缩放和视口位置。同一张原片可保留多个命名版本，并排比较。可选的定期恢复点在应用开启期间运行。 |
| 编辑和分享 | 添加可再编辑的文字、箭头、方框。为每张照片分别记住头像和封面取景，多规格导出，制作 2–4 张分享拼图，预览报名照的头顶留白和眼线。 |
| 人物和隐私 | 用离线指令提亮指定人物。可选模型为部分困难侧脸提供待核对的范围；确认后可调局部光色。Windows 本机 OCR 可以建议手机号和邮箱遮挡框。 |
| 画面检查 | 可切换亮度/RGB 直方图，比较同一位置的 1:1 细节，拖动曝光或蒙版强度后优先恢复清晰画面。 |

**公开 ZIP 实测。** 在未安装可选模型、离线启动的独立图库中，打开内置湖景、调整曝光并另存了 1440 × 960 成品。人像与人体美型均明确提示缺少模型，手动入口可用。另以实际 0.5.0 免安装包创建旧库，验证升级后三类草稿和已应用编辑可继续，恢复后按旧配方导出的 PNG 与 0.5.0 成品逐字节一致。[升级实测与操作步骤](docs/portable.md#升级时保留草稿)

**实测与限制。** 在同一台 Windows 主机关闭硬件加速、限制为两个逻辑处理器后，每种滑块、每版各松手 30 次。开发版 dev.4 至 dev.5 的曝光松手到清晰预览的 P95 从 173.6 降至 149.1 毫秒，蒙版从 193.2 到 192.5 毫秒。短测仍见蒙版超过 0.2 秒；间歇移动时曝光反馈 P95 从 40.5 增至 51.8 毫秒。真实低内存笔记本的表现仍待测。

从本版公开 ZIP 的独立副本启动并补齐三份可选模型后，两张此前漏检的手机照片分别检出一处夜拍侧脸和一处画边半脸范围，两张都没有得到完整五官。只见一只眼的极端裁切仍漏检；合成夜间灯点图为零候选。范围候选适合局部光色，五官塑形需要完整关键点。截图 OCR 曾漏掉小字邮箱；分享前应放大检查。HEIC 受本机解码器影响，当前按 SDR 处理，已识别的 HDR 增益图不参与导出。RAW 兼容性按机型和编码判断。[个人版进度与候选](docs/roadmap.md)

### English

**Upgrading from 0.5.0.** The preview upgrades the library to format 18. Before starting it, make an entire-library backup in 0.5.0 and copy externally referenced originals separately. To try both versions side by side, open a separate copy in the preview. Saved crop, brush and privacy drafts and the history of applied edits live in the library.

- Open photos from Explorer, drop images or paste screenshots. Resume unfinished drafts and recover the zoom and position of newly saved drafts. Name and compare multiple versions of a single original. Optional scheduled recovery points run while the app is open.
- Add editable text, arrows and boxes. Remember an avatar crop and a cover crop for the same original. Export multiple sizes, arrange 2–4 images as a collage, or frame an application photo using headroom and eye-line guides.
- Preview a local brightness change on a selected face. With optional models, review suggested outlines for some difficult profiles before adjusting light or color. Windows OCR can suggest phone and email redactions.
- Switch between luminance and RGB histograms, compare one detail at 1:1 and see the clear preview take priority when you release the exposure or mask slider.

**Public ZIP checks.** An offline launch without optional models opened the bundled landscape, adjusted exposure and exported a 1440 × 960 image. The portrait and body panels reported missing models and kept their manual controls available. A library created in the actual 0.5.0 portable app retained all three draft types and applied edits after upgrade. A PNG exported from the restored edits matched the 0.5.0 output byte for byte. [Upgrade and restore tests](docs/portable.md#keep-your-drafts-when-upgrading)

**Measurements and limits.** On one Windows PC limited to two logical CPUs with hardware acceleration disabled, each slider was released 30 times per development build. From dev.4 to dev.5, the 95th percentile for release-to-clear-preview fell from 173.6 to 149.1 ms for exposure and changed from 193.2 to 192.5 ms for mask strength. A short follow-up still saw mask waits above 0.2 seconds. Pausing between exposure movements increased input latency at the 95th percentile from 40.5 to 51.8 ms. A physical low-memory laptop still needs testing.

An extracted copy of the public ZIP with all three optional model files added suggested one area on each of two previously missed phone portraits, a dimly lit profile and a face at the frame edge. Neither yielded full landmarks. It still missed an extreme one-eye crop. A synthetic night-lights scene yielded no candidate. Outlines support local light and color edits. Face reshaping needs full landmarks. OCR missed a small-print email address. Inspect the screenshot before sharing. HEIC requires a compatible system decoder and is processed in SDR. Recognized HDR gain maps are omitted from exports. RAW compatibility depends on model and encoding. [Roadmap and proposals](docs/roadmap.en.md)

## 0.5.0 个人修图预览版

本地基线验收日期为 2026-11-26。本次 GitHub 首发面向 Windows x64，以该基线整理为源码预览版。

- 首次启动选择简体中文或 English，设置里可切换或设为每次询问。切换后照片和编辑历史保留。
- 照片可从图库移除并恢复。裁切和画笔草稿可接着修。合照可按人调整，蒙版可独立调节强度。
- 导出支持指定宽高、JPEG 体积限制和局部细节预览。手动或 AI 操作都写入同一份参数历史。
- 本地 0.5.0 基线在一台 Windows 电脑通过 134 组检查，其中 18 个实拍 RAW 文件走通导入和编辑。公开源码版单独验证了本地离线依赖构建、中英文工作区、手动曝光、中文 AI 提案和 JPEG 导出。两组验证对应不同构建。

**源码预览版的变化。** 内置示例改为合成湖景。默认使用当前 Windows 用户的应用数据目录。构建支持标准 Node、Python 和显式提供的依赖位置。已有本地稳定版保留其原数据目录。试用公开版时先开新库，如需迁移请先在旧版备份图库，并保留原片。

### 已知限制

基础编辑可用，复杂指令、人像边缘和部分交互仍在完善。RAW 支持按机型与编码模式判断，高像素文件首次打开仍需等待。HEIC 需要系统解码器。新的低配置电脑、未覆盖的设备和收费云服务仍需独立测试。

## English summary

The local 0.5.0 baseline was verified on 2026-11-26. It adds persistent language choice, recoverable library removal, resumable edit drafts, per-person adjustments and more precise exports. The baseline passed 134 checks on one Windows computer, including import and edit tests on 18 camera files.

This source preview replaces the bundled sample with a synthetic landscape and keeps app data under the current Windows user. Its offline build, Chinese and English workspace, manual exposure, a local proposal and JPEG export were checked separately. AI interpretation, difficult portrait edges, untested camera formats, low-memory PCs and paid provider endpoints still need further testing.

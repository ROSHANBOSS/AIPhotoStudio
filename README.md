# AI Photo Studio

[English](README.en.md) · [第一次修一张照片](docs/quick-start.md) · [版本变化](CHANGELOG.md) · [个人版路线图](docs/roadmap.md)

AI Photo Studio 是一款 Windows 照片编辑器。可以在本机给合照中的一个人提亮，为同一张原片保留头像和封面两种取景，或给截图加箭头和隐私遮挡。调色、裁切和导出可离线使用。助手能理解部分中英文指令，先显示要改的参数，由你确认后应用。

**[下载 Windows x64 免安装预览版 0.5.1-dev.5](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/download/v0.5.1-dev.5/AIPhotoStudio-0.5.1-dev.5-windows-x64-portable.zip)**。右键 ZIP 选择「全部提取」，再打开文件夹里的 **AIPhotoStudio.exe**。第一次可以点「打开示例」，把曝光调到 +0.45 EV，点「导出照片」另存一张 JPEG。[发布说明与 SHA-256](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.1-dev.5) · [启动与可选人物模型](docs/portable.md) · [上一公开版 0.5.0](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.0)

**从 0.5.0 升级前，先在旧版备份图库，另存原片。** 新版首次打开旧库会升级图库格式。想同时试用两版，请让新版打开独立副本。已保存的裁切、画笔和隐私草稿可以从图库继续。[升级与恢复步骤](docs/portable.md#升级时保留草稿)

![中文编辑器中的合成湖景，左侧是预设，右侧是曝光等调节项](docs/images/overview-zh.png)

## 这一版可以试什么

| 想做的事 | 到哪里操作 |
| --- | --- |
| 给截图加箭头或遮住联系方式 | 将截图粘贴进图库，在「参数 → 文字与图形标注」加文字、箭头、方框。「隐私遮挡」可用 Windows 本机文字识别找手机号和邮箱；小字可能漏检，请放大补框。 |
| 从同一张照片做头像和封面 | 在「照片版本」保留两套编辑；在「导出」为每个常用规格保存该照片的取景。还可从图库选 2–4 张做分享拼图。 |
| 接着修昨天的一笔 | 在「图库 → 未完成草稿」打开照片，继续裁切、画笔或遮挡。新保存的草稿可以记住放大位置；「图库与空间」可设置定期恢复点。 |
| 只提亮合照里的一张侧脸 | 安装可选模型后，在「人像」检测人脸并查找遗漏侧脸。核对、调整范围后再采用；只有范围的侧脸可调局部光色，五官塑形需要完整关键点。也可手动画蒙版。 |
| 看清曝光或蒙版的细节 | 在「调色 → 直方图」切换亮度和 RGB。拖动滑块时先看快速预览，松手后显示清晰画面；「1:1」可在同一位置比较修前修后。 |

RAW 兼容性取决于具体机型与编码，高像素文件首开可能需要数秒。HEIC 依赖本机解码器，当前按 SDR 显示和导出。首次使用者完成操作的用时、真实低内存笔记本的延迟仍待验证。[实测和已知限制](CHANGELOG.md)

## 反馈、源码与许可

反馈时请附软件和 Windows 版本、图片格式及复现步骤。可在状态栏预览「反馈摘要」，用合成示例说明问题。[隐私与反馈](docs/privacy.md) · [从源码构建](docs/build.md)

首方代码及素材使用 PolyForm Noncommercial 1.0.0，个人非商业使用免费。超出许可范围的商用须先取得维护者书面同意。第三方组件保留各自的许可。[许可全文](LICENSE) · [商用联系](LICENSING.md) · [第三方声明](THIRD_PARTY_NOTICES.md)

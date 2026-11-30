# 构建与运行依赖 / Dependencies

JavaScript 依赖由 `package.json` 和 `package-lock.json` 固定版本，`native-dependencies.lock.json` 记录 WebView2 DLL 和离线 npm 依赖树的校验值。构建时还会核对 MediaPipe 视觉运行时和 LibRaw 归档。人物模型可单独选择并校验，公开 ZIP 不包含这三份权重。[构建说明](build.md) · [可选人物模型](portable.md) · [第三方许可](../THIRD_PARTY_NOTICES.md)

截图文字识别使用系统 Windows.Media.Ocr，识别语言由本机安装的 Windows OCR 组件决定。HEIC 依赖可用的 Windows Imaging Component 解码器。RAW 使用随包分发的原版 LibRaw 0.22.3，适用机型和编码需分别核对。[RAW 组件与对应源码](imaging-raw-license.md)

JavaScript dependencies, the WebView2 runtime SDK files, the MediaPipe runtime and the LibRaw archive are pinned for reproducible builds. Optional portrait weights are fetched separately. Local OCR and HEIC use the Windows OCR languages and WIC codecs installed on your PC. [Build](build.md) · [Model setup](portable.md#english) · [Third-party notices](../THIRD_PARTY_NOTICES.md)

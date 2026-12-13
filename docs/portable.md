# 下载与升级 / Download and upgrade

[升级时保留草稿](#升级时保留草稿) · [English](#english) · [Optional models](#models)

**Windows x64 · 0.5.1-dev.66** · [ZIP](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/download/v0.5.1-dev.66/AIPhotoStudio-0.5.1-dev.66-windows-x64-portable.zip) · [更新说明 / Changes](release-0.5.1-dev.66.md) · [dev.5](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.1-dev.5)

`AIPhotoStudio-0.5.1-dev.66-windows-x64-portable.zip` · 11,445,250 bytes · 10.92 MiB  
SHA-256 `979acec69a132ef83da4ba03b1d13ba4560350b05d69f7b13a9b004cba1f27b7`

```powershell
Get-FileHash .\AIPhotoStudio-0.5.1-dev.66-windows-x64-portable.zip -Algorithm SHA256
```

1. 用过旧版请先备份。选择上方 **ZIP**，右键「全部提取」，选择新的程序目录。GitHub 的 Code → Download ZIP 和 Source code 是源码。
2. 保留同目录全部文件和子目录，双击 **AIPhotoStudio.exe**。首次运行可先打开内置合成湖景。[第一次修一张照片](quick-start.md)
3. 需要 Windows x64、.NET Framework 4.8 和 WebView2 Runtime。RAW 还需要 Visual C++ v14 x64 运行库。HEIC 和文字识别依赖本机的解码器和 OCR 语言组件。

## 升级时保留草稿

1. 关闭正在拖动的调整，确认裁切、手绘和隐私遮挡草稿已保存。在旧版「图库 → 图库与空间 → 备份整库」清点资料，再点「选择位置并备份」。请把 `.aiplibrary` 存在程序目录外。另存所有外部原片，尤其是通过文件选择器导入的照片。图库包可能含文件路径和历史，适合本人备份。
2. 关闭旧程序。使用同一 Windows 账户启动新版，默认继续使用 `%LOCALAPPDATA%\AIPhotoStudio\Preview\Data\0.5\stable`。若之前使用 `--data-root`，沿用原根目录。检查「未完成草稿」、历史和蒙版。看见空图库时先核对账户和目录。
3. 实测从 0.5.1-dev.5 升至 dev.66，图库格式 18 保持不变。已应用调整、两条历史、蒙版和三种已保存草稿能继续。三份草稿分别应用、导出，经重开复测。没有自动迁移备份，仍须手动备份。未提交的拖动操作、助手输入和提案不保证保留。更早版本建议先在独立副本测试。
4. 换机或先试用时，在程序目录执行下方命令，用一个新目录启动。点「从备份恢复」，选择旧版备份并指定尚不存在的新目录，点「打开已恢复的图库」。照片搬家后用「找回原片」。需要回退时在旧程序中把升级前的备份恢复到另一独立目录。不要让旧程序写入新版编辑过的图库。

```powershell
.\AIPhotoStudio.exe --data-root "$env:LOCALAPPDATA\AIPhotoStudio\Trial-dev66"
```

<a id="models"></a>

## 可选的人物模型 / Optional portrait models

手动调色、裁切、手绘蒙版、离线指令和导出可直接使用。要启用自动人像、人体与语义蒙版，从 Google 下载下列三个固定版本的文件，共约 25.9 MB。关闭应用，将文件按表中名称放入**新版**解压目录的 `ui/BodyVision/`，然后重开。已在旧版放置相同版本的用户也可复制这三个文件。逐个文件的 SHA-256 见包内 `MODEL-DOWNLOADS.txt`。「人像」「人体美型」面板可检查缺少或加载失败的模型。侧脸范围采用人像分割模型，只在核对并采用后用于局部光色调整。[模型来源与许可](../THIRD_PARTY_NOTICES.md)

| 用途 / Purpose | 文件 / Download and save as | 字节 / Bytes |
| --- | --- | ---: |
| 人像分割与侧脸候选 / Person segmentation and profile outlines | [selfie_multiclass_256x256.tflite](https://storage.googleapis.com/mediapipe-models/image_segmenter/selfie_multiclass_256x256/float32/1/selfie_multiclass_256x256.tflite) | 16,371,837 |
| 人脸关键点 / Face landmarks | [face_landmarker.task](https://storage.googleapis.com/mediapipe-models/face_landmarker/face_landmarker/float16/1/face_landmarker.task) | 3,758,596 |
| 人体定位 / Body landmarks | [pose_landmarker_lite.task](https://storage.googleapis.com/mediapipe-models/pose_landmarker/pose_landmarker_lite/float16/1/pose_landmarker_lite.task) | 5,777,746 |

## English

[Download the portable ZIP](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/download/v0.5.1-dev.66/AIPhotoStudio-0.5.1-dev.66-windows-x64-portable.zip) for Windows x64. Check its size and SHA-256 above. **Code → Download ZIP** contains source code. Select **Extract All** and open **AIPhotoStudio.exe** with all of its files in place. [Edit the sample](quick-start.en.md)

Use .NET Framework 4.8 and Microsoft Edge WebView2 Runtime. RAW decoding needs Visual C++ v14 x64. HEIC and text recognition depend on installed codecs and language packs.

Manual grading, masks and exports work offline. Automatic portrait, body and segmentation tools use the optional [model files](#models) above. Close the editor and put the files you need in the new app's `ui/BodyVision/` folder. The same versions from an earlier installation can be reused. See MODEL-DOWNLOADS.txt for checksums and [third-party notices](../THIRD_PARTY_NOTICES.md) for terms.

## Keep your drafts when upgrading

1. In 0.5.1-dev.5, save your drafts. Go to **Library → Library and storage → Back up library** and save the .aiplibrary outside the app folder. Save your external originals separately, including photos imported via the file picker. Keep backups private.
2. Close the old app. Extract the new package to a fresh folder. Keep the same Windows account and library path. The default is `%LOCALAPPDATA%\AIPhotoStudio\Preview\Data\0.5\stable`. If using `--data-root`, pass the same root as before. Check the account and path if the library looks empty.
3. Tests from dev.5 to dev.66 retained format 18, two history entries, a mask and saved crop, brush and privacy drafts. All three resumed and exported. There is no automatic migration backup for this upgrade. Unsubmitted proposals and unsaved actions may be lost. Test older versions on copies first.
4. For a trial, use the command above to open a new library. Restore the backup into a new folder and open the restored library. Relink any moved originals. To roll back, use the old app and restore its pre-upgrade backup to another folder. Keep the older app away from libraries already edited in the newer version.

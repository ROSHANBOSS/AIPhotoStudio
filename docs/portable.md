# 下载与升级 / Download and upgrade

[中文升级指南](#升级时保留草稿) · [Download in English](#english) · [Upgrade in English](#keep-your-drafts-when-upgrading)

**Windows x64 预发布版 0.5.1-dev.5**。在发布页的 **Assets** 选择 **AIPhotoStudio-0.5.1-dev.5-windows-x64-portable.zip**。也可以继续下载上一版。[直接下载免安装 ZIP](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/download/v0.5.1-dev.5/AIPhotoStudio-0.5.1-dev.5-windows-x64-portable.zip) · [本版说明、大小与 SHA-256](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.1-dev.5) · [上一版 0.5.0](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.0)

**ZIP · 11,019,537 bytes (10.51 MiB)**  
SHA-256 `ca768a80813352b9b9e95f200195ab56d9f5ccbf6a1c832d327a831a5c999073`

1. 如果用过 0.5.0，先按下方说明备份。右键新 ZIP，选「全部提取」，为新版选择全新的程序文件夹。
2. 双击解压目录中的 **AIPhotoStudio.exe**，保留同目录中的 DLL 和子文件夹。首次打开选择语言，点「打开示例」即可试修合成湖景。[第一次修一张照片](quick-start.md)
3. 运行需要 Windows x64、.NET Framework 4.8 和 Microsoft Edge WebView2 Runtime。RAW 另需 Microsoft Visual C++ v14 x64 运行库。HEIC 取决于本机 WIC 解码器，截图文字识别取决于已安装的 Windows OCR 语言组件。
4. 若要核对文件，在 ZIP 所在文件夹打开 PowerShell，运行下列命令，将结果与本版发布页上的 SHA-256 比对。**Code → Download ZIP** 和 **Source code (zip)** 是供开发者编译的源码。[从源码构建](build.md)

```powershell
Get-FileHash .\AIPhotoStudio-0.5.1-dev.5-windows-x64-portable.zip -Algorithm SHA256
```

## 升级时保留草稿

**在第一次启动新程序之前，先在 0.5.0 中备份。** 两份免安装程序默认会打开同一套用户数据。新版首次打开旧库时升级数据库格式，并在库内的 `Projects\Backups` 生成迁移前的数据库副本。整库备份另含蒙版等配套资料，适合换机或退回旧版。

1. **在旧版备份。** 完成当前拖动，确认要保留的裁切、手绘蒙版或隐私遮挡已存入图库。选择「图库 → 图库与空间 → 备份整库」，把 `.aiplibrary` 存到程序文件夹之外。另行复制原片，尤其是放在旧程序目录或外接盘的照片。未发送的助手文字和待确认的提案不会随草稿恢复。完成后关闭旧程序。
2. **接续原库。** 使用同一 Windows 账户，从新文件夹启动新版。便携版的默认位置为 `%LOCALAPPDATA%\AIPhotoStudio\Preview\Data\0.5\stable`。原先通过 `--data-root` 自选位置时，继续传原来的根目录，程序使用其下的 `stable`。在「图库 → 未完成草稿」选一张照片回到对应工具，用「历史」查看已应用的调整。
3. **想先试独立副本，或准备换机。** 在解压目录用下方命令启动一个独立图库，再进「图库与空间 → 从备份恢复」，选旧版的 `.aiplibrary`，为恢复结果指定尚不存在的新目录，点「打开已恢复的图库」。如果手边还有旧库，也可在「选择已有图库」检查照片、草稿数，选「复制到新目录并继续」，校验后点「确认在新窗口打开」。若原片已换位置，在「图库 → 找回原片」中重新定位。
4. **核对与回退。** 打开旧照片，继续一份草稿、查看历史、另存成品，再用图片查看器核对。出现空图库时先查 Windows 账户、「当前图库」和「最近打开的图库」。要退回 0.5.0，请从旧程序文件夹运行下方命令，把目录名换成新的 `Rollback-050`。在空库中点「从备份恢复」，选择升级前的整库包。图库包可能含文件路径和人物选区，请自己保管。

```powershell
.\AIPhotoStudio.exe --data-root "$env:LOCALAPPDATA\AIPhotoStudio\Trial-dev5"
```

该命令适用于已解压程序的文件夹。第一次试用时请选一个没有旧图库的名称。当前预览版在备份前会列出图库托管的图片及需另带的原片。通过「导入照片」文件选择器和资源管理器「打开方式」引用的文件，需要另行携带。工作区接收的拖入或粘贴副本随预览版图库包携带。

**公开版升级实测。** 用 0.5.0 的实际免安装包在隔离库导入一张外部合成图，提交全局曝光 +0.5 EV 和手绘蒙版局部曝光 +0.8 EV，再留下 1:1 裁切、另一笔画笔和一个隐私框草稿。两版均按默认方式启动时，新版找到同一图库，从格式 16 升至 18，并留下一份格式 16 的数据库备份。重启候选程序后，三份草稿内容、原蒙版、照片 ID 和历史一致。把旧版的整库备份恢复到一个新目录后，新版能打开恢复结果，并按原片指纹找回已移走的原片。另用 0.5.0 在独立位置恢复同一份升级前备份，三份草稿也都能继续。恢复后应用旧隐私框，640 × 480 的 PNG 中框内为纯黑。撤销这次遮挡后，新旧程序按原配方导出的 PNG 逐像素和文件 SHA-256 均一致。

## 可选的人物模型 / Optional portrait models

手动调色、裁切、手绘蒙版、离线指令和导出可直接使用。要启用自动人像、人体与语义蒙版，从 Google 下载下列三个固定版本的文件，共约 25.9 MB。关闭应用，将文件按表中名称放入**新版**解压目录的 `ui/BodyVision/`，然后重开。已在旧版放置相同版本的用户也可复制这三个文件。逐个文件的 SHA-256 见包内 `MODEL-DOWNLOADS.txt`。「人像」「人体美型」面板可检查缺少或加载失败的模型。侧脸范围采用人像分割模型，只在核对并采用后用于局部光色调整。[模型来源与许可](../THIRD_PARTY_NOTICES.md)

| 用途 / Purpose | 文件 / Download and save as | 字节 / Bytes |
| --- | --- | ---: |
| 人像分割与侧脸候选 / Person segmentation and profile outlines | [selfie_multiclass_256x256.tflite](https://storage.googleapis.com/mediapipe-models/image_segmenter/selfie_multiclass_256x256/float32/1/selfie_multiclass_256x256.tflite) | 16,371,837 |
| 人脸关键点 / Face landmarks | [face_landmarker.task](https://storage.googleapis.com/mediapipe-models/face_landmarker/face_landmarker/float16/1/face_landmarker.task) | 3,758,596 |
| 人体定位 / Body landmarks | [pose_landmarker_lite.task](https://storage.googleapis.com/mediapipe-models/pose_landmarker/pose_landmarker_lite/float16/1/pose_landmarker_lite.task) | 5,777,746 |

## English

**Windows x64 pre-release 0.5.1-dev.5.** Download **AIPhotoStudio-0.5.1-dev.5-windows-x64-portable.zip** under **Assets**. Right-click the ZIP, select **Extract All** into a new folder, keep the DLLs and folders together, then open **AIPhotoStudio.exe**. Pick a language and select **Open sample**. If you used 0.5.0, back up your library **before starting the new app**. [Download ZIP](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/download/v0.5.1-dev.5/AIPhotoStudio-0.5.1-dev.5-windows-x64-portable.zip) · [Release notes, size and SHA-256](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.1-dev.5) · [Previous 0.5.0 release](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.0) · [First edit](quick-start.en.md)

The portable app requires Windows x64, .NET Framework 4.8 and Microsoft Edge WebView2 Runtime. RAW needs the Microsoft Visual C++ v14 x64 runtime. HEIC decoding and offline OCR depend on the codecs and OCR languages installed on your PC. To check the ZIP, run the `Get-FileHash` command above in its download folder and compare the result with the release page. The GitHub source archives require a build. [Build instructions](build.md)

Manual editing and export work without the optional weights. For automatic portrait tools, close the app and place the three Google downloads in the table above in the **new** app’s `ui/BodyVision/` folder. You can copy those same model versions from a previous installation. Check the per-file SHA-256 values in `MODEL-DOWNLOADS.txt`. Reopen the app and check model status under **Portrait** or **Body shaping**. Review each suggested profile outline before using it for local light or color adjustments.

## Keep your drafts when upgrading

**Back up in 0.5.0 before opening the preview.** The two portable apps share the same default library. The preview upgrades the library format on first open and saves the previous database in the library’s `Projects\Backups` folder. An entire-library backup also carries associated data such as masks and is the appropriate backup to take to a new PC or restore in the older app.

1. **In 0.5.0**, finish the current gesture and let any crop, painted mask or redaction draft save. Use **Library → Library and storage → Back up entire library**. Save the `.aiplibrary` outside the application folder. Copy your original photos separately, including any inside the old app folder or on external drives. Draft recovery excludes unsent text and pending assistant proposals. Close the old app.
2. **Continue in place.** Start the preview under the same Windows account. The portable default is `%LOCALAPPDATA%\AIPhotoStudio\Preview\Data\0.5\stable`. If you used `--data-root`, pass the same root again. The app looks in its `stable` subfolder. Open **Library → Unfinished drafts** to resume editing, or **History** to see applied edits.
3. **Try a separate copy or move to a new PC.** Run the `--data-root` example above from the extracted app folder with a fresh trial directory. Use **Library and storage → Restore from backup**, select the old `.aiplibrary`, give the restored library a new folder name and choose **Open restored library**. If the old library is available, **Choose existing library** also lets you check its photo and draft counts, select **Copy to a new folder and continue**, then **Confirm and open in a new window**. If you moved the originals, use **Library → Relink originals**.
4. **Check before switching.** Reopen an old photo, resume a draft, check its edit history and export a copy. Open that file in a viewer. If the library looks empty, check the Windows account, current library and recent libraries. To roll back, run the same command from the 0.5.0 program folder using a fresh `Rollback-050` directory. In that empty library, choose **Restore from backup** and select the pre-upgrade package. Keep library packages private because they may include file paths and person selections.

**Public upgrade test.** In the actual 0.5.0 portable app, an isolated library held one externally referenced synthetic image, a +0.5 EV exposure edit and a painted mask at +0.8 EV. It also held a 1:1 crop, a second uncommitted stroke and a privacy box as drafts. Starting both versions with their defaults opened the same library. The preview upgraded format 16 to 18 and saved a format 16 database backup. After restarting, all three draft contents, the original mask, photo ID and history matched. The preview restored the old entire-library package to a fresh folder, opened the restored library and relinked the moved original by its fingerprint. A separate restore of the pre-upgrade package in 0.5.0 also reopened all three drafts. Applying the restored privacy box produced black pixels in the expected area of a 640 × 480 PNG. After undoing that redaction, the new and old apps exported identical PNG pixels and file hashes from the original edits.

When backing up from the preview, review the list of images carried with the library. Originals referenced through the file picker or Explorer’s **Open with** must travel separately. Copies created by dropping photos into the workspace or pasting images travel with the preview’s library backup.

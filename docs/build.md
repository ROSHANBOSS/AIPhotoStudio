# 从源码构建 / Build on Windows

普通用户可以下载预编译的 [Windows 免安装版](portable.md)。以下步骤适用于开发者。

**环境。** Windows x64、.NET Framework 4.8（含 Framework64 C# 编译器和 WPF 程序集）、Microsoft Edge WebView2 Runtime、Node.js 24.14.x、npm 11.x 和 Python 3。默认用 `python` 启动 Python，可用 `AIPHOTO_BUILD_PYTHON` 指定项目所用的可执行文件。使用 RAW 时还需 Microsoft Visual C++ v14 x64 运行库。

在仓库根目录运行以下 PowerShell 命令。首次获取依赖会访问 npm、NuGet 和 LibRaw 上游。公开便携包保留合成湖景示例，人物模型另行选装。

```powershell
npm ci --ignore-scripts
npm run bootstrap -- --fetch
npm test
npm run build
.\build\development\AIPhotoStudio.exe
```

要构建与公开分发方式一致的 Windows x64 ZIP，关闭测试程序后运行：

```powershell
npm run portable
```

再次生成时可用 `npm run portable -- <new-output-folder>` 选择一个新输出目录。默认便携程序输出到 `build/portable/`，ZIP 文件是 `build/AIPhotoStudio-0.5.1-dev.66-windows-x64-portable.zip`。便携程序与普通开发构建使用不同的图库通道。开发时用 `--data-root` 和可写的测试目录给测试库指定独立位置。需要自动人像功能时，按照[人物模型说明](portable.md)将文件放进目标程序的 `ui/BodyVision/`。开发用缓存可用 `npm run bootstrap -- --fetch --models` 显式获取固定版本。

## English

Use the PowerShell commands above from the repository root on Windows x64. The build requires .NET Framework 4.8 with its 64-bit compiler and WPF assemblies, Microsoft Edge WebView2 Runtime, Node.js 24.14.x, npm 11.x and Python 3. For a self-contained distribution folder and ZIP, run **npm run portable**. Optional portrait models are separate from the public ZIP. [Portable guide](portable.md#english)

For a repeat build with verified dependencies in place, omit `--fetch`. For an offline build, provide the pinned npm tree through `AIPHOTO_NPM_SOURCE` and the matching WebView2 SDK through `AIPHOTO_WEBVIEW_SDK`. Place the tasks-vision 0.10.21 npm archive in `build/vendor/body-downloads/` and the official LibRaw 0.22.3 archive in `build/vendor/raw-downloads/`. Bootstrap checks pinned sizes and hashes. To stage the optional models offline, add the three pinned files to `build/vendor/BodyVision/` and run `npm run bootstrap -- --models`. [Model filenames and hashes](../scripts/body-assets.mjs) · [RAW archive hash](../scripts/raw-stage.py)

`npm test` checks TypeScript, presets, English editing labels, lossless preview pixels and export error handling. To try the result in a separate library, launch the app with `--data-root` followed by an absolute path to a fresh folder. Personal photos and production libraries are unnecessary.

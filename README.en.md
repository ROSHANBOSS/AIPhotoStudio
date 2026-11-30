# AI Photo Studio

[简体中文](README.md) · [Edit your first picture](docs/quick-start.en.md) · [Changelog](CHANGELOG.md) · [Roadmap](docs/roadmap.en.md)

AI Photo Studio is a Windows photo editor. Brighten one face in a group, frame the same original for an avatar and a cover, or mark up a screenshot before sharing it. Tone, crop and export tools work offline. The assistant understands a limited set of English and Chinese requests and shows the proposed changes for you to approve.

**[Download the Windows x64 portable preview 0.5.1-dev.5](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/download/v0.5.1-dev.5/AIPhotoStudio-0.5.1-dev.5-windows-x64-portable.zip)**. Right-click the ZIP, select **Extract All**, then open **AIPhotoStudio.exe**. To try it, choose **Open sample**, raise Exposure to +0.45 EV and use **Export photo** to save a JPEG. [Release notes and SHA-256](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.1-dev.5) · [Startup and optional portrait models](docs/portable.md#english) · [Previous 0.5.0 release](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.0)

**Upgrading from 0.5.0? Back up the library in the old app and copy your original photos separately.** The preview upgrades the library format when it first opens an old library. To try both versions side by side, give the preview a separate copy. Saved crop, brush and redaction drafts can be resumed from the library. [Upgrade and restore instructions](docs/portable.md#keep-your-drafts-when-upgrading)

![English editor showing the synthetic lake landscape with presets on the left and exposure controls on the right](docs/images/overview-en.png)

## Things to try

| Task | Where to start |
| --- | --- |
| Annotate a screenshot or cover contact details | Paste the screenshot into the library. Add text, arrows or boxes under Adjustments. Privacy redaction can use Windows OCR to suggest phone numbers and email addresses. Zoom in and cover small print it misses. |
| Make an avatar and a cover from the same original | Keep two independent edits in **Photo versions** and save this photo’s framing for each export preset. You can also select 2–4 library photos to make a collage. |
| Pick up yesterday’s edit | Open **Library → Unfinished drafts** to resume a crop, brush stroke or redaction. New drafts can keep the zoom and canvas position. Set up scheduled recovery points in **Library and storage**. |
| Brighten just one profile in a group | With the optional models installed, open **Portrait**, detect faces, then select **Look for missed profiles**. Check and adjust the suggested area before accepting it. Local light and color work within that area. Shaping individual features requires full face landmarks. You can also paint a mask by hand. |
| Inspect tone and fine detail | Switch the histogram between luminance and RGB. Drag a slider to preview the change, then release for the detailed image. Use 1:1 view to compare the same detail before and after. |

RAW support depends on camera model and encoding. Large files can take seconds to open. HEIC requires a compatible Windows decoder. The current color workflow displays and exports SDR. First-time user timings and performance on a physical low-memory laptop remain untested. [Measurements and limitations](CHANGELOG.md)

## Feedback, source and terms

For a bug report, include the app and Windows versions, image format and steps to reproduce. Preview a feedback summary from the status bar and use the synthetic sample when reporting publicly. [Privacy and feedback](docs/privacy.md) · [Build from source](docs/build.md)

First-party material uses the PolyForm Noncommercial License 1.0.0. Personal noncommercial editing is free. For commercial use outside the license, obtain prior written permission from the maintainer. Third-party components retain their own terms. [License](LICENSE) · [Commercial inquiries](LICENSING.md) · [Third-party notices](THIRD_PARTY_NOTICES.md)

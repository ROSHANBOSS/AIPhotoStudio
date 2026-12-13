# AI Photo Studio

[简体中文](README.md) · [Before and after](docs/showcase.md) · [First edit](docs/quick-start.en.md) · [What's new](docs/release-0.5.1-dev.66.md) · [Roadmap](docs/roadmap.en.md)

**Retouch portraits and grade landscapes locally on Windows.** Fade a patch of blemishes, keep individual freckles or edit one person in a group shot. Compare the result with the original and export a new file.

**[Download the Windows x64 portable preview 0.5.1-dev.66](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/download/v0.5.1-dev.66/AIPhotoStudio-0.5.1-dev.66-windows-x64-portable.zip)** · [Upgrade, checksums and optional models](docs/portable.md#english)

Free for personal noncommercial use. Select **Extract All**, open **AIPhotoStudio.exe** and try the included lake scene. Automatic portrait and body tools need [separate model files](docs/portable.md#models) and run locally once installed. Back up your library and external originals before upgrading.

## Portraits · Soften marks while keeping skin texture

![One synthetic adult portrait, before on the left and after reducing redness, freckles and under-eye shadows on the right](docs/images/skin-detail.webp)

**Left is the input. Right is the edited output.** Compare the bridge of the nose, the cheek texture and the shadows under the eyes. The input is one AI-generated image of a fictional adult. Version 0.5.1-dev.66 processed the same image without manual brush work or reshaping. Both crops use the same coordinates and scale. [See the settings](docs/showcase.md)

| Area | Try this |
|---|---|
| Freckles and darker marks | Select an area and mark any freckles or moles to keep. Increase the strength gradually and check edges at 100%. |
| Eyes, nose and mouth | Correct facial landmarks and adjust eyes independently. Fine-tune nostrils, mouth width or lips while protecting frames and jewelry. |
| Waist and jaw | Follow clothing edges and protect arms, railings and door frames. Check earrings and the neck as you refine the jaw. |
| Groups and bursts | Select one person at a time. Organize sessions and compare automatic picks with your own choices. |

## Landscapes · Turn a cool lake scene into a warm sunset

![Built-in lake scene on the left and the graded sunset export on the right](docs/images/stillwater-dusk.png)

Choose **Open sample**. Set exposure to −0.65 EV, contrast to +22 and vibrance to +48. Tint shadows blue and highlights orange. Both images use the same built-in synthetic scene. [Full grading settings](docs/showcase.md#lake)

## Inside the editor

![The comparison divider, grading controls and histogram in the English editor](docs/images/grading-en.webp)

Drag the divider to inspect the same detail before and after. Paint a mask to brighten only a face or part of the sky. Save multiple versions, or return to a crop, brush mask or privacy draft later.

This public preview can miss people in low light, in profile or under heavy occlusion. Strong spot fading may leave faint halos. Backlit curls may show bright edges against dark backgrounds. The examples demonstrate specific edits. Results on other images will vary. [Known limitations](CHANGELOG.md) · [Previous version](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.1-dev.5)

## Feedback, source and terms

For a bug report, include the app and Windows versions, image format and steps to reproduce. Preview a feedback summary from the status bar and use the synthetic sample when reporting publicly. [Privacy and feedback](docs/privacy.md) · [Build from source](docs/build.md)

First-party material uses the PolyForm Noncommercial License 1.0.0. Personal noncommercial editing is free. For commercial use outside the license, obtain prior written permission from the maintainer. Third-party components retain their own terms. [License](LICENSE) · [Commercial inquiries](LICENSING.md) · [Third-party notices](THIRD_PARTY_NOTICES.md)

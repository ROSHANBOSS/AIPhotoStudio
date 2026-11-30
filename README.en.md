# AI Photo Studio

[简体中文](README.md) · [Edit your first photo](docs/quick-start.en.md) · [Changelog](CHANGELOG.md) · [Roadmap](docs/roadmap.en.md)

**AI Photo Studio is a Windows photo editor for personal use, focused on color grading, portrait retouching and body shaping.** In a backlit group photo, bring down the highlights in the sky, then brighten just the friend standing in shadow. In a portrait, you can subtly narrow the jawline, keep the freckles or adjust the waistline independently. Compare your edits with the original and export a separate file.

**[Download the Windows x64 portable preview 0.5.1-dev.5](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/download/v0.5.1-dev.5/AIPhotoStudio-0.5.1-dev.5-windows-x64-portable.zip)** · [Release notes and SHA-256](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.1-dev.5) · [Back up your library before upgrading from 0.5.0](docs/portable.md#keep-your-drafts-when-upgrading)

Right-click the ZIP, select **Extract All**, then open **AIPhotoStudio.exe**. Personal noncommercial use is free. Choose **Open sample** to try the color tools, brush masks and export. For automatic face detection, body landmarks and subject or background masks, download the three optional models (about 26 MB in total). Once installed, they run on your computer. [Startup and model setup](docs/portable.md#english)

![A split view of the sample lake, with a warmer edit on the right and the RGB histogram beside it](docs/images/grading-en.webp)

*The original lake is on the left. The edit on the right uses a warmer white balance and brighter shadows. Drag the divider to compare the same part of the scene.*

## Color grading, from the whole frame to a patch of shadow

- **A backlit subject or a yellow cast indoors.** Adjust highlights and shadows separately, then use white balance to correct the cast. If only a face needs more light, paint a mask over it and raise local exposure to keep the sky at its original brightness.
- **A bluer sky without shifting skin tones.** Sample the sky to see which of the eight HSL bands it falls into. Adjust hue, saturation and lightness independently. If a shirt is a similar blue, use a local mask to keep the edit in the sky.
- **A look you can fine-tune.** Start with a preset, use RGB curves to shape contrast and individual color channels, or tint shadows, midtones and highlights separately. Switch between luminance and RGB histograms, and compare the same detail before and after at 1:1.

![A pink brush mask marks part of the lower-left foreground, with brush and erase controls on the right](docs/images/brush-mask-en.webp)

*Pink shows where the brush mask applies. Turn off **Show mask** to see the local lighting adjustment.*

## Portrait retouching, one person at a time

| What you want to change | How to do it |
| --- | --- |
| Even out skin or soften under-eye shadows while keeping skin texture | Detect and select a face under **Portrait**. Adjust smoothing, redness, skin tone or under-eye shadows independently. Review suggested blemishes one spot at a time, and mark moles or freckles you want to keep. |
| Make a subtle adjustment to a face or one feature | Slim the face, narrow the jaw, or adjust chin length and width, eye size and spacing, nose bridge and nostril width, or lip thickness. Move one slider and compare at full size to judge the strength. |
| Bring in the waist a little or change leg proportions | Open **Body shaping** and detect the person. Adjust shoulders, arms, waist, abdomen, hips, thighs or calves separately, or change leg length and waistline height. Preview a gentle automatic adjustment and apply it if you like it. On a half-length portrait, only reliably located body parts get controls. |
| Retouch one person in a group | Click a detected person’s box or number to edit them individually. Use **Look for missed profiles** to review a suggested face area. An outline is enough for local light and color edits. Reshaping the face or individual features requires full facial landmarks. |

![Portrait and body panels in the public preview, with controls for skin texture, jaw, eye spacing, shoulders, arms and waist](docs/images/portrait-controls-en.webp)

The current tools work best for subtle edits. Results depend on pose, occlusion and clothing. At stronger settings, zoom in to check the edges of ears and clothing and any straight lines in the background.

## Trying edits and picking up where you left off

Manual sliders are the main way to edit. The offline assistant understands a limited set of English and Chinese requests. It shows the proposed parameter changes for approval. Once applied, you can fine-tune them with the sliders or undo them. Keep separate versions of one original for an avatar and a cover, or reopen saved crop, brush and redaction drafts under **Library → Unfinished drafts**.

This is a preview. Heavy occlusion, dimly lit profiles and faces cut off by the frame can still be missed. RAW support depends on the camera and encoding. HEIC requires a compatible system decoder and is processed in SDR. The preview upgrades older libraries on first open. Back up the library and original photos before upgrading. [Tests and known limitations](CHANGELOG.md) · [Upgrade, backup and restore](docs/portable.md#keep-your-drafts-when-upgrading) · [Previous 0.5.0 release](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.0)

## Feedback, source and terms

For a bug report, include the app and Windows versions, image format and steps to reproduce. Preview a feedback summary from the status bar and use the synthetic sample when reporting publicly. [Privacy and feedback](docs/privacy.md) · [Build from source](docs/build.md)

First-party material uses the PolyForm Noncommercial License 1.0.0. Personal noncommercial editing is free. For commercial use outside the license, obtain prior written permission from the maintainer. Third-party components retain their own terms. [License](LICENSE) · [Commercial inquiries](LICENSING.md) · [Third-party notices](THIRD_PARTY_NOTICES.md)

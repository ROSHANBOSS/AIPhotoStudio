# 同一张图，修前和修后 / Before and after

[中文首页](../README.md) · [English](../README.en.md) · [下载与模型 / Download and models](portable.md)

## 人像 · 淡化红印，留住个人特征

![左侧为虚构成年人像，右侧为软件处理后的同一裁切 / Input and actual retouched crop](images/skin-detail.webp)

先看鼻翼两侧的红印，再看眼下阴影和鼻梁上的雀斑。左边是一张 AI 生成的虚构成年人像。右边是 0.5.1-dev.66 对同一张输入的实际处理。没有用另一张生成图充当修后照。保留了原本的脸形、构图和一部分雀斑。

1. 先安装可选人脸模型。在「人像」中检测并选中人物，选「深斑保纹」。
2. 本图采用淡斑、红印、痘印起伏和深斑保纹各 80，保留强度 100，保留点外沿过渡 85。减淡泛红 22，均匀肤色 55，保留纹理磨皮 67，皮肤提亮 30。
3. 淡化黑眼圈 35，黑眼圈颜色 56，眼袋阴影 55，眼睛提亮 32，眼睛清晰度 23。未使用手绘笔或几何变形。其他照片建议从低档开始，先标保留点，注意深斑外圈和肤质。

The left side is a single AI-generated image of a fictional adult. The right side is the editor's output from that image. A local detector supplied 478 landmarks. The same detection record and settings were replayed in the portable build. Both sides use a 640 × 690 crop at the same coordinates. The page uses a compressed WebP for display.

Spot fading, red marks, relief and focused pigment correction were set to 80. Protection and feathering were 100 and 85. Redness reduction, tone evenness, texture-preserving smoothing and brightening were 22, 55, 67 and 30. Under-eye lightness, color correction and bag shadows were 35, 56 and 55. Eye brightness and detail were 32 and 23. No manual strokes or geometric edits. Start lower on other photos and inspect the texture at 100%.

<a id="lake"></a>

## 湖景 · 让天空和湖面分出冷暖

![内置合成湖景与分级调色后的湖景 / Built-in lake sample and graded export](images/stillwater-dusk.png)

「打开示例」载入内置合成湖景。先压暗整体亮度，再用颜色分级让天空偏暖、水面偏冷。左右各 1440 × 960。下表是这张图的实际参数。

Choose **Open sample** to load the built-in synthetic lake scene. Lower exposure, then warm the highlights and cool the shadows. Each side is 1440 × 960.

| 参数 / Setting | 数值 / Value |
|---|---:|
| 曝光 / Exposure | −0.65 EV |
| 对比度 / Contrast | +22 |
| 自然饱和度 / Vibrance | +48 |
| 高光 / Highlights | +33 |
| 白色 / Whites | −15 |
| 阴影色相、饱和度 / Shadows hue, saturation | 221°, 27 |
| 中间调 / Midtones | 352°, 74 |
| 高光分级 / Highlight grading | 21°, 69 |

这两例用于展示具体效果。实拍表现取决于原片和检测质量。两张图的 PNG 输出在开发版和公开候选包中逐字节相同。

These two examples illustrate specific edits. Results depend on your input and detection quality. Both PNG outputs matched byte for byte between the development build and the portable candidate.

# Personal editing roadmap

[简体中文](roadmap.md) · [Home](../README.en.md) · [Current changes](release-0.5.1-dev.66.md) · [Examples](showcase.md)

The current public preview is 0.5.1-dev.66 for Windows x64. The first priority is reducing edits to the wrong person or region. These plans have no fixed release dates.

| Priority | Planned work | How we will check it |
|---|---|---|
| 1 · Face detection | Profiles, covered eyes, tinted lenses, overlapping people and low light. Reduce brow movement when combining eye width and height. | Measure the visible eye and check the hidden eye and other people. Record manual corrections. |
| 2 · Skin and makeup | Faint rings around deep marks, texture loss, reflections, eyeliner, braces, hand color and night shots. | Inspect pores and protected details at the same scale. Record the first visible artifact and highest natural setting. |
| 3 · Shape and clothing | Chains crossing the jaw, arms against the waist, plaid, long sleeves, straps and nearby straight lines. | Check multiple contour points, chin length, sleeve width, pattern angles and jewelry. |
| 4 · Hair and backgrounds | Faint strands, edge spill, distraction suggestions, depth, translucent fabric and floor reflections. | Count broken strands and unwanted edits on separate real photos. |
| 5 · Sets and color | Session edits, changing positions, reference color, phone HDR, wide gamut and printing. | Measure selection errors and rework. Check calibrated screens and real prints. |
| 6 · Reliability | First load, RAW switching, long-session memory, interrupted exports and clipboard privacy. | Track latency, memory trends, original hashes, draft recovery and output files separately. |

We will continue to test on held-out photos and document limitations. New models and external services require separate evaluation. Local editing remains the default.

<details>
<summary>Earlier proposals and historical preview notes</summary>

The following section describes dev.5. See the current change log for later work.

Items 89–92 have no committed release date. The first two address losing files during a move and overlooking private text when sharing. The others cover time spent matching faces or repeating exports.

| Item | Proposed change | How to check it |
| --- | --- | --- |
| 89 | Pack a selected album’s originals and drafts together. Show file count, size and offline originals before copying. | Open the carried JPEGs, RAWs and drafts in an empty library. Compare history, pixels and original hashes. List each missing file. |
| 90 | Mark a part of a screenshot for a full-resolution local check of small phone numbers and email addresses. Allow manual boxes. | Measure matches and false positives on clear text, small print and ordinary numbers. Reopen the export to verify every confirmed redaction. |
| 91 | Number several profile suggestions on the group photo itself. Adjust, accept or skip each in place. | Review a three-person photo out of order, then check editing history and neighboring pixels before and after confirmation. |
| 92 | Filter the library by photos never exported, edited since export or missing their last output file. | Try two originals with the same name, two export sizes and an undo. Re-exporting should update only that photo and size. |

## Progress in the 0.5.1-dev.5 preview

Version 0.5.0 is the public baseline for items 01–40. Items 41–88 have since reached this preview. The performance figures come from same-machine development comparisons. [This pre-release](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.1-dev.5) · [Previous 0.5.0 release](https://github.com/ROSHANBOSS/AIPhotoStudio/releases/tag/v0.5.0)

| Items | In the preview | Scope |
| --- | --- | --- |
| 41–45 | Drop photos or paste screenshots (41), name sharing presets (42), reduce memory pressure when preparing a large RAW (43), sample both sides when refining edges (44), and keep independent edits for one original (45). | Fine hair can still need brush work. Large RAWs take time to open. |
| 46–47 | Add difficult phone portraits and CPU-limited preview tests (46). Expand combined offline requests in English (47). | Physical low-memory laptops and human correction times still need testing. The assistant understands a limited vocabulary. |
| 48–53 | Choose an old library or restore a backup (48), check and retry draft saves (49), list unfinished drafts (50), locate recent or offline libraries (51), inventory originals before backup (52), and change destinations after a failed export or backup (53). | Originals referenced through the file picker must travel separately. |
| 54–57 | Preview while dragging and render detail on release (54), dismiss a false detection or mark a missed face (55), intersect or subtract masks (56), and compare the same spot at 1:1 (57). | Outlines support local light and color. Reshaping features requires full face landmarks. |
| 58–65 | Export several sizes (58), check avatar and cover safe areas (59), refine edges and select people by keyboard (60), select the person for a local assistant request (61), review redactions, crop and metadata before sharing (62), pin tools (63), preview a feedback summary (64), and simplify the empty-library screen (65). Also adds a luminance/RGB histogram switch. | The three-column editor is retained. High-DPI checks used WebView2 process scaling at 150% and 200%. |
| 66–69 | Open a photo from Explorer (66), add editable text, arrows and boxes (67), remember each photo’s framing for each export preset (68), and schedule optional recovery points (69). | Scheduled checks run while the app is open. |
| 70–73 | Compare picks from 3–10 selected family burst photos (70), use Windows OCR to find phone numbers and email addresses (71), make a 2–4 photo collage (72), and frame a photo against application requirements (73). | Smiling or partly hidden eyes need review. OCR can miss small print. Check the recipient’s current requirements. |
| 74–78 | Verify an old-library copy and flag interrupted copies (74), click or draw a missed face (75), prioritize current slider input (76), simplify common exports (77), and undo library removal in place (78). | Make an entire-library backup before opening an older library. |
| 79–83 | Reduce shaping strength on uncertain contours (79), hold Alt to reverse the brush at 100% (80), limit offline requests to a person or area (81), restore a draft’s tool, zoom and position (82), and compare two edited versions side by side (83). | Differently cropped versions link by relative position. Check adjacent people and straight background lines visually. |
| 84–86 | Report identifiable HEIC color, orientation and HDR information (84), reuse decoded RAW data and cancel obsolete requests (85), and distinguish missing or failed models from a completed scan with no person found (86). | HEIC needs a system decoder. Output is SDR. One 50 MP OM-1 RAW took about six seconds to become editable. |
| 87–88 | Prioritize the detailed preview on slider release (87). Offer reviewable outlines for some dimly lit profiles or faces cut by a frame edge (88). | In a two-logical-CPU test, exposure release P95 fell from 174 to 149 ms. Mask release stayed around 193 ms. An extreme one-eye crop was still missed. |

</details>

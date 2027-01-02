# MagTrad: project log and handover

Written January 1, 2027. It covers all work since December 27, 2026, and is meant to let someone continue without any other history. Dates are in UTC.

## 1. Where things stand

MagTrad shows images, mostly comics, with their text translated in place. There are three parts:

| Part | Version | Where |
|---|---|---|
| Windows app | 4.12.1 | `MagTrad.exe`, source in `source` |
| Add-on for Chrome and Edge | 1.2.0 | `browser add-on`, with `BrowserHost.exe` (4.12.1), source in `source/browser` |
| Android app | 1.2 (versionCode 3) | `android/MagTrad.apk`, source in `android/source` |

**Most important limit:** nearly everything was tested with drawn sample pages, on Linux and on an Android emulator. On a Windows PC, `--check` passed, and sound effects were tested with drawn pages. No test on a real phone or with real comics has been recorded. See section 7.

How to use the apps is in `README.txt` (Windows and add-on) and `android/README.md`.

### Open points
- **Git:** set up on January 1, 2027. This folder is a Git repository, and its `main` branch is at https://github.com/SuperUsefulsoft/MagTrad.git. Section 6 says what is left out.
- **Android key:** back up `android/source/signing` (section 6).
- **First real tests:** checks 2 to 4 in section 7.
- **Google Play:** no upload has been recorded. Steps and form answers are in section 8.
- **Logo:** it was given as "an idea", so it may still change.

## 2. What was built, and when

### December 27, 2026: XnView MP companion
- The request was an XnView plugin that reads and translates text in images. XnView plugins can only add image formats, so it became a small window, `ImageTranslate.exe`, that XnView MP opens and that follows the image being viewed.
- Japanese and Chinese to English, with Windows text recognition and the MyMemory or DeepL service.

### December 31, 2026: a standalone Windows app
- Korean was added.
- The translation is drawn over the original text, in a comic font (Comic Neue).
- The program became its own image viewer: open a folder, and the mouse wheel changes images. XnView is no longer needed.
- The whole folder is translated in the background, and results are saved in a subfolder.
- New look: dark theme, thumbnail browser, full screen, settings window, logo and icon. The name became Comic Translator.
- One, two or three images side by side, left to right, and a folder tree.
- Bubbles keep their own shape: only the letters are cleared, and the translation wraps and shrinks to fit.
- "Retry area": draw a rectangle around missed text to read it again.

### January 1, 2027: Android, websites, new name, and more
- Android app 1.0: open a folder, swipe, offline translation, retry area, side by side. Version 1.1, still named Comic Translator, added a built-in browser that translates comics on websites.
- Add-on for Chrome and Edge that translates comic images on the page.
- Everything was renamed to **MagTrad**, because "Comic Translator" is already used on Google Play. New logo, with its M as the icon. The Android ID became `app.magtrad`, and its version numbers started again at 1.0.
- Signed bundle, store pictures, privacy policy and form answers for Google Play.
- Many more languages, and three more services: Google Translate, Microsoft Translator and LibreTranslate. Android 1.1.
- Windows: the font follows the style of the original lettering (heavy, slanted, serif, handwritten, marker).
- Windows 4.3.0: text outside bubbles is removed, and the drawing behind it is filled in by a model on the graphics card.
- Windows 4.4.0 and Android 1.2: long vertical text gets a vertical translation.

- Windows 4.5.0: sound effects drawn in the picture are read and translated by a local AI model in LM Studio.
- Windows 4.6.0: LibreTranslate can be installed on the PC from the app, and is started when it is needed.
- Windows 4.7.0: translated sound effects are drawn in the style of the original ones.
- Windows 4.8.0: a second translation service can be chosen, for when the first one fails. Settings links to the page where each service gives out its key.
- Windows 4.9.0: a second language in the images can be chosen, such as Japanese sound effects in a Chinese comic.
- Windows 4.10.0: the local AI can improve the wording of translations, looking at the picture.
- Windows 4.11.0: sound effects can be painted by Ideogram 4.6, through the ComfyUI on the PC.
- Windows 4.12.0: MagTrad looks for new versions on GitHub and can update itself.
- Windows 4.12.1: only the letters of a sound effect are removed, and all of them, also outside the box of the model. Smooth letters no longer come out torn.

## 3. Decisions

| Subject | Decision |
|---|---|
| Form | A standalone app. The XnView version is no longer developed |
| Android | An additional app, not a replacement for the Windows one |
| Websites | Both: an add-on on Windows, a browser inside the app on Android, where Chrome was assumed not to take add-ons |
| Default service | A free one that needs no key: MyMemory on Windows, on the device on Android |
| Services | Same names and order in both apps: MyMemory, DeepL, Google Translate, Microsoft Translator, LibreTranslate. Android has "On this device" before them |
| Second service | Windows and the add-on only. None unless the person chooses one, as it means that text goes to another company. A whole image is done by one service |
| Second language in images | Windows and the add-on only. None unless the person chooses one. It only adds to the first language and never replaces a good reading, as Windows also "reads" Chinese as Japanese, with mistakes |
| Sound effects | Windows only, off by default. A model in LM Studio on the same PC reads them, and only an address on that PC is accepted. Windows still reads all other text |
| Style of sound effects | Measured from the picture, not judged by the AI model. Asked about style, Qwen3-VL 8B gave nearly the same answer for every sample. Redrawing effects with an image model was left out: it needs about 10 GB more of downloads and much graphics memory |
| Wording by local AI | Windows and the add-on only, off by default. It works on the translation of the service, which is saved too and shown when LM Studio is not there. The model gets one bubble at a time: asked for a whole page, Qwen3-VL 8B gave lines the text of other bubbles |
| LibreTranslate on the PC | Windows only, and never the default, because of its quality. Installed without Docker, for one Windows account, in one folder with its own Python. Only this PC can reach it |
| AI translation services | Left out for now. Google Play has separate rules for AI-generated content |
| Target languages | Only those that the chosen service supports are offered |
| Lettering | The comic font for normal speech and whenever the style is unclear. Style matching is Windows only |
| Filling in drawings | Windows only, on by default, can be switched off. Without a usable graphics card the processor does it |
| Subfolders | A folder is translated only once an image in it is opened, to save the daily limit |
| Original images | Never changed. "Save" writes a copy |

### The rule for vertical text, shared by both apps
1. It only concerns text whose original runs vertically (on Android: at least 70% of its characters are in vertical lines).
2. Translations into Chinese, Japanese and Korean always stand upright, in columns from right to left.
3. Other languages are turned 90° clockwise, with the first line on the right. Latin letters are never stacked.
4. Outside a bubble, other languages go vertical when the text is at least 2 times as high as wide. In a bubble they also need to come out at least 1.3 times as large as level text, or 0.75 times when the text is at least 4 times as high as wide.
5. Outside a bubble the text stays in the original column, at most 0.6 of a character wider on each side. The column first gets longer over plain background, and only then wider.
6. There is no setting for it.

One difference: in round bubbles, Android first keeps Chinese, Japanese and Korean to about the original height. Windows uses the whole bubble.

## 4. How it works

### Windows app (`source`, C#, .NET Framework 4.8, Windows Forms)

| Files | Job |
|---|---|
| `Program.cs`, `MainForm.cs` | Start, main window, `--check` |
| `ImageCanvas.cs`, `ThumbnailGrid.cs`, `FolderTree.cs`, `FolderPicker.cs`, `ImageFolder.cs`, `Theme.cs` | Viewer, browser and look |
| `SettingsDialog.cs`, `Settings.cs`, `WebsitesDialog.cs` | Settings and add-on set-up |
| `WindowsOcr.cs`, `AreaReader.cs`, `TextTools.cs`, `CommonWords.cs` | Reading text, retry area, telling languages apart |
| `Translators.cs`, `Languages.cs` | Services, languages and their codes |
| `SecondService.cs` | Turning to the second service, and leaving the first one alone for a while: 30 minutes after a limit, 5 after three failures in a row. What the second one did is saved under both names, such as "MyMemory en, by LibreTranslate" |
| `OtherLanguage.cs` | The second language in the images. Reading: adds text that is clearly in its script, which for Japanese beside Chinese means kana. Bubbles that only the second language noticed are read again up close in the first. Translating: what fails or comes back unchanged is sent again as the second language, but not after a limit or when nobody answers |
| `Rewording.cs` | Improving the wording with `LocalAi.RewordAsync`, and refusing answers that are empty, too long, in the wrong script or without the number. Saved as, for example, "DeepL en, reworded by automatic" |
| `LocalLibre.cs`, folder `libretranslate` | LibreTranslate on this PC: installing, adding languages, starting and stopping |
| `Overlay.cs`, `Bubble.cs`, `Lettering.cs`, `Pixels.cs` | Clearing text and drawing the translation |
| `LetterStyle.cs`, `LetterStyleModel.cs`, `LetterFonts.cs` | Matching the lettering style. The numbers in `LetterStyleModel.cs` come from training on about 6,000 generated samples. The training script is not in this folder |
| `SoundEffects.cs`, `LocalAi.cs` | Sound effects: joining them with other text, translating them, and talking to LM Studio |
| `EffectLook.cs` | Measuring how a sound effect was drawn, and drawing the translation that way |
| `Updater.cs` | Finding, checking and installing new versions from the GitHub releases |
| `Painter.cs`, `PaintedEffect.cs` | Painting sound effects: running ComfyUI's engine, and cutting out, checking and saving what was painted |
| `ArtFill.cs`, `GraphicsCard.cs` | Filling in drawings with ONNX Runtime and DirectML |
| `PageJob.cs`, `Page.cs`, `FolderStore.cs` | Background work and saved results |
| `BrowserHost.cs`, `BrowserSetup.cs`, `WebImages.cs` | The link with the add-on |

### Sound effects
1. Windows reads the page as before. `LocalAi.FindAsync` then asks the model for all sound effects with their boxes, from 0 to 1000 as Qwen models give them. Long strips are looked at in overlapping parts.
2. Each one is read again up close. That reading is used only when it is in the same script as the first.
3. `SoundEffects.Merge` replaces short texts that Windows read in the same place. A longer text there is taken for speech, and stays.
4. Common ones are translated with the list in `SoundEffects.cs`, as the model tends to spell ドドド out as DODODO. The model translates the rest, and the chosen service steps in when it cannot.
5. Results are saved under a name that includes the model. Without LM Studio a page is saved as one without effects, and they are added later without sending the rest again.
6. `EffectLook.Find` looks for the letters in and around the box, since the boxes of the model can be too small or half a letter off. `Overlay` then clears only those pixels, with `ArtFill` and the model for drawings, or with `SoftFill` when that is off. When it gives null, the whole box is cleared.
7. `EffectLook.Take` measures the original when the page is drawn, so nothing about it is saved. It finds the letters by colour, as parts that do not run on past the box, then goes inward from their edge to find up to two outlines, and fits a curve to their top and bottom. `EffectLook.Shape` bends the translation into that. When `Take` or `Shape` gives null, the effect gets heavy slanted letters as before.

### Painted sound effects
1. `MainForm.PaintEffects` starts when nothing is left to read or translate, and takes the pages on screen first.
2. `Painter` finds ComfyUI Desktop through `%APPDATA%\Comfy Desktop`, unloads the models that LM Studio loaded for a question, and runs `main.py` on a free port with folders of its own in `%LocalAppData%\ImageTranslate\paint`. A Windows job object ends it together with MagTrad. It also ends after a minute without work, and before LM Studio is asked something, as the models do not fit on the card together.
3. Ideogram gets the effect with some of the drawing around it, and a caption in the JSON form it was trained on. Up to 4 effects are painted, and then read by its text encoder, which is a vision model too. A wrong one gets one more try.
4. `PaintedEffect.Cut` keeps only the pixels that changed. It refuses a painting that runs into other text. When letters run past the edge, a larger part is painted.
5. Results are `.paint` files beside the page's JSON, named after the text, the translation and the place. An empty one means that it did not work out. `Overlay.Render` puts them in place of its own lettering.

Vertical effects are left out, as Ideogram drew 1 of 3 wrong and Qwen Image 2.1 all 3. The licence of Ideogram 4.6 was only looked up in articles, not in its own text: non-commercial, with an exception for companies below US$1 million a year. Read it before MagTrad is shared with this feature.

An answer that starts with an empty `<think>` block keeps the model from thinking aloud, which takes many times longer. LM Studio loads the model at the first question and unloads it after 10 minutes without use. Another port can be set as `EffectsAddress` in `settings.json`.

### LibreTranslate on this PC
1. `MainForm.OfferLibre` offers what is missing. `LocalLibre.InstallAsync` runs `libretranslate/install.ps1`, which downloads uv (its checksum is in the script), Python 3.12, LibreTranslate 1.11.0 and the language files into `%LocalAppData%\MagTradLibreTranslate`.
2. `models.py` gets the pairs to and from English and writes them to `languages.txt`, last of all. The app goes by that list.
3. `serve.py` runs the server at `127.0.0.1:5017`. It ends when `languages.txt` changes, or after 15 minutes without use.
4. `serve.py` changes two things in LibreTranslate: translated text is not written to the log, and the punctuation of a translation stays as the model gave it.

To move to a newer LibreTranslate, change `$libre` and `$newest` in `install.ps1`. Existing installations are only updated when `install.ps1` runs again, such as when a language is added. LibreTranslate is under AGPL-3.0. It is downloaded by the person, and not part of MagTrad's files.

### Add-on
`page.js` finds and replaces images on the page. `background.js` passes them to `BrowserHost.exe`, which reads, translates and redraws them with the Windows app's own code and settings.

### Android app (`android/source`, Kotlin)
- `core`: bubbles, lettering and reading of columns, in plain Kotlin with tests.
- `app`: screens, folders, websites (`assets/page.js`), Google ML Kit for reading and offline translation, and the online services.
- Android 9 or newer (minSdk 28, targetSdk 36).

### Names that are old on purpose
Changing these would lose settings or break an add-on that is already set up:
- `%AppData%\ImageTranslate` (settings) and `%LocalAppData%\ImageTranslate` (website results and add-on link).
- The add-on's host name, `app.comictranslator.host`.
- The Kotlin package, `app.comictranslator`.
- `Image Translate data`, the results folder that Android uses, and that Windows keeps using where it exists. Windows creates `MagTrad data` elsewhere.

The add-on's ID follows from `key` in its `manifest.json`, and `BrowserSetup.cs` holds the same ID. They must match, or the browser refuses to start the host. The private key for that ID was not kept, so a store version would get another ID, which then has to go into `BrowserSetup.cs`.

## 5. How to build

### Windows app and add-on host
Needs a .NET SDK. Checked on January 1, 2027, with SDK 8.0 on Linux: both projects build without errors or warnings.

    cd source
    dotnet build ImageTranslate.csproj -c Release -o ../build/app
    dotnet build browser/BrowserHost.csproj -c Release -o ../build/host

`../build` is only an example. Close MagTrad first, then copy these over the ones in this folder:
- from `build/app`: `MagTrad.exe`, its `.config`, the `.dll` files and `fonts`
- from `build/host`: `BrowserHost.exe` and its `.config`

These are not made by the build and have to stay beside the program: `model`, `browser add-on`, `licences`, `libretranslate`, `Add languages.cmd` and `README.txt`. A build on Linux also leaves out `DirectML.dll`. It comes from the NuGet package Microsoft.AI.DirectML, `bin/x64-win`.

Raise the version in both `.csproj` files. The add-on has its own in `manifest.json`. After changing the add-on, click the reload arrow on its card on the browser's extensions page.

### The model for filling in drawings
Only needed when the model changes; the finished one is in `model`.
1. Get `lama_large_512px.ckpt` from huggingface.co/dreMaz/AnimeMangaInpainting (MIT by its page; LaMa itself is Apache 2.0).
2. Run `python source/tools/make-fill-model.py lama_large_512px.ckpt fill.onnx`. It needs torch, numpy, onnx, onnxscript and onnxruntime.
3. Put it in `model`, whole as `fill.onnx.0` or cut into parts `fill.onnx.0`, `fill.onnx.1` and so on. The app joins them in order. The current parts are 24 MiB each.

DirectML fails on matrix multiplication with 5 dimensions (onnxruntime issue 33549). The script therefore rewrites LaMa's Fourier steps with at most 4, and ordinary LaMa exports may fail on the graphics card.

### Android app
Needs JDK 17 or newer and the Android SDK, platform 36. The project has no Gradle wrapper, so open `android/source` in Android Studio, or install Gradle 8.13 or a later 8.x version. It was not rebuilt for this log.

    cd android/source
    gradle :core:test
    gradle :app:assembleRelease    # APKs in app/build/outputs/apk/release
    gradle :app:bundleRelease      # the .aab for Google Play

- Name, ID, developer name and contact address are in `gradle.properties`. The last two are empty, and the privacy policy then refers to the Google Play page.
- Raise `versionCode` in `app/build.gradle.kts` for every upload.
- Without the `signing` folder the app is built but not signed.

### Publishing a new Windows version
Installed copies find new versions in the releases of `SuperUsefulsoft/MagTrad`. That only works while the repository is public.
1. Raise the version in both `.csproj` files, build, and run the tests.
2. Commit and push, then push a tag with the same version: `git tag v4.12.0` and `git push origin v4.12.0`.
3. `.github/workflows/release.yml` then runs `release.ps1` on GitHub and publishes `MagTrad-4.12.0.zip`. It takes a few minutes, and shows under Actions.

`release.ps1` can also be run here, and its zip uploaded to a release by hand. The names of the tag and the file have to be exactly like this. The zip has no `model` folder, so a new copy does not fill in drawings.

`Updater` takes the latest release only when it is newer, comes from this repository and has the SHA-256 that GitHub gives. It renames the old files, as Windows allows that while they are in use, and deletes them at the next start. In a folder with `.git`, such as this one, it only replaces the `.exe`, `.dll` and `.config` files. The program is not signed, so whoever can publish in the repository can send an update to everybody: protect the GitHub account with two-step sign-in. Publish releases of the Android app as a pre-release, as they would otherwise hide the latest Windows version.

## 6. Git, and what is kept out of it

**The Android signing key must never go into Git.** It is in `android/source/signing`: `comic-translator.jks` and `signing.properties`, which holds its password.
- **Back up the whole folder** somewhere safe and private. Android refuses an update signed with another key, so losing it means that installed apps can't be updated.
- `.gitignore` and `android/source/.gitignore` leave the folder out when you use Git itself. Dragging files onto the GitHub website ignores those files, so leave the folder out by hand there.
- If the key is ever published, deleting it in a later commit is not enough, because it stays in the history.

In Git: `source`, `browser add-on`, `android/source` without `signing`, `android/play`, `licences`, `fonts`, the README files, `Add languages.cmd` and this log.

Left out by `.gitignore`, besides the key:
- The `.exe`, `.exe.config`, `.dll`, `.apk` and `.aab` files. They can be built again, so they fit better as a GitHub release.
- The `model` folder, 106 MB in five parts. A fresh copy from Git does not fill in drawings until this folder is put beside the program. Back it up, or make it again as in section 5.

`MagTrad.aab` (version 1.2, 42 MB) was too large to copy here automatically. Download it separately, or build it again with the key.

Old files that are no longer used: `android/ComicTranslator.apk` and `android/ComicTranslator-32bit.apk`.

## 7. Limits and untested parts

### Not tested yet
- **Windows:** text recognition on comic pages, the folder picker, the folder tree, the fonts and the look on a real PC. Tests used stand-ins under Mono on Linux, with Tesseract in place of Windows text recognition for some of them.
- **Graphics card:** DirectML runs on the RTX 5080 (see check 1 below), but only with an empty test image. How filled-in drawings look from the card has not been checked.
- **Sound effects:** tested on January 1, 2027 with three drawn pages and an RTX 5080. All 9 effects in Japanese, Chinese, Korean and English were found, and none on a page with only speech. Two strongly warped ones were misread. It took 3 to 4 seconds a page. "Retry area" told effects from speech in 6 of 6 tries, and misread the same two. The code for website images works with them too, but was not tried in a browser. Not tried on real comics.
- **Style of sound effects:** tested on January 1, 2027 with 14 drawn effects, also as large, strongly compressed JPEG files. Colour and outline were right in all 720 tries with 12 of them and boxes up to a tenth off, and the length in all but those with one thin character, which was measured a little short. Slightly ragged edges are drawn smooth, and a tilted effect of one or two letters is drawn upright. Not tried on real comics, where hand-drawn effects vary much more.
- **Add-on:** tested in Chromium on Linux with a small test site. Not in Edge, on Windows or on real comic sites.
- **Android:** only an emulator. Not a real phone, a real comic or a real comic site.
- **Online services:** only pretend servers, except one sentence with MyMemory in check 1. No real key for DeepL, Google, Microsoft or libretranslate.com was tried.
- **Second service:** tested on January 1, 2027 with MyMemory, whose limit was really used up, and LibreTranslate on the PC behind it. Other pairs only with stand-ins. Not tried in the add-on.
- **Second language in images:** tested on January 1, 2027 with drawn Chinese pages with Japanese effects. On a plain page all 4 bubbles and 4 effects were read and translated, where Chinese alone gave 2 bubbles and no effects. On a page with warped effects Windows found a part of 1 of 3, and the local AI 2 of 3 and misread the last. Sending a text again as the second language was only tested with stand-ins. Japanese effects in kanji alone cannot be told from Chinese when reading. Not tried on real comics or in the add-on.
- **Wording by local AI:** tested on January 1, 2027 with drawn pages in Japanese, Chinese and Korean, translated to English by LibreTranslate and reworded by Qwen3-VL 8B. Most lines got better and many wrong ones were corrected, such as "Contact Us" to "Wait a sec!". A few stayed stiff or missed the tone. It took about a quarter of a second a bubble. These pages have no people in them, so how much the picture helps is not known. Not tried with other services, other target languages, real comics or the add-on.
- **Painted sound effects:** tested on January 1, 2027 with three drawn pages and an RTX 5080. All 11 horizontal effects were painted and spelled right, with the drawing behind them restored. It took 10 to 20 seconds each, and up to 43 for the first two. The letters can be thinner than the original ones. The reading check once took a malformed vertical word for right. In the real window, a folder of two pages, no ComfyUI, too little memory, a wrong spelling and closing while it paints were tried. Not tried: real comics, long strips, other target languages, other graphics cards and other ComfyUI versions than 0.50.0.
- **Updating:** tested on January 1, 2027 with a pretend GitHub: a real copy of 4.12.0 updated itself to a test version while the browser link was running, and opened again. Damaged, wrong and locked files left the old version in place. Not tried: the real GitHub, and the release workflow there.
- **LibreTranslate on this PC:** tested on January 1, 2027, in test folders: a cancelled and a complete installation (38 seconds including the first page), adding Korean, starting, stopping and translating to English. Not tried: a target language other than English, the add-on in a browser, and a PC with a slow connection. Chinese was good in 5 of 5 sentences. Japanese and Korean were often wrong: 行くぞ！ became "Contact Us" and 빨리 도망쳐! became "Getting Started!". It could not be compared with MyMemory, whose limit for that day was used up.

### First checks to do
1. **Passed on January 1, 2027**, on Windows 11 Pro with an RTX 5080: `"C:\Git\MagTrad\MagTrad.exe" --check`. It tests reading, translating and the graphics card separately.
   - Languages that can be read on that PC: English, French, Japanese, Korean, Simplified and Traditional Chinese.
   - It read "Hello world 123" correctly, and MyMemory translated a French sentence.
   - The model that fills in drawings ran on the RTX 5080, in 24 ms for one piece of text.
2. Open a small folder of real comics on Windows, with both bubbles and text on drawings.
3. Load the add-on and open a real comic page.
4. Install `android/MagTrad.apk` on a phone.

### Known limits
- Handwriting and stylised lettering are often misread or missed. So are sound effects, unless the local AI is switched on.
- Windows reads 31 languages, but not Thai, Hindi, Hebrew or Vietnamese. Android reads Japanese, Chinese, Korean, Hindi, Marathi, Nepali and about 30 languages in Latin letters, but not Russian, Greek, Arabic, Hebrew or Thai.
- Filled-in drawings are a guess, and can be smudged or show stray marks.
- Style matching is cautious: about half the handwritten and brush samples, and 3 in 10 serif ones, still got the comic font.
- MyMemory allows about 5,000 characters a day, which one folder can use up. With an e-mail address, a setting on Windows only, it allows about 50,000.
- Some websites protect their images. On Android, images set as a page background are not translated, and a bubble cut across two images is read as two halves.
- The add-on is not in a store. Developer mode has to stay on in the browser, or it stops.
- `MagTrad.exe` is not signed, so Windows may warn about it.

### Tests
`android/source/core` has 10 tests in `CoreTest.kt`.

`tests` has 202 checks of clearing, updating, the sound effects, their style, painted ones, the second service, the second language, the wording and LibreTranslate on Windows. Run `dotnet build tests/Tests.csproj -c Release -o build/tests` and then `build/tests/Tests.exe`. With the paths of images, it reads, translates and draws them for real, with LM Studio and the graphics card, and puts the result beside each. For filling in drawings, copy `model` and `DirectML.dll` beside it first. Speech gets a stand-in text there. With `--libre` and the folder of an installed LibreTranslate, it starts that and translates with it.

The other 172 checks that the Windows app had at version 4.3.0 **are not in this folder**, so new ones have to be written.

### Idea not done yet
"Retry area" reads vertical text much better than the first reading on Windows did in tests. The same method could be used when a page is first read there.

## 8. Google Play

### Files

| Where in Play Console | File |
|---|---|
| App bundles | `MagTrad.aab` (section 6) |
| App icon | `android/play/icon-512.png` |
| Feature graphic | `android/play/feature-graphic-1024x500.png` |
| Phone screenshots | At least 2, still to be taken on a phone |
| Privacy policy | The web address of `android/play/privacy-policy.html`, still to be put online |

### Steps
1. Try the app on a real phone.
2. Search for MagTrad on Google Play and in trademark registers. Only a web search was done, and the closest name found was MagTrack.
3. Put the privacy policy on a public web page.
4. Create the developer account (US$25 once). Google shows a personal account's legal name, country and developer e-mail publicly, and the full address too if the app makes money.
5. Start with internal testing. A new personal account then needs a closed test with at least 12 testers for 14 days in a row before it can publish to everyone.

The ID `app.magtrad` can never change after the first upload.

### Suggested form answers, for version 1.2

| Form | Answer |
|---|---|
| App access | Everything works without signing in |
| Ads, advertising ID | None |
| Target audience | 18 and over, because the app opens any website |
| Content rating | Utility or other. Yes to unrestricted internet access or being a browser |
| News, health, financial, government | No |
| Photo and video permissions | Not used |
| Data safety: device or other IDs | Collected, required, not shared. Google ML Kit sends an installation ID |
| Data safety: diagnostics | Collected, required, not shared. Google ML Kit sends device model, speed and error codes |
| Data safety: other user-generated content | Collected, optional, not shared. The text in images goes to an online service only if the person chooses one |
| Encrypted in transit | Yes |
| Way to ask for deletion | No, the developer holds no data |

Google's rules were checked on January 1, 2027, so check them again before you submit.

**Largest risk of rejection: copyright.** Use screenshots only of pages that you drew or have permission for, and do not name manga titles or scan sites. Google also asks for a credit next to its translations; the app has "Powered by Google Translate" and the disclaimer in Settings.

## 9. Useful facts for development

- **Copying to the PC** was limited to 25 MB per file, which is why the model is in parts and the APKs are compressed.
- **Fonts under Mono on Linux:** fonts loaded from a file draw as boxes or nothing. Install them in `~/.fonts` for tests. It is not a fault in the app.
- **Language detection on Android:** Google's Chinese reader sees a few Chinese characters in Hindi text, so a few characters do not prove that a page is Chinese.
- **Free amounts of the services,** as read on January 1, 2027: Google Translate 500,000 characters a month, then US$20 per million. Microsoft Translator 2 million a month on plan F0.
- **Licences:** Comic Neue, Bangers, Patrick Hand and Crimson Text are under the SIL Open Font License. Luckiest Guy and Permanent Marker are under Apache 2.0. The texts are in `OFL-ComicNeue.txt`, `fonts` and `licences`. Keep them with the app.

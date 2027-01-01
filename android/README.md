# MagTrad for Android

An image viewer that shows comics in Japanese, Chinese, Korean and many other languages with a translation in place of the original text.
Needs Android 9 or newer.

## Install
1. Copy `MagTrad.apk` to the phone or tablet, for example by USB, e-mail or a cloud drive.
2. Tap the file there. Android asks once to allow installing apps from that source.

If an old device says that the app is not compatible, use `MagTrad-32bit.apk` instead.

To update, install the newer file over the old one. Settings and results are kept. The earlier app, Comic Translator, is a separate one: remove it.

## Use
- **Open folder**: choose a folder with images. Android does not let apps open the whole Download folder or the
  whole storage, so put the comics in a folder of their own, such as `Pictures/Comics`.
- Tap an image to open it. **Swipe** left or right for the next or previous one. Pinch or double-tap to zoom. Tap once to show or hide the bars.
- Long vertical columns get a vertical translation, so that it covers little of the drawing. In round bubbles, other languages than Chinese, Japanese and Korean stay level.
- **Original** switches the translation off and on.
- **Text** shows the text. Correct a misread word there and tap Translate. "Read again" starts the image over.
- **Retry area**: draw a rectangle closely around text that was missed.
- **Fit width** suits tall pages. Long strips always fit the width; move up and down to read them.
- **Save** saves a translated copy. Your own images are never changed.
- **Settings**: 1, 2 or 3 images side by side, languages, translation service, and whether the whole folder is translated ahead.

### Websites
- Tap the **globe** and type an address or a search, or **Share** a page from Chrome, Edge or another browser and choose MagTrad.
- The large images near the part that you read are translated in place, also in pages that load more while you scroll. Small ones, such as covers and logos, are left alone.
- **Hold a finger** on an image to translate one that was left out, or to see the original. **Translate** switches all of it off and on.
- Settings > "Clear website data" removes visited sites, cookies and translated images.

Limits: a bubble that a site cuts in two images is read as two halves. Images that a site sets as a background are not
translated. Sign-ins from Chrome or Edge do not carry over, so sign in once inside the app where a site needs it.

The folder is translated in the background while the app is open. When Android closes the app, it goes on the next time.

## Languages
- **Read in images**: Japanese, Chinese, Korean, Hindi, Marathi, Nepali, and about 30 languages in Latin letters, such as
  English, French, Spanish, German, Italian, Portuguese, Polish, Turkish, Indonesian and Vietnamese. "Automatic" finds out
  which one it is. Choosing the language in Settings is faster and surer, above all for pages with little text.
- **Translated to**: more than 70 languages. Settings lists those that the chosen service has.
- Russian, Ukrainian, Greek, Arabic, Hebrew and Thai can be translated to, but not read in images.

## Translation services
| Service | Languages | Cost | Text is sent |
|---|---|---|---|
| On this device (Google ML Kit) | 59 | Free, no limit. 35 to 50 MB for each language, once | Nowhere |
| MyMemory | All in the list | Free, about 5,000 characters a day | To mymemory.translated.net |
| DeepL | More than 60 | Your own API key | To DeepL |
| Google Translate | All in the list | Your own API key. 500,000 characters a month free, then paid | To Google |
| Microsoft Translator | Nearly all | Your own key and region. 2 million characters a month on the free plan | To Microsoft |
| LibreTranslate | Nearly 50 | Your own server, or an API key for libretranslate.com | To that server |

Images never leave the device. Google ML Kit, which reads the text, sends Google technical usage figures, such as the
device model, but reading itself happens on the device.

## Saved results
They are in the subfolder `Image Translate data` in the folder that you open, one small `.android.json` file for each
image. Translated images of websites are in the app's own cache, at most 200 MB. The Windows app uses the same subfolder with its own files, so the two do not disturb each other.

## Build
Needs JDK 17 or newer and the Android SDK (platform 36). Android Studio opens the folder as it is, or run:

    gradle :core:test            # tests of reading and lettering
    gradle :app:assembleRelease  # app/build/outputs/apk/release
    gradle :app:bundleRelease    # the file that Google Play takes. Raise versionCode in app/build.gradle.kts for each upload

- `core`: bubbles, lettering and reading of columns. Plain Kotlin, without Android.
- `app`: the screens, websites (`assets/page.js` runs in the page), folders, text recognition and translation services.
- `gradle.properties`: the app's name and ID.
- `signing`: the key that signs the app. Keep it, and keep it private: updates only install over the app when they are signed with the same key.

The comic lettering is Comic Neue, used under the SIL Open Font License (`OFL-ComicNeue.txt`).

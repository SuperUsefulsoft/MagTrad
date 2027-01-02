MAGTRAD
An image viewer that shows images with their text translated in place, such as Japanese, Chinese
and Korean comics in English. Many other languages can be chosen. Needs Windows 10 or 11.

SET UP (once)
1. Double-click MagTrad.exe. Windows may warn that it is not signed.
2. If a yellow bar says that a language cannot be read yet, click Install and accept the
   administrator prompt. It installs Microsoft's own text recognition. Then restart the app.

BROWSER
- Click "Open folder", or drop a folder or an image on the window.
- Click an image to open it, or a subfolder to go into it. "Up" goes to the folder above.
- The folder tree on the left goes to any folder on the computer. Drag its edge to change its
  width, or click "Folders" to hide it.
- A green mark shows that an image is translated. The folder is translated in the background, and
  the bottom of the window shows how far it is.
- A folder that you only pass through is not translated until you open an image in it.

IMAGE
- Turn the mouse wheel to go to the next or previous image. Esc goes back to the browser.
- "Original" switches the translation off and on. "Text" shows the text beside the image, where you
  can correct a misread word and translate it again. The correction is saved.
- "Fit width" suits tall pages. The wheel then scrolls to the end of the page before it goes on.
- To see 2 or 3 images side by side, press 2 or 3, or choose it in Settings. They run from left to
  right, and the wheel then moves by 2 or 3 images. Press 1 for one at a time. Click one of them to
  choose which one "Text" and "Save" are for.
- If a piece of text was missed or misread, click "Retry area" (or press R) and draw a rectangle
  closely around it. That part is read again in several ways, translated, and saved with the rest.
- "Save" saves a translated copy. Your own image files are never changed.

FULL SCREEN
- Press F11, double-click the image, or click "Full screen". Esc leaves it.

WEBSITES, IN CHROME OR EDGE
- In the app, click "Websites" and follow the steps to add the add-on. This is needed once per browser.
- On a page with comics, click the MagTrad icon in the browser, or press Alt+Shift+T. Images
  are translated in place as you scroll to them. It goes on when you open the next page of that website in
  the same tab. Click the icon again to stop.
- The bar in the corner of the page switches back to the original, and can turn the translation on by
  itself on that website.
- For one image, right-click it and choose "Translate this image".
- It uses the languages and the service from Settings. The app's window can be closed.
- It translates images only. For normal text on a page, use the translation that Chrome and Edge have.
- Keep the folder "browser add-on" and BrowserHost.exe where they are. If you move the program's folder,
  start the app once and load the add-on again from the new place.

KEYS
  Arrows, Page Up, Page Down, Home, End   move between images
  Enter / Esc      open an image / go back        F11      full screen
  Backspace        folder above                   O        original or translation
  W                fit width                      T        text beside the image
  1, 2, 3          images side by side            F4       show or hide the folder tree
  Ctrl+O           open a folder                  Ctrl+S   save a translated copy
  R                read a part of the image again
  F5               read the image again, without its saved result, corrections or retried parts

SETTINGS
Images side by side. Language in the images, language to translate to, translation service, and whether the whole
folder is translated ahead.

LETTERING
- With "Match the style of the original lettering" ticked in Settings, each translation gets a font in
  the style of the original: heavy, slanted, serif, handwritten or marker. Normal speech, and text
  whose style is not clear, gets the comic font. It is a similar style, not the same font.
- This works for text on a plain background, such as a speech bubble, and for sound effects. Translations in other alphabets
  only get bold or serif letters, as the matching fonts have Latin letters.

VERTICAL TEXT
- A tall column of Japanese or Chinese that is not in a bubble gets a translation that also runs from
  top to bottom, in the place of the column. English and such lie on their side; Chinese, Japanese and
  Korean stand upright.
- In a bubble the translation stays horizontal, unless it would be much smaller that way.

TEXT OUTSIDE BUBBLES
- Text that is straight on a drawing is taken off, and the drawing behind it is filled in by a model
  that runs on your graphics card. The translation goes in its place, with an outline. Nothing is sent
  anywhere for this.
- What is filled in is a guess. It can be a little blurred, or have something that was not there.
  For sound effects, only the letters are taken off, and the drawing next to them stays as it was.
- It can be switched off in Settings. Such text then gets a plain patch behind it.
- Without a suitable graphics card the processor does it, which takes a second or more for each piece
  of text. A bar at the top of the window says so, and why.
- To see which card is used and how fast it is, run MagTrad.exe with --check after its path.
- It needs the folder "model" and the .dll files beside MagTrad.exe.

SOUND EFFECTS
- Words like BOOM that are drawn into the picture are mostly missed by Windows. An AI model on your own
  graphics card can find, read and translate them. Nothing is sent over the internet for this.
- It needs LM Studio (lmstudio.ai), which is free, with a model that can see images, such as Qwen3-VL 8B.
  That takes about 8 GB of graphics memory. Other kinds of models may put the effects in the wrong place.
- Tick "Read sound effects drawn in the picture" in Settings. If LM Studio is not running, a yellow bar
  says so, and "Start it" starts it. Until then, pages are translated without their sound effects.
- It adds a few seconds to each page, and a little more for the first one. LM Studio frees the memory
  again after 10 minutes without use.
- With "Match the style of the original lettering" ticked in Settings, a translated effect is drawn like
  the original: its colours, outlines, slope, curve and growing letters, in a similar font. When the
  original cannot be made out, the effect gets heavy slanted letters.
- Folders that were translated before only get their sound effects added. Nothing else is sent again.
- If one is missed, use "Retry area" on it. English sound effects stay as they are when you translate to
  English. Very distorted ones can still be misread.

PAINTED SOUND EFFECTS
- Tick "Paint sound effects with Ideogram" in Settings. An image model on your graphics card then removes
  the original effect, restores the drawing behind it, and paints the translation in the same style. It
  needs "Read sound effects drawn in the picture" too. Nothing is sent over the internet for this.
- It needs ComfyUI Desktop, with Ideogram 4.6 and the two files that belong to it (19 GB together), a
  graphics card with 16 GB, and about 8 GB of free memory. MagTrad runs the engine of ComfyUI
  by itself. ComfyUI does not have to be open, and nothing in it is changed.
- It is slow: 10 to 20 seconds an effect. You see the usual lettering first, and the painted one takes its
  place when it is ready. Reading and translating go first. The result is saved, so each one is painted once.
- Each painted word is read again. When it is spelled wrong twice, the usual lettering stays. That
  check can miss a badly drawn letter.
- Effects from top to bottom, long ones, and languages with other letters than ours keep the usual lettering. So
  do images in the browser add-on.
- Ideogram has its own licence for the model. It is reported to be free for personal use, and limited for
  business use. Read the terms at Ideogram before you use it for work or share the results.

LANGUAGES
- "Language in images": Automatic tries every language that Windows can read on this computer, and
  keeps the best result. If it picks the wrong one, or is slow, choose the language yourself.
- "Also in images" is for images in two languages, such as a Chinese comic with Japanese sound effects.
  Choose Chinese above and Japanese here. Text that is clearly in the second language is then added, and
  text that could not be translated from the first language is tried again as the second. This works
  without the local AI too, but only the local AI can read strongly distorted effects.
  Pages that were read before are read and translated once more after you change this.
- Windows can read 31: Arabic, Bosnian, Bulgarian, Chinese (Simplified and Traditional), Croatian,
  Czech, Danish, Dutch, English, Finnish, French, German, Greek, Hungarian, Italian, Japanese, Korean,
  Norwegian, Polish, Portuguese (Brazil and Portugal), Romanian, Russian, Serbian (Cyrillic and
  Latin), Slovak, Slovenian, Spanish, Swedish and Turkish. It cannot read Thai, Hindi, Hebrew or
  Vietnamese.
- Those marked "to be installed" are not on this computer yet. Choose one, click Save, and click
  Install in the yellow bar. To add several at once, run this in the program's folder:
      "Add languages.cmd" fr-FR es-ES ru-RU
- "Translate to" has up to 67 languages. Which ones depends on the service.
- On websites, Automatic leaves text in Latin letters alone, because pages are full of it. Choose the
  language in Settings to translate, for example, French comics there.

NEW VERSIONS
- MagTrad asks GitHub once a day whether there is a newer version. A yellow bar then offers it. Click
  "Update": it is downloaded and checked, and MagTrad closes and opens again as the new version.
- To look now, click "Check for updates" at the bottom of Settings. To stop the daily look, untick "Look for a
  new version once a day". GitHub gets no images, text or settings, but sees your internet address, as any website does.
- Your settings, saved translations and the folder "model" stay as they are.
- MagTrad has to be in a folder that you may change yourself, so not in "Program Files".
- After an update of the browser add-on, click the reload arrow on its card on the browser's extensions page.

SAVED RESULTS
The text, its position and the translations are saved in a subfolder called "MagTrad data"
inside the folder you open, one small file per image. Next time they are used again and nothing is
sent twice. An image that has changed is read again. You can delete the subfolder at any time.
Folders from before the app was called MagTrad keep their subfolder "Image Translate data".

TRANSLATION SERVICE
Choose one in Settings. Keys are stored encrypted for your Windows account. The link under the key opens the
page of the service where you can make one.
- MyMemory works at once, with no account. It allows about 5,000 characters a day, or about 50,000
  if you fill in an e-mail address, which is then sent to MyMemory with each text.
- DeepL often gives the most natural translation. It needs an API key from deepl.com.
- Google Translate needs an API key from Google Cloud (console.cloud.google.com), with the Cloud
  Translation API and billing switched on. The first 500,000 characters a month are free. After
  that, Google charges you.
- Microsoft Translator needs the key of a Translator resource from portal.azure.com. The free plan
  (F0) has 2 million characters a month. Fill in the region too, unless the resource is global.
- LibreTranslate is open source, and can run on this PC: see below. Or use libretranslate.com with a
  paid key, or fill in the address of another server.
When a limit is reached, the folder stops there and keeps what is done. Open the folder again later
to continue, or choose another service.
- "If it fails, use" in Settings takes a second service, which translates when the first one cannot: its
  limit is used up, it cannot be reached, or it refuses the key. Then the text goes to that one too. After
  a limit, the first service is tried again after half an hour, or when you click Save in Settings.
  The bottom of the window says which one translated the image. Images done by the second one are kept.

BETTER WORDING WITH LOCAL AI
- Tick "Improve the wording to suit the picture" in Settings. After the translation service, a model in LM
  Studio on this computer looks at each bubble and its surroundings, and rewrites the translation so that it
  sounds natural and suits the speaker. It often corrects plain mistakes of the service too.
- It needs LM Studio with a model that can see images, the same as for sound effects. No image or text goes
  to anyone else for this. It takes well under a second a bubble on a good graphics card.
- Without LM Studio you see the translation of the service, and the wording is improved the next time.
- The model can be wrong too. Switch it off to see the translation of the service again: both are saved.

LIBRETRANSLATE ON THIS PC
- It is free, has no limit, and no text leaves your computer. Its language files are small, so expect
  good results for Chinese, but many mistakes in Japanese and Korean, above all in short sentences.
- In Settings, choose LibreTranslate, and "This PC" behind "LibreTranslate on". Click Save, and then Install in the
  yellow bar. It downloads about 550 MB and uses about 900 MB on the disk. It needs no
  administrator, no account and no Python.
- It gets the languages you need. When another one is needed, a yellow bar offers to add it.
- MagTrad starts it when there is something to translate. It uses about 400 MB of memory, and ends when
  you close MagTrad, or after 15 minutes without use when the browser add-on started it.
- To remove it, close MagTrad and delete the folder %LocalAppData%\MagTradLibreTranslate.
- The folder "libretranslate" beside MagTrad.exe has the installer. Keep it there.

PRIVACY
On websites, the add-on does nothing until you turn it on for a page or website. It then works the same way: images are
read on your computer, and only their text is sent. That text is kept for 60 days in %LocalAppData%\ImageTranslate,
so that a page seen again is not sent again.
Images stay on your computer. The text found in them is sent to the translation service you chose, unless that is LibreTranslate on this PC. With
"Translate the whole folder in the background" ticked, that means the text of every image in the folder you open.

LIMITS
- Clear printed text works best. Handwriting, stylised lettering and vertical manga text are
  often misread. For sound effects, see above.
- In a speech bubble only the letters are cleared, and the English is wrapped and made smaller
  to stay inside the bubble's shape.
- It opens JPEG, PNG, GIF, BMP and TIFF, and WebP, HEIC or AVIF when the Windows extension for
  it is installed. Images in subfolders are not included.

IF SOMETHING DOES NOT WORK
Press Windows+R and run MagTrad.exe with --check after its path. It tests reading and
translating separately, and shows which part fails.

The fonts are Comic Neue, Bangers, Patrick Hand and Crimson Text, used under the SIL Open Font
License, and Luckiest Guy and Permanent Marker, used under the Apache License 2.0. The licences are
in OFL-ComicNeue.txt and in the folder "fonts". Keep that folder beside MagTrad.exe.
The folder "licences" has those of the model that fills in drawings (LaMa), ONNX Runtime and DirectML.

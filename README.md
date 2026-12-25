<div align="center">

<img src="assets/linguix.png" width="96" alt="Linguix logo">

# Linguix

**Translate anything on your screen without leaving your book or movie.**

![Windows 10 and 11](https://img.shields.io/badge/Windows-10%20%7C%2011-0078D4)
![C#](https://img.shields.io/badge/C%23-.NET%20Framework%204-7C3AED)
![Size](https://img.shields.io/badge/app%20size-280%20KB-22C55E)
![No dependencies](https://img.shields.io/badge/installs-none-F59E0B)
[![MIT license](https://img.shields.io/badge/license-MIT-2563EB)](LICENSE)

[Get started](#get-started) · [Features](#features) · [Shortcuts](#shortcuts) · [Offline data](#offline-dictionary-data-and-licences)

<img src="docs/hero.png" width="860" alt="Linguix window">

</div>

Linguix waits in the tray. Select text in any app, press **F10**, and a glass window opens with the translation, pronunciation, examples and synonyms. It was built for reading English books, watching movies and preparing for TOEFL or IELTS.

| | |
|---|---|
| 🌍 **Auto-detect** | English to your language, and any other language to English |
| 🎬 **Reads the screen** | Drag a box around subtitles or text in a picture |
| 🔊 **Pronunciation** | US and UK voices, slow mode, and practice with your microphone |
| 🧠 **Flashcards** | Words you look up are saved and come back for review |
| ✈️ **Offline dictionary** | 125,000 English words, with Dari/Persian and Pashto translations |
| 🪶 **Light** | About 3–7 MB of memory while it waits |

| Whole sentences | Flashcard review |
|:---:|:---:|
| <img src="docs/sentence.png" alt="Whole sentences"> | <img src="docs/review.png" alt="Flashcard review"> |

## Get started

1. Download this repository (**Code › Download ZIP**) and unzip it.
2. In that folder, run `powershell -ExecutionPolicy Bypass -File .\build.ps1`. It creates `Linguix.exe` with the C# compiler that ships with Windows.
3. Run `Linguix.exe` and press **F10**.

## Shortcuts

| Action | Key |
|---|---|
| **Translate the selected text** (or open an empty box) | **F10** |
| **Capture text from the screen** (subtitles, images, scanned PDFs) | **Ctrl + F10**, then drag a box |
| Translate now | **Enter** (it also translates on its own when you stop typing) |
| Pronounce / pronounce slowly | **Ctrl + Enter** / **Ctrl + Shift + Enter** |
| **Practise pronunciation** with your microphone | **Ctrl + M** |
| Save to your vocabulary notebook | **Ctrl + S** |
| **Review saved words** (flashcards) | **Ctrl + R**, or the "words" chip, or the tray icon |
| Swap direction (English → language / language → English) | **Ctrl + D**, or the ⇄ button |
| Move the window | Drag any empty part of it (double-click resets the position) |
| Close | **Esc**, or click anywhere else |

## Features

- **Auto-detect (default).** Type in any language. English is translated into your language (Dari by default), and anything else (Persian, Pashto, Spanish, German, Turkish…) is translated into English. The label shows what was detected, e.g. `Auto · Spanish → English`. Whole sentences are detected very reliably. For single words, Linguix checks the English dictionary first, then tries common languages. A few foreign words that English has borrowed (like "gracias") are treated as English. To force a direction, pick it from the language menu.
- **Two-way translation.** By default English goes to your language (Dari). Press ⇄, or pick `Dari → English` in the language menu, to translate into English. This also works for Latin-script languages like Spanish or Turkish. Typing Persian or Pashto always goes to English automatically. The input box switches to right-to-left for Persian and back for English.
- **Dictionary help for single words.** You get the real IPA pronunciation (for example `/ɹɪˈlʌktənt/`), other meanings by part of speech, an English definition, **3 example sentences** with the word highlighted, and **similar words** (useful for IELTS writing).
- **Pronunciation.** Google's natural voices, with a **US / UK** accent switch and a slow mode. Without internet it uses the voice built into Windows.
- **Pronunciation practice.** Press **Practise** and say the word or sentence. You get a score, each word coloured green (good) or red (needs work), and what the computer heard. This uses Windows' own speech recognizer, so treat the score as a guide, not an official exam grade.
- **Vocabulary notebook.** Every dictionary word you look up is saved automatically when you close the box. Sentences can be saved with **Save**. They're stored in `vocab.tsv` next to the app, which opens in Excel or Notepad.
- **Flashcard review (spaced repetition).** Review shows the word; press Space to see the meaning, then choose **Forgot / Got it / Easy**. Words you know come back after longer gaps (1, 3, 7, 14, 30… days); words you forget come back in 10 minutes. A few minutes a day builds vocabulary that sticks.
- **Screen capture with text recognition (OCR).** Use **Ctrl+F10** for subtitles burned into a video or text inside a picture. The screen freezes, you drag a box around the text, and Windows' built-in text recognition reads it.
- **Works offline.** Without internet, Linguix answers from its built-in dictionary (`linguix-dict.dat`, 16 MB, next to the app):
  - about 125,000 English words, with definitions, IPA (US and UK), examples and synonyms;
  - Persian translations for about 17,000 English words, and Pashto for about 2,000;
  - about 16,000 Persian and 1,400 Pashto words translated into English;
  - word forms like "books", "went" or "reluctantly" are found under their dictionary word.

  Pronunciation then uses the voices built into Windows. For a British offline voice, add "English (United Kingdom)" under Settings › Time & language › Speech › Add voices. Whole sentences still need the internet. The status bar shows `● Offline` when the dictionary is used. Words you looked up earlier in the same session also keep working offline.
- **Glass look.** The window blurs and slightly colours what's behind it, live, and works even when Windows transparency effects are off.

**Note:** to make the live glass work, the window is hidden from screen captures, so it won't appear in your own screenshots or screen recordings.

## Settings (`settings.ini`, next to the app)

```
lang=fa-AF             # fa-AF (Dari), fa (Iranian Persian), ps, ur, ar, tr, es, de ...
hotkey=F10
ocr_hotkey=Ctrl+F10
accent=US              # US or UK
grab_selection=true    # false = F10 always opens an empty box
auto_save_words=true   # false = only save words when you press Save
direction=auto         # or from_english / to_english
```

After you change a shortcut, restart the app (tray → Exit, then run it again).

## For developers

```powershell
powershell -ExecutionPolicy Bypass -File .\build.ps1                 # build
.\Linguix.exe --selftest C:\some\folder                         # checks OCR, speech, lookups, renders windows to PNG
```

| File | Contents |
|---|---|
| `src/App.cs` | startup, settings, Windows helpers, glass window |
| `src/Popup.cs` | translator popup, shortcuts, tray icon |
| `src/Translator.cs` | Google translation, Wiktionary dictionary, Tatoeba example sentences |
| `src/Speech.cs` | text-to-speech and pronunciation practice |
| `src/Vocab.cs` | vocabulary notebook and flashcard review |
| `src/Snip.cs` | screen capture and text recognition |
| `src/SelfTest.cs` | self-test mode |
| `src/Offline.cs` | offline dictionary lookups |
| `tools/build-dict.py` | builds `linguix-dict.dat` from the free data sources below |
| `tests/run-tests.ps1` | offline tests for the dictionary, flashcards and error messages |
| `tools/make-icon.py` | builds the icon files in `assets/` from `assets/linguix-source.png` (needs Python + Pillow) |

## Offline dictionary data and licences

`linguix-dict.dat` is built with `python tools/build-dict.py <folder>` from:
- **Wiktionary** Persian and Pashto entries, via [kaikki.org](https://kaikki.org) (CC BY-SA 4.0 / GFDL)
- **[Open English WordNet 2024](https://en-word.net)** (CC BY 4.0)
- **[ipa-dict](https://github.com/open-dict-data/ipa-dict)** en_US / en_UK (MIT)

## Privacy

Linguix has no account, analytics or tracking. While you're online it does send what you look up to other services:

- **Google Translate** gets the text you translate, and the text you play aloud.
- **[dictionaryapi.dev](https://dictionaryapi.dev)** and **[Tatoeba](https://tatoeba.org)** get single English words, for pronunciation and example sentences.

Don't translate confidential text while you're online. Screen text recognition, pronunciation practice and the offline dictionary run on your PC. Saved words stay in `vocab.tsv` next to the app.

Linguix uses Google's public web endpoints, not the paid API. They come with no guarantee, and Google may limit requests. When that happens, Linguix falls back to the offline dictionary.

## Contributing and license

See [CONTRIBUTING.md](CONTRIBUTING.md) to build, report a bug or send a change. Published builds are on the [Releases](https://github.com/MohAsef-Qayumi/linguix/releases) page.

The code is under the [MIT License](LICENSE). The dictionary file `linguix-dict.dat` has its own terms: see [DATA-LICENSE.md](DATA-LICENSE.md).

## More small Windows apps

- [Glass Notes](https://github.com/MohAsef-Qayumi/glass-notes): sticky notes and daily goals
- [Quick Finder](https://github.com/MohAsef-Qayumi/quick-finder): Spotlight-style search
- [Pulse](https://github.com/MohAsef-Qayumi/pulse): system monitor

---

<div align="center">

Designed & developed by **[Mohammad Asef](https://github.com/MohAsef-Qayumi)**

<sub>Screenshots use sample content.</sub>

</div>

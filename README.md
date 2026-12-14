# MIDI Visualizer (Windows Live Overlay & HTML Web Version)

A lightweight MIDI visualizer available as a **native Windows desktop application for live MIDI piano overlays in OBS Studio**, as well as a standalone browser-based HTML tool.

## Features
* **Live MIDI Keyboard Input (Windows):** Connects directly to your physical MIDI keyboard to visualize live playing in real time.
* **Custom SoundFont Support (`.sf2`):** Load your own SoundFonts into the built-in sound engine (`SoundEngine.cs`) to play any instrument sound you want while performing.
* **Native OBS Studio Transparency:** Built-in transparent background mode lets you layer the live piano visualizer directly over your stream or recording without messy chroma key (green screen) filters.
* **Easy Windows Installer & Uninstaller:** Includes an official Windows setup executable that automatically adds an uninstaller to your Windows Start Menu folder. Works on Windows 10/11.
* **Standalone Web Option:** Also includes single-file HTML versions for browser-based visualization.

## Installation & Usage

### Option 1: Windows Desktop App (Live MIDI & OBS Overlay)
1. Go to the **[Latest Release Page]([https://github.com](https://github.com/Strike-Out-YT/HTML-MIDI-Visualizer/releases/tag/Release))** and download the Windows installer from the **Assets** section.
2. Run the installer and launch **MIDI Visualizer** from your Start Menu. *(Note: An uninstaller is also included in the Start Menu folder if you ever wish to remove it.)*
3. Connect your MIDI keyboard/piano and select it as your MIDI input device.
4. *(Optional)* Load a custom **SoundFont (`.sf2`)** file to change the instrument audio.
5. Toggle **Transparent Mode** on.
6. In **OBS Studio**, add a **Window Capture** source, select the MIDI Visualizer window, and enable **Allow Transparency**. Works best if you crop out the top header with a crop/pad filter.

### Option 2: Standalone HTML Web Version
1. Download `Full-Pack-MIDI-Visual-V3.html` from the file list above or from the Realeases page.
2. Double-click the file to open it in any modern web browser (Chrome, Firefox, Edge).

## Building from Source (Developers)
If you want to modify or compile the Windows desktop app yourself:
* Open `MidiVisualizer.csproj` in Visual Studio.
* Core application files include `App.xaml`, `MainWindow.xaml`, `VisualizerControl.cs`, and `SoundEngine.cs`.

## License & Attribution
This project is licensed under the **Creative Commons Attribution-NonCommercial 4.0 International Public License** (see the `license` file for full legal terms).
* **Credit Required:** If you modify, fork, or feature this software, please credit **Zacharie Ingram (Strike-Out-YT)**.
* **Non-Commercial:** You may not use this software or its code for commercial purposes without explicit permission.
  This does not include making money from videos or streams it is shown in, though I would greatly appreciate being credited.

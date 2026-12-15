# MIDI Visualizer (Windows Live Overlay & HTML Web Version)

A lightweight MIDI visualizer available as a **native Windows desktop application for live MIDI piano overlays in OBS Studio**, as well as a standalone browser-based HTML tool.

## Features
* **Live MIDI Keyboard Input & Sustain Pedal (Windows):** Connects directly to your physical MIDI keyboard to visualize live playing in real time, with full **Sustain Pedal (CC 64)** support.
* **Low-Latency SoundFont Audio (`.sf2`):** Includes **Stein Grand Piano** (`Stein Grand Piano.SF2`) built in as the default low-latency SoundFont, plus a **Load SF2...** button to load any custom SoundFont into the built-in `MeltySynth` + `WASAPI` sound engine (`SoundEngine.cs`).
* **11 Visual Styles & Optimized Particles:** Choose from **Rainbow**, **Solid**, **Solid + Particles**, **RGB**, **RGB + Particles**, **Fire**, **Lightning**, **Neon**, **Ice**, **Galaxy**, and **Velocity**, with clear vertical/horizontal note spacing and a capped, low-allocation particle engine.
* **Customizable Piano & Key Ranges:** Switch between **88, 76, 61, 49, or 25 keys**, pick from **Original**, **Tapered**, or **Thin Tapered** key styles, or test notes directly with mouse clicks.
* **MIDI Recording & Falling-Note Playback:** Record live performances to `.mid` files or load any `.mid` file for Synthesia-style falling-note playback.
* **1080p 60fps MP4 Video Export:** Render any `.mid` file offline at **1920×1080 @ 60fps** with your chosen style, key range, and SoundFont *(requires `ffmpeg.exe` on `PATH` or next to `MidiVisualizer.exe`)*.
* **Native OBS Studio Transparency & Borderless Mode:** Built-in **Transparent** mode and **Borderless (`F11` / double-click)** mode let you layer the live piano visualizer directly over your stream or recording without chroma key filters.
* **Easy Windows Installer & Uninstaller:** Includes an official Windows setup executable that automatically adds an uninstaller to your Windows Start Menu folder. Works on Windows 10/11.
* **Standalone Web Option:** Also includes single-file HTML versions for browser-based visualization. (HTML version is outdated though)

## Installation & Usage

### Option 1: Windows Desktop App (Live MIDI & OBS Overlay)
1. Go to the **Latest Release Page** and download the Windows installer from the **Assets** section.
2. Run the installer and launch **MIDI Visualizer** from your Start Menu. *(Note: An uninstaller is also included in the Start Menu folder if you ever wish to remove it.)*
3. Connect your MIDI keyboard/piano and select it as your MIDI input device.
4. *(Optional)* Load a custom **SoundFont (`.sf2`)** file to change the instrument audio, or use the built-in **Stein Grand Piano** SoundFont.
5. Toggle **Transparent Mode** on (and press **F11** or double-click the canvas for **Borderless** mode).
6. In **OBS Studio**, add a **Window Capture** source, select the MIDI Visualizer window, and enable **Allow Transparency** if shown as an option.
7. *(Optional)* To use **Export MP4...**, install FFmpeg (`winget install Gyan.FFmpeg`) or place `ffmpeg.exe` in the same folder as `MidiVisualizer.exe`.

### Option 2: Standalone HTML Web Version (Outdated)
1. Download `Full-Pack-MIDI-Visual-V3.html` from the file list above or from the Releases page.
2. Double-click the file to open it in any modern web browser (Chrome, Firefox, Edge).

## Building from Source (Developers)
If you want to modify or compile the Windows desktop app yourself:
* Open `MidiVisualizer.csproj` in Visual Studio or VS Code (`.NET 8` Windows).
* Core application files include `App.xaml`, `MainWindow.xaml`, `VisualizerControl.cs`, `SoundEngine.cs`, `MidiSessionManager.cs`, and `VideoExporter.cs`.

## License & Attribution

This project is licensed under a **Custom Non-Commercial License** (see the [LICENSE](license) file for full terms).

- **Free to Use & Stream:** Free for personal use and **allowed in monetized videos and livestreams** (YouTube, Twitch, etc.). Crediting **Strike Out (Strike-Out-YT)** in your video/stream description is appreciated where practical, though not strictly required.
- **No Re-uploads As-Is:** You may download and modify the source code for non-commercial projects, **but you may not redistribute the original installer, HTML files, or source code as-is.** Any shared fork or build must add meaningful new features or quality-of-life (QoL) improvements and include attribution.
- **Commercial Use:** You may not sell this software or use its code in commercial products without explicit written permission.

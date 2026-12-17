# Wreckfest 2 Triple

**Three monitors, three projections, one game window.** An unofficial Windows x64 mod for Wreckfest 2. It works without NVIDIA Surround and leaves Windows display settings unchanged. The control panel is in Russian.

[**Download for Windows x64 ↓**](https://github.com/miva-spec/Wreckfest2-Triple/releases/download/v0.1.0-alpha.1/Wreckfest2-Triple-v0.1.0-alpha.1-win-x64.zip) · [Release notes](https://github.com/miva-spec/Wreckfest2-Triple/releases/tag/v0.1.0-alpha.1) · [Русский](README.md)

> [!WARNING]
> **Early alpha · 0.1.0-alpha.1**
>
> Expect bugs, visual artifacts, distorted seams, misplaced smoke or markers, missing objects, frame drops and occasional freezes. Switching tracks can affect the aspect ratio. Test in single player before joining a race online.

![Triple camera controls and monitor detection](panel.png)

## Quick start

> [!TIP]
> **Already set up triple screens in iRacing?** Click **Импорт app.ini** (Import app.ini) and select `Documents\iRacing\app.ini`, or drag the file into the mod window.
>
> The mod imports your seat height, calculates camera pitch from the horizon position and converts the total horizontal FOV to a vertical FOV for each of the three 16:9 displays. Your iRacing file stays unchanged.

1. Extract the ZIP and open `Wreckfest2-Triple.exe`. You need Windows x64, .NET Framework 4.8 and the Steam version of Wreckfest 2. The executable is unsigned.
2. Check that the three displays have the same resolution and form a continuous horizontal row with aligned top edges. An extra monitor outside the group is fine.
3. Import your iRacing camera settings or adjust the camera manually. **Пропустить обучение** (Skip tutorial) takes you straight to the panel.
4. Start Wreckfest 2 in **Windowed** mode on one of the three displays. Leave the game's own triple-screen and split-screen modes disabled. Set DLSS and Frame Generation before enabling the mod.
5. From the menu, lobby or race, use **Alt + Tab** to open the panel and select **Включить триплу** (Enable Triple). No pause is required. The three views appear once the game supplies a compatible camera. Manual activation persists between events.

Select **Выключить триплу** to restore the normal game window before changing graphics settings or resolution. Exit the game to unload the module completely.

## Display modes

| Per monitor | Game window | Test coverage |
| --- | --- | --- |
| Full HD · 1920 × 1080 | 5760 × 1080 | Simulated setup |
| QHD · 2560 × 1440 | 7680 × 1440 | Physical triple-monitor setup |
| 4K UHD · 3840 × 2160 | 11520 × 2160 | Simulated setup |

Tested with Wreckfest 2 `0.384756`, Steam Build `27407152`. A game update may break compatibility. Frame rates vary with hardware, track and grid size.

## In-game controls

![Camera overlay with seat height, horizon tilt and vertical field of view](camera.png)

| Key | Action |
| --- | --- |
| **Insert** | Open the camera overlay on the centre display |
| **↑ / ↓** | Select height, tilt or vertical FOV |
| **← / →** | Adjust all three views together |
| **Enter** | Save and close |
| **Esc** or the overlay shortcut again | Discard the preview |

Click the shortcut next to **Оверлей** to record a different key or combination. Switching away from the game cancels unsaved adjustments.

## Automatic activation and multiplayer

**Автозапуск в заезде** waits for telemetry indicating that your car is on track in a single-player or multiplayer race. Keep the panel open or minimised and the game in focus. Use manual activation in the lobby. Replays and spectator mode do not trigger auto-start.

The mod loads a rendering module into the game process. Only use it on servers that permit client modifications. Server compatibility is not guaranteed. To return to an unmodified client, close the panel and restart the game.

<details>
<summary><strong>Local files and telemetry</strong></summary>

The app stores its components and settings in `%LOCALAPPDATA%\WF2Triple\Universal`. It leaves the game installation directory untouched.

Auto-start adds a local UDP output at `127.0.0.1:32154` to your Wreckfest 2 profile's `savegame\telemetry\config.json`. For initial setup, launch the panel before the game. To restore the original configuration, exit the game and disable auto-start in the panel. External edits prevent automatic restoration. See `telemetry-*.bak` for the backup. Manual activation works without telemetry.

</details>

## Report a problem

[Open an issue](https://github.com/miva-spec/Wreckfest2-Triple/issues/new) with the mod and game versions, GPU, resolution per display, track, camera, DLSS and Frame Generation settings, and steps to reproduce. A screenshot spanning all three displays helps diagnose seam or smoke issues. Remove personal information first.

For performance issues, use **Замерить 30 с** (Measure 30 seconds) and **Скопировать отчёт** (Copy report). The panel measures scene FPS before frame generation. Include the displayed FPS separately.

## Contributing

The mod is available under the [MIT license](LICENSE). Install Visual Studio 2022 Build Tools with C++ and the Windows SDK, then run `.\native\build_pilot.cmd` from the repository root in PowerShell. The result is `release\Wreckfest2-Triple.exe`.

[Build, tests and code layout](CONTRIBUTING.md) · [Pull requests](https://github.com/miva-spec/Wreckfest2-Triple/pulls) · [Third-party notices](THIRD-PARTY-NOTICES.txt)

---

Independent community project. The game and its assets are not included.

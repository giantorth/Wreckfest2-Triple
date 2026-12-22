# Wreckfest 2 Triple

**Three monitors, three projections, one game window.** An unofficial Windows x64 mod for Wreckfest 2. It works without NVIDIA Surround and leaves Windows display settings unchanged. This fork translates the control panel and in-game overlay into English.

[**Original Russian build for Windows x64 ↓**](https://github.com/miva-spec/Wreckfest2-Triple/releases/download/v0.1.0-alpha.1/Wreckfest2-Triple-v0.1.0-alpha.1-win-x64.zip) · [Original release notes](https://github.com/miva-spec/Wreckfest2-Triple/releases/tag/v0.1.0-alpha.1) · [Benchmarks](#triple-screen-benchmarks) · [Русский](README.ru.md)

> [!IMPORTANT]
> The upstream download still has a Russian interface. To get the English interface, [build this fork from source](#contributing). The screenshots below also show the original Russian interface.

> [!WARNING]
> **Early alpha · 0.1.0-alpha.1**
>
> Expect bugs, visual artifacts, distorted seams, misplaced smoke or markers, missing objects, frame drops and occasional freezes. Switching tracks can affect the aspect ratio. Test in single player before joining a race online.

![Triple camera controls and monitor detection](panel.png)

## Quick start

> [!TIP]
> **Already set up triple screens in iRacing?** Click **Import app.ini** and select `Documents\iRacing\app.ini`, or drag the file into the mod window.
>
> The mod imports your seat height, calculates camera pitch from the horizon position and converts the total horizontal FOV to a vertical FOV for each of the three 16:9 displays. Your iRacing file stays unchanged.

1. [Build](#contributing) and open `Wreckfest2-Triple.exe`. You need Windows x64, .NET Framework 4.8 and the Steam version of Wreckfest 2. The executable is unsigned.
2. Check that the three displays have the same resolution and form a continuous horizontal row with aligned top edges. An extra monitor outside the group is fine. A single desktop that already has the combined size also works, such as a Wine virtual desktop.
3. Import your iRacing camera settings or adjust the camera manually. **Skip tutorial** takes you straight to the panel.
4. Start Wreckfest 2 in **Windowed** mode on one of the three displays. Leave the game's own triple-screen and split-screen modes disabled. Set DLSS and Frame Generation before enabling the mod.
5. From the menu, lobby or race, use **Alt + Tab** to open the panel and select **Enable Triple**. No pause is required. The three views appear once the game supplies a compatible camera. Manual activation persists between events.

The panel stays on top of the game. Minimise it to drive. Press **Insert** in the game to get back: it opens the panel directly in menus, and on track it opens the camera overlay, which has an **Open the Triple panel** button. Starting `Wreckfest2-Triple.exe` again also raises the running panel.

Select **Disable Triple** to restore the normal game window before changing graphics settings or resolution. Exit the game to unload the module completely.

## Match your physical screens

By default the mod assumes that all three screens are equally far from your eyes and that each side screen is turned by exactly one screen's horizontal field of view. Other setups show bends at the seams.

Tick **Match my physical screens** on the camera page and measure:

| Setting | What to measure |
| --- | --- |
| **Diagonal** | Size of one screen in inches. All three must be the same 16:9 size. |
| **Eye distance** | From your eyes to the middle of the centre screen, in cm |
| **Side angle** | How far each side screen is turned towards you. 0° is a flat row, 90° is a right angle. |
| **Gap** | From the edge of one image to the edge of the next, in mm. This is both bezels plus any space between them. |

The panel then calculates the FOV and direction of each view, including a sideways lens shift where the side screens are off-centre. This replaces the custom vertical FOV. The in-game overlay offers eye distance and side angle instead of FOV, so you can fine-tune them while looking at a straight line across a seam. Your eyes should be level with the middle of the centre screen, and both side screens at the same angle.

## Display modes

The panel chooses three monitors based on the position of the game window. If several groups qualify, move the window to the centre monitor of the group you want.

| Per monitor | Game window | Test coverage |
| --- | --- | --- |
| Full HD · 1920 × 1080 | 5760 × 1080 | Simulated setup |
| QHD · 2560 × 1440 | 7680 × 1440 | Physical triple-monitor setup |
| 4K UHD · 3840 × 2160 | 11520 × 2160 | Simulated setup |

Tested with Wreckfest 2 `0.384756`, Steam Build `27407152`. This fork also accepts Steam Build `27480312`, which has not been tested in a race yet. A game update may break compatibility. Frame rates vary with hardware, track and grid size.

### Linux and Proton

A Wine virtual desktop of 5760 × 1080, 7680 × 1440 or 11520 × 2160 counts as three screens. The prefix needs .NET Framework 4.8, and the panel must run in the same prefix as the game. This setup is experimental.

## Triple-screen benchmarks

**Three MSI MAG displays, each at 2560 × 1440 and 180 Hz.** The game window spans 7680 × 1440 in both modes. With DLSS, this is the output resolution.

- **GPU** — NVIDIA GeForce RTX 5080, 16 GB. Driver 621.24.
- **CPU and RAM** — AMD Ryzen 9 9950X3D, 64 GB DDR5-6000 (2 × 32 GB).
- **Motherboard and OS** — ASUS ROG Strix X870E-H Gaming WiFi7, Windows 11 Pro.

| Mode | Scene | Duration | Displayed FPS¹ | Scene FPS² |
| --- | --- | ---: | ---: | ---: |
| DLSS and FG off | Skogland, start | 29.9 s | **65.0** | — |
| DLSS and FG off | Dalsbanen, sunset | 29.9 s | **57.9** | — |
| DLSS and FG off | Hogtown, derby | 31.9 s | **43.8** | — |
| DLSS Quality + FG 1 | Run 1 | 16 s | — | **87.6** |
| DLSS Quality + FG 1 | Run 2 | 30 s | — | **107.7** |

¹ Average displayed FPS based on PresentMon display intervals. PresentMon recorded zero dropped frames in these three captures.

² The mod counts scene frames **before frame generation**. FG 1 is the Frame Generation setting shown in the game menu. The final display rate including generated frames was not verified in these runs. A dash means the metric was unmeasured or unverified.

> [!NOTE]
> The runs used different scenes and mod builds. They cannot establish a percentage gain from DLSS or frame generation. The starts and derby used a 24-car grid and cockpit view. The two DLSS logs do not identify the track.

<details>
<summary><strong>Graphics, camera and test conditions</strong></summary>

| Setting | DLSS and FG off | DLSS Quality + FG 1 |
| --- | --- | --- |
| Renderer | v52 | v54 |
| VSync | On | Off |
| Vertical FOV | 36° | 36°³ |
| Seat height | −8 cm | −7.5 cm³ |
| Camera pitch | +6° | +4.5°³ |

³ The 30-second DLSS run includes a record of the camera settings. There is no separate settings snapshot for the 16-second run.

The game stores two graphics profiles. Triple-screen profile selection was automatic. The logs do not identify which preset the engine applied to each scene.

| Quality | Main profile | Triple-screen profile |
| --- | --- | --- |
| Textures and shadows | Medium | Medium |
| Car detail | Ultra | High |
| Vegetation and small objects | Ultra | Medium |
| Particles and smoke | High | Low |
| SSAO | Medium | Low |

The v52 captures cover short scenes. AI cars accelerated and collided while the player car remained stationary until contact. No full lap was timed.

</details>

## In-game controls

![Camera overlay with seat height, horizon tilt and vertical field of view](camera.png)

| Key | Action |
| --- | --- |
| **Insert** | Open the camera overlay on the centre display |
| **↑ / ↓** | Select height, tilt or vertical FOV. With measured screens: height, tilt, eye distance or side angle |
| **← / →** | Adjust all three views together |
| **Enter** | Save and close |
| **Esc** or the overlay shortcut again | Discard the preview |

Click the shortcut next to **Overlay** to record a different key or combination. Switching away from the game cancels unsaved adjustments.

## Automatic activation and multiplayer

**Auto-start in race** waits for telemetry indicating that your car is on track in a single-player or multiplayer race. Keep the panel open or minimised and the game in focus. Use manual activation in the lobby. Replays and spectator mode do not trigger auto-start.

The mod loads a rendering module into the game process. Only use it on servers that permit client modifications. Server compatibility is not guaranteed. To return to an unmodified client, close the panel and restart the game.

<details>
<summary><strong>Local files and telemetry</strong></summary>

The app stores its components and settings in `%LOCALAPPDATA%\WF2Triple\Universal`. It leaves the game installation directory untouched.

Auto-start adds a local UDP output at `127.0.0.1:32154` to your Wreckfest 2 profile's `savegame\telemetry\config.json`. For initial setup, launch the panel before the game. To restore the original configuration, exit the game and disable auto-start in the panel. External edits prevent automatic restoration. See `telemetry-*.bak` for the backup. Manual activation works without telemetry.

</details>

## Report a problem

[Open an issue](https://github.com/miva-spec/Wreckfest2-Triple/issues/new) with the mod and game versions, GPU, resolution per display, track, camera, DLSS and Frame Generation settings, and steps to reproduce. A screenshot spanning all three displays helps diagnose seam or smoke issues. Remove personal information first.

For performance issues, use **Measure 30 s** and **Copy report**. The panel measures scene FPS before frame generation. Include the displayed FPS separately.

## Contributing

The mod is available under the [MIT license](LICENSE). Install Visual Studio 2022 Build Tools with C++ and the Windows SDK, then run `.\native\build_pilot.cmd` from the repository root in PowerShell. The result is `release\Wreckfest2-Triple.exe`. The [Windows build workflow](.github/workflows/build.yml) runs the same script and attaches the result to each run.

[Build, tests and code layout](CONTRIBUTING.md) · [Pull requests](https://github.com/miva-spec/Wreckfest2-Triple/pulls) · [Third-party notices](THIRD-PARTY-NOTICES.txt)

---

Independent community project. The game and its assets are not included.

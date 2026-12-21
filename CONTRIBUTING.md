# Contributing

## Building on Windows

Use a Windows x64 desktop session with Visual Studio 2022 or Build Tools 2022, the Desktop development with C++ workload, an x64 MSVC toolchain, a Windows 10/11 SDK and .NET Framework 4.8 with WPF. Clone or extract the repository and run the following command at its root.

```powershell
.\native\build_pilot.cmd
```

The script discovers the compiler via `vswhere`. An x64 Native Tools Command Prompt also works. It builds the renderer, controller and desktop panel, runs native tests and WPF smoke tests, then writes `release\Wreckfest2-Triple.exe`. Tests use simulated scenes and require a desktop session. The game is optional. No game files are included.

### Code layout

| Path | Purpose |
| --- | --- |
| [native/romu_multiview.cpp](native/romu_multiview.cpp) | Projections, effects and scene rendering |
| [native/native_window_resize.inc](native/native_window_resize.inc) | Game window resizing and restoration |
| [native/monitor_span.h](native/monitor_span.h) | Monitor group selection |
| [native/romu_offsets.h](native/romu_offsets.h) | Game version compatibility checks |
| [native/pilot](native/pilot) | Panel, overlay, profiles, auto-start and interface tests |
| [native/IRacingCameraImport.cs](native/IRacingCameraImport.cs) | Camera settings import |
| [vendor/minhook](vendor/minhook) | MinHook 1.3.4 with a local change in `src/trampoline.c` |

### Proposing a change

Fork the repository, create a focused branch, run the build and open a pull request. Describe the original symptom, reproduction steps and tests. Distinguish simulated checks from in-game results. For rendering changes, try two consecutive races, check smoke and markers across seams, then disable triple mode. For performance comparisons, report display resolution, DLSS, frame generation and both scene and output FPS.

Keep game files, dumps, Steam data and local profiles out of commits. The ignored `research` folder may contain a local telemetry configuration copy.

### Dependencies

The mod uses the [MIT license](LICENSE). The vendored [MinHook 1.3.4](https://github.com/TsudaKageyu/minhook/tree/c3fcafdc10146beb5919319d0683e44e3c30d537) sources include a local change in `src/trampoline.c` for compatibility with the game's renderer. Retain the [upstream license and HDE notices](vendor/minhook/LICENSE.txt).

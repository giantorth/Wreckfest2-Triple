# Triple · WPF panel

`Pilot.cs` and `Shell.xaml` run the setup guide and the main panel. `Rig.cs` selects a monitor group. `Hud.cs` and `Hud.xaml` handle the camera overlay. `Auto.cs` and `RaceFeed.cs` manage session transitions and local telemetry.

`QA.cs` and `QAHud.cs` are compiled only into the test program. Run `native\build_pilot.cmd` from the repository root to build the complete app and exercise the panel. See [Contributing](../../CONTRIBUTING.md).

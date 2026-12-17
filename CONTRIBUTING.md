# Сборка и участие · Contributing

[English instructions](#building-on-windows)

## Сборка на Windows

1. Склонируй репозиторий или распакуй **Source code (zip)**. Библиотека MinHook уже в комплекте.
2. Установи Visual Studio 2022 или Build Tools 2022 с компонентом «Разработка классических приложений на C++», MSVC x64 и Windows 10/11 SDK. Для панели нужен .NET Framework 4.8 с WPF.
3. Открой PowerShell в корне проекта в обычном сеансе Windows с рабочим столом. Запусти команду ниже. Игра для сборки не нужна.

```powershell
.\native\build_pilot.cmd
```

Сценарий ищет MSVC через `vswhere`, собирает модуль рендера и контроллер, затем встраивает их в панель WPF. Тесты проверяют разметку экранов, смену сцены, проекции, телеметрию, клавиши и распаковку. Они моделируют гонку и не запускают игру. В конце успешной сборки появится `release\Wreckfest2-Triple.exe`. Если обнаружение MSVC не сработало, запусти сценарий из **x64 Native Tools Command Prompt for VS 2022**.

### Где что искать

| Путь | Назначение |
| --- | --- |
| [native/romu_multiview.cpp](native/romu_multiview.cpp) | Проекции, эффекты и отрисовка сцены |
| [native/native_window_resize.inc](native/native_window_resize.inc) | Размер окна игры и восстановление |
| [native/monitor_span.h](native/monitor_span.h) | Выбор группы мониторов |
| [native/romu_offsets.h](native/romu_offsets.h) | Проверки совместимости с версией игры |
| [native/pilot](native/pilot) | Панель, оверлей, профили, автозапуск и тесты интерфейса |
| [native/IRacingCameraImport.cs](native/IRacingCameraImport.cs) | Импорт параметров камеры |
| [vendor/minhook](vendor/minhook) | MinHook 1.3.4 с локальным изменением в `src/trampoline.c` |

### Как предложить исправление

Сделай форк, создай ветку для одной задачи, прогони сборку и открой Pull Request. Опиши, как повторить проблему и проверить исправление. Укажи, какие проверки прошли на стенде и какие в игре. Для изменений рендера полезно проверить вторую гонку подряд, дым и метки на стыках и отключение триплы. Для замеров укажи разрешение, DLSS, генерацию кадров и FPS сцены отдельно от FPS вывода.

Не прикладывай файлы игры, дампы, профили Steam или личные настройки. Тестовые файлы в `research` могут содержать копию локальной телеметрии. Оставляй их на своём ПК.

## Building on Windows

Use a Windows x64 desktop session with Visual Studio 2022 or Build Tools 2022, the Desktop development with C++ workload, an x64 MSVC toolchain, a Windows 10/11 SDK and .NET Framework 4.8 with WPF. Clone or extract the repository and run the following command at its root.

```powershell
.\native\build_pilot.cmd
```

The script discovers the compiler via `vswhere`. An x64 Native Tools Command Prompt also works. It builds the renderer, controller and desktop panel, runs native tests and WPF smoke tests, then writes `release\Wreckfest2-Triple.exe`. Tests use simulated scenes and require a desktop session. The game is optional. No game files are included.

For a change, fork the repository, create a focused branch, run the build and open a pull request. Describe the original symptom, reproduction steps and tests. Distinguish simulated checks from in-game results. For rendering changes, try two consecutive races, check smoke and markers across seams, then disable triple mode. For performance comparisons, report display resolution, DLSS, frame generation and both scene and output FPS.

Keep game files, dumps, Steam data and local profiles out of commits. The ignored `research` folder may contain a local telemetry configuration copy.

### Dependencies

The mod uses the [MIT license](LICENSE). The vendored [MinHook 1.3.4](https://github.com/TsudaKageyu/minhook/tree/c3fcafdc10146beb5919319d0683e44e3c30d537) sources include a local change in `src/trampoline.c` for compatibility with the game's renderer. Retain the [upstream license and HDE notices](vendor/minhook/LICENSE.txt).

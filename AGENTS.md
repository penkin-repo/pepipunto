# AGENTS.md — контекст проекта Pepipunto

Этот файл описывает проект для ИИ-агентов и разработчиков. Читай его перед изменениями.

## Что это

**Pepipunto** — аналог Punto Switcher: фоновое приложение Windows, которое перехватывает
ввод с клавиатуры, автоматически и вручную исправляет текст, набранный в неправильной
раскладке (EN ↔ RU), умеет превращать числа в текст прописью и жить в трее.

## Жёсткие ограничения

- **Только C# / .NET Framework 4.8 / WPF.** Язык — C# 7.3 (не использовать более новый синтаксис,
  проект собирается старым MSBuild из `Framework64\v4.0.30319`).
- **Никаких сторонних библиотек и NuGet-пакетов.** Разрешены только встроенные сборки
  .NET Framework: WPF, `System.Windows.Forms`, `System.Drawing`, `System.Xml`, BCL.
- Комментарии и весь пользовательский текст — на **русском** языке.

## Сборка и запуск

```bat
:: Debug
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe" Pepipunto.csproj -p:Configuration=Debug -p:Platform=AnyCPU -v:minimal

:: Release
"C:\Windows\Microsoft.NET\Framework64\v4.0.30319\MSBuild.exe" Pepipunto.csproj -p:Configuration=Release -p:Platform=AnyCPU -v:minimal
```

- Выход: `bin\<Config>\Pepipunto.exe`.
- Предупреждения `MSB3644` и `MSB3270` — **норма** (нет .NET 4.8 Developer Pack), не ошибки.
- Приложение требует прав администратора (`app.manifest` → `requireAdministrator`).
- Запуск в трей без окна: `Pepipunto.exe --minimized`.

## Структура

| Путь | Назначение |
|---|---|
| `App.xaml.cs` | Точка входа, single-instance mutex, трей, запуск/остановка ядра, выход |
| `Core/NativeMethods.cs` | Все P/Invoke: хук, `SendInput`, раскладки, Win32-буфер обмена, цикл сообщений |
| `Core/KeyboardListener.cs` | `WH_KEYBOARD_LL` на выделенном потоке, буфер слова, горячие клавиши, двойной Shift |
| `Core/LanguageAnalyzer.cs` | Эвристика EN↔RU: словари, проекции, невозможные биграммы/триграммы, орфография |
| `Core/LayoutConverter.cs` | Посимвольная конвертация QWERTY ↔ ЙЦУКЕН, определение доминирующего алфавита |
| `Core/NumberToWordsConverter.cs` | Число → прописной русский текст |
| `Core/TextReplacer.cs` | Замена текста через `SendInput`, переключение раскладки окна |
| `Core/SwitcherEngine.cs` | Координатор: подписки на события хука, решения, запуск замены на фоновом STA-потоке |
| `Models/AppSettings.cs` | Модель настроек (XML) |
| `Services/SettingsService.cs` | Загрузка/сохранение `%AppData%\Pepipunto\settings.xml` |
| `Services/AutoStartService.cs` | Автозапуск через `schtasks` (задача `PepipuntoAutoStart`, `HighestAvailable`) |
| `Services/TrayIconService.cs` | `NotifyIcon`, иконки, контекстное меню |
| `Assets/pepipunto.ico` | Единая многоразмерная иконка (exe, окно, панель задач, трей) |
| `Modules/IScreenshotModule.cs` | Точка расширения под будущий скриншотер |
| `UI/MainWindow.xaml(.cs)` | Окно настроек: Общие/мониторинг, Исключения, Скриншотер (план) |

## Ключевые инварианты (не сломать!)

1. **Хук живёт на отдельном потоке** (`KeyboardListener.HookThreadProc`). Windows ждёт возврата
   из callback хука; если блокировать этот поток, «зависает» клавиатура всей системы.
   `Start()` поднимает поток и ждёт `_hookReady`; `Stop()` шлёт `WM_QUIT` через `PostThreadMessage`.
2. **Игнорировать инъекции**: в `HookCallback` пропускать нажатия с флагами
   `LLKHF_INJECTED | LLKHF_LOWER_IL_INJECTED` — иначе собственная замена текста зациклится.
3. **Буфер обмена — только через Win32** (`NativeMethods.TryGetClipboardText/…`). Не использовать
   `System.Windows.Clipboard` в фоне: он маршалит вызовы на UI-диспетчер и вешает хук.
4. **Замена текста — на фоновом STA-потоке** (`SwitcherEngine._replacementThread`), никогда в потоке хука.
5. **Имя процесса кэшируется по PID** (`NativeMethods.GetForegroundProcessName`) — вызов идёт из потока хука.
6. Потокобезопасность буфера слова — через `_bufferLock`; `IsPaused` — `volatile`.

## Горячие клавиши

| Комбинация | Действие | Где обрабатывается |
|---|---|---|
| `Pause / Break` | Перевести выделение или последнее слово (EN↔RU) | `KeyboardListener.IsPotentialHotkey` → `SwitcherEngine.OnHotkeyPressed` |
| Двойной левый `Shift` | То же | `KeyboardListener.ProcessKeyUp` → `SwitcherEngine.OnDoubleLeftShiftPressed` |
| `Ctrl + Shift + U` | Число → прописью (RU) | `SwitcherEngine.PerformNumberToWords` |

## Порядок ручной конвертации

`PerformManualLayoutToggle` / `PerformNumberToWords` действуют так:
1. если есть **выделение** — преобразуют его (через `Ctrl+C`/`Ctrl+V` и буфер обмена);
2. иначе — **текущее набранное слово** из буфера;
3. иначе — **последнее завершённое слово** (после пробела/Enter).

## Соглашения

- Настройки сохраняются в `%AppData%\Pepipunto\settings.xml` (`SettingsService`).
- Исключения: единый список «Свои слова» (`WordExceptions`) — такие слова не переключаются и
  одновременно служат словарём для автовосстановления в другой раскладке (`мзт` → `vpn`).
  Новые слова обучаются по двойному Shift со второго раза (`SwitcherEngine.TryLearnWord`).
  Отдельно — список процессов (`ExcludedProcesses`).
- Управление автозапуском — только через `AutoStartService` (Планировщик задач), не через реестр `Run`.
- Новые функции скриншотера подключать через `Modules\IScreenshotModule.cs`, не трогая ядро хука.

## Подводные камни

- **Single instance**: mutex `Local\Pepipunto_SingleInstance_Mutex`. Запущенный экземпляр из трея
  блокирует перезапись `bin\Release\Pepipunto.exe` → ошибка `MSB3027`. Выход — закрыть программу.
- **LowLevelHooksTimeout**: любой `SendInput`/буфер обмена/долгие операции в потоке хука приводят к
  задержке ввода; поэтому всё тяжёлое вынесено на другие потоки.
- `System.Windows.Forms` и `System.Drawing` уже подключены в `Pepipunto.csproj` (для `NotifyIcon` и иконок).

## Проверка изменений

Быстрый смоук-тест логики без UI: загрузить собранную сборку в PowerShell и проверить
`NumberToWordsConverter.TryConvert`, `LayoutConverter.ToggleLayout`, `LanguageAnalyzer.Analyze`
и хелперы буфера обмена (`NativeMethods` — internal, доступ через рефлексию).

# D5 Render MCP for Codex on Windows

Local MCP server for D5 Render on Windows. Use it to switch scenes, change sunlight intensity, select a visible named model or plant, and resize the selected object. Version 0.3.0 was verified on D5 Render 2.11.1.0620.

[Download the ZIP from GitHub Releases](https://github.com/myaso-s-krovju/d5-render-mcp/releases)

Codex запускает сервер через `stdio`. Сервер читает интерфейс через Windows UI Automation и проверяет результаты в самом D5 после переключения или редактирования.

## Установка

1. Понадобятся [D5 Render](https://www.d5render.com/download), [Python 3.11 с Python Launcher](https://www.python.org/downloads/windows/) и [.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) для Windows.
2. Открой PowerShell в папке `d5-render-mcp` и запусти `.\setup.ps1`. Скрипт создаёт локальное окружение Python, собирает мост UI Automation и создаёт конфигурацию Codex в этой папке.
3. Открой эту папку как доверенный проект в Codex. Проектные настройки загружаются при старте нового чата в этой папке. [Документация Codex о проектных настройках](https://developers.openai.com/codex/config-basic)
4. Открой D5 Render в том же сеансе Windows. Для начала попроси Codex вызвать `d5_status` и показать обнаруженное окно D5.

Для подключения в другом проекте можно добавить сервер через `codex mcp add d5_render -- <путь до .venv\Scripts\python.exe> <путь до server.py>`. Такая команда меняет пользовательские настройки Codex. [Документация Codex о MCP](https://developers.openai.com/codex/mcp)

## Команды

| Команда | Действие |
| --- | --- |
| `d5_status` | Находит окна D5 Render и показывает заголовок, PID, версию D5 и состояние переднего плана. |
| `d5_inspect` | Читает дерево элементов окна. Подходит для диагностики конкретной сборки D5. |
| `d5_list_scenes` | Читает список **Scene List**, заголовок проекта и название активной сцены. |
| `d5_select_scene` | По подтверждению пользователя переключает сцену с точным именем. Принимает PID, заголовок окна и `project_title` из `d5_list_scenes`. |
| `d5_get_sunlight_intensity`, `d5_set_sunlight_intensity` | Читают и меняют `Sunlight Intensity` в видимых настройках **Environment → Sky Light**. Для Geo Sky раскрой расширенные настройки через `⋮` рядом с **North Offset**. |
| `d5_select_scene_object` | Выбирает единственную видимую модель или растение с точным именем в списке **Object** и проверяет выбор в **Inspector**. |
| `d5_get_selected_object_size`, `d5_set_selected_object_size` | Читают размеры выбранного объекта и меняют указанную ось в единицах **Inspector**. При включённой пропорциональной связи D5 может изменить и остальные размеры. Сервер возвращает фактические X, Y, Z. |

Для команд изменения оставь D5 на переднем плане и выведи нужный элемент в видимую часть окна. Перед изменением инструмент сверяет заголовок проекта и, где применимо, сцену и имя объекта. Работа с озеленением охватывает выбор и изменение размеров объектов, уже размещённых в сцене. [Как Windows получает доступ к элементам интерфейса](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-providersoverview)

## Проверки

- **D5 Render 2.11.1.0620, MCP 0.3.0.** В несохранённом тестовом проекте прочитали список, переключили `Scene 2 → Scene 1 → Scene 2`, изменили яркость солнца и размеры растения. Перед ошибочным запросом на изменение размера другого объекта сервер проверил имя и отклонил запрос. Результаты подтверждены повторным чтением D5.
- **D5 Render 3.2.0.0764, MCP 0.2.0.** В несохранённом тестовом проекте прочитали список и подтвердили переключение `Scene 2 → Scene 1`.

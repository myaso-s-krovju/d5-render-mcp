# D5 Render MCP for Codex on Windows

A local Model Context Protocol server for D5 Render. It lists camera scenes and switches the active viewport scene through Windows UI Automation. Tested with D5 Render 3.2.0.0764.

[Download the verified ZIP from Releases](https://github.com/myaso-s-krovju/d5-render-mcp/releases)

Локальный MCP-сервер для полной версии D5 Render на Windows. Codex запускает сервер через `stdio`. Сервер читает интерфейс через Windows UI Automation. При переключении сцены он нажимает её миниатюру в открытом окне D5 и проверяет название активной сцены над 3D-видом.

## Установка

1. Понадобятся [D5 Render](https://www.d5render.com/download), [Python 3.11 с Python Launcher](https://www.python.org/downloads/windows/) и [.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) для Windows.
2. Открой PowerShell в папке `d5-render-mcp` и запусти `.\setup.ps1`. Скрипт создаёт локальное окружение Python, собирает мост UI Automation и создаёт конфигурацию Codex в этой папке.
3. Открой эту папку как доверенный проект в Codex. Проектные настройки загружаются при старте нового чата в этой папке. [Документация Codex о проектных настройках](https://developers.openai.com/codex/config-basic)
4. Открой D5 Render в том же сеансе Windows. Для начала попроси Codex вызвать `d5_status` и показать обнаруженное окно D5.

Для подключения в другом проекте можно добавить сервер через `codex mcp add d5_render -- <путь до .venv\Scripts\python.exe> <путь до server.py>`. Такая команда меняет пользовательские настройки Codex. [Документация Codex о MCP](https://developers.openai.com/codex/mcp)

## Команды

| Команда | Действие |
| --- | --- |
| `d5_status` | Находит открытые окна D5 Render, показывает их заголовки и PID, отмечает активное окно. |
| `d5_inspect` | Читает дерево элементов окна. Подходит для диагностики конкретной сборки D5. |
| `d5_list_scenes` | Читает список **Scene List**, заголовок проекта и название активной сцены. |
| `d5_select_scene` | По подтверждению пользователя переключает сцену с точным именем. Принимает PID, заголовок окна и `project_title` из `d5_list_scenes`. |

Для переключения оставь D5 Render на переднем плане и выведи нужную миниатюру в видимую часть списка. Во время команды указатель переместится на миниатюру. Список включает строки, которые D5 отдаёт Windows UI Automation. При необходимости раскрой группу или прокрути список в D5 и запроси его ещё раз. [Как Windows получает доступ к элементам интерфейса](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-providersoverview)

## Проверка на D5 Render 3.2.0.0764

В новом проекте `Untitled - Unsaved` сервер прочитал `Scene 1` и `Scene 2`. Через `d5_select_scene` активная сцена сменилась с `Scene 2` на `Scene 1`. Повторный запрос списка и название над 3D-видом подтвердили переключение. Проект оставлен открытым без сохранения.

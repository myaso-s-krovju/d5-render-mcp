# D5 Render MCP for Codex on Windows

Local MCP server for D5 Render on Windows. Use it to switch scenes, change sunlight intensity, select a visible named model or plant, and resize the selected object. Version 0.3.0 was verified on D5 Render 2.11.1.0620.

Сборка 0.6.0-preview добавляет настройку текстур в Material Inspector и завершает режим размещения после одиночной посадки. Поиск ассетов, снимок вида, трансформации и инструменты Effect также доступны. Используй английские подписи D5.

Codex запускает сервер через `stdio`. Сервер читает интерфейс через Windows UI Automation и проверяет результаты в самом D5 после переключения или редактирования.

## Установка

1. Понадобятся [D5 Render](https://www.d5render.com/download), [Python 3.11 с Python Launcher](https://www.python.org/downloads/windows/) и [.NET 8 SDK](https://dotnet.microsoft.com/en-us/download/dotnet/8.0) для Windows.
2. Открой PowerShell в папке `d5-render-mcp` и запусти `.\setup.ps1`. Скрипт создаёт локальное окружение Python, собирает мост UI Automation и создаёт конфигурацию Codex в этой папке.
3. Открой эту папку как доверенный проект в Codex. Проектные настройки загружаются при старте нового чата в этой папке. [Документация Codex о проектных настройках](https://developers.openai.com/codex/config-basic)
4. Открой D5 Render в том же сеансе Windows. Для начала попроси Codex вызвать `d5_status` и показать обнаруженное окно D5.

Для подключения в другом проекте можно добавить сервер через `codex mcp add d5_render -- <путь до .venv\Scripts\python.exe> <путь до server.py>`. Такая команда меняет пользовательские настройки Codex. [Документация Codex о MCP](https://developers.openai.com/codex/mcp)

### Сборка без запуска setup.ps1

Распакуй архив в новую папку. Выполни команды в PowerShell из этой папки.

```powershell
py -3.11 -m venv .venv
.\.venv\Scripts\python.exe -m pip install -r requirements.txt
dotnet build .\uia\D5Uia.csproj -c Release
```

Попроси Codex создать `.codex/config.toml` в этой папке с таким содержимым, подставив её абсолютный путь с прямыми слешами. Открой папку как доверенный проект Codex и начни в ней новый чат.

```toml
[mcp_servers.d5_render_effect]
command = "C:/path/to/d5-render-mcp-effect/.venv/Scripts/python.exe"
args = ["C:/path/to/d5-render-mcp-effect/server.py"]
startup_timeout_sec = 20
tool_timeout_sec = 25
default_tools_approval_mode = "writes"
```

## Команды

| Команда | Действие |
| --- | --- |
| `d5_status` | Находит окна D5 Render и показывает заголовок, PID, версию D5 и состояние переднего плана. |
| `d5_inspect` | Читает дерево элементов окна. Подходит для диагностики конкретной сборки D5. |
| `d5_list_scenes` | Читает список **Scene List**, заголовок проекта и название активной сцены. |
| `d5_select_scene` | По подтверждению пользователя переключает сцену с точным именем. Принимает PID, заголовок окна и `project_title` из `d5_list_scenes`. |
| `d5_get_sunlight_intensity`, `d5_set_sunlight_intensity` | Читают и меняют `Sunlight Intensity` в видимых настройках **Environment → Sky Light**. Для Geo Sky раскрой расширенные настройки через `⋮` рядом с **North Offset**. |
| `d5_get_effect_value`, `d5_set_effect_value` | Читают и меняют одно видимое поле **Effect → Post-processing**. Поддерживают `exposure` в ручном режиме, `exposure_compensation` при активном Auto Exposure и `highlight` для светлых участков тоновой кривой. Значение проверяется повторным чтением из D5. |
| `d5_set_auto_exposure` | Переключает Auto Exposure и проверяет режим по подписи поля экспозиции. Готовность кнопки проверяется по её положению рядом с полем. |
| `d5_select_scene_object` | Выбирает единственную видимую модель или растение с точным именем в списке **Object** и проверяет выбор в **Inspector**. |
| `d5_get_selected_object_location`, `d5_move_selected_object` | Читают Location и задают одну абсолютную координату X, Y или Z в единицах Inspector. После ввода сверяются три оси. |
| `d5_get_selected_object_rotation`, `d5_rotate_selected_object` | Читают Rotation и задают абсолютный поворот по одной оси. После ввода сверяются три оси. |
| `d5_search_assets`, `d5_get_asset_results`, `d5_asset_library_preview` | Поиск в разделе **Model** и чтение видимых карточек. Снимок библиотеки позволяет увидеть отметки PRO и состояние загрузки. |
| `d5_close_assets` | Закрывает плавающее окно Assets в проверенном проекте. |
| `d5_pick_material`, `d5_get_material_uv`, `d5_set_material_uv` | Выбирают материал видимой поверхности, читают и меняют глобальный UV в Material Inspector. Поддерживают Stretch U/V, Offset U/V и Rotate. |
| `d5_viewport_preview` | Возвращает изображение видимой области рендера в MCP и доли области относительно полного вида. |
| `d5_get_placement_status`, `d5_arm_asset`, `d5_place_armed_model` | Читают исходное состояние, подготавливают карточку модели и выполняют одиночный клик по открытой части вида. После клика проверяется изменение количества видимых строк с этим именем. |
| `d5_get_selected_object_size`, `d5_set_selected_object_size` | Читают размеры выбранного объекта и меняют указанную ось в единицах **Inspector**. При включённой пропорциональной связи D5 может изменить и остальные размеры. Сервер возвращает фактические X, Y, Z. |

Для команд изменения оставь D5 на переднем плане и выведи нужный элемент в видимую часть окна. Перед изменением инструмент сверяет заголовок проекта и, где применимо, сцену и имя объекта. Работа с озеленением охватывает выбор и изменение размеров объектов, уже размещённых в сцене. [Как Windows получает доступ к элементам интерфейса](https://learn.microsoft.com/en-us/windows/win32/winauto/uiauto-providersoverview)

Для изменения Effect передай PID, заголовок окна, название проекта и `active_scene` из `d5_list_scenes`. Передавай `null` для `expected_scene_name`, только если список пуст. Открой **Effect → Post-processing**, оставь нужное поле в кадре и согласуй новое значение или режим с пользователем. Мост пробует активировать окно редактора D5, затем проверяет его перед вводом.

## Одиночная посадка в текущем виде

1. Начни в пустом тестовом проекте либо локальной копии. Прочитай `d5_list_scenes` и `d5_viewport_preview`. Согласуй с пользователем точку на поверхности и действия с экраном.
2. Поиск выполняет `d5_search_assets`. Вызови `d5_get_asset_results`, когда появятся результаты. Проверь доступность карточки на снимке `d5_asset_library_preview` или по установленному фильтру **Free**. Если карточка ещё загружается, дождись окончания загрузки в D5.
3. Переведи выбранную точку на снимке в доли полного вида. Для каждой оси умножь долю точки на ширину или высоту `preview_region_in_viewport` и прибавь смещение той же оси. Передай имя карточки, `viewport_id` и полученные `x` и `y` в `d5_arm_asset`. Если инструмент не подтвердил одиночное размещение, проверь выбранный режим в D5. Сохрани текущий ракурс до проверки результата.
4. Вызови `d5_place_armed_model` с теми же данными, `arm_token` и `expected_visible_count` из ответа подготовки. Если клик был отправлен и результат не подтвердился, проверь **Object** и кадр перед новой попыткой. Свёрнутые группы и виртуализированный список могут ограничить проверку количества объектов.
5. Проверь `location` в результате посадки. Если D5 не выбрал новый объект, выбери его в **Object** и прочитай `d5_get_selected_object_location`. Сделай `d5_viewport_preview`. Сохранение зависит от отдельного разрешения пользователя.

## Настройка текстуры

1. Выбери материал штатной пипеткой D5 либо вызови `d5_pick_material` с точкой на поверхности и `viewport_id` из `d5_viewport_preview`.
2. Открой глобальный раздел **UV** в **Material Inspector** и прочитай `d5_get_material_uv`. Если название материала и поля UV не помещаются одновременно, сверни раздел **Map**.
3. Вызови `d5_set_material_uv` с проверенным названием материала. Для осей используй `stretch_u`, `stretch_v`, `offset_u` или `offset_v`, для поворота — `rotate` в градусах. При связанном Stretch D5 может изменить обе оси. Инструмент вернёт все фактические значения.

У некоторых карт есть собственные UV, независимые от глобальных. [Документация D5 о глобальных и отдельных UV](https://docs.d5render.com/user-guide/material/how-do-i-adjust-the-material-uv-and-why-does-adjusting-the-uv-have-no-effect)

## Проверки

- **D5 Render 3.2.0.0764, MCP 0.6.0-preview.** Проверили и восстановили Location X и Rotation Z тестового Buxus. У материала тестового Cube проверили числовой ввод и восстановление Stretch U/V и Rotate. Offset U/V прочитали из Inspector. Повторная посадка завершается после одного экземпляра.
- **D5 Render 3.2.0.0764, MCP 0.5.0-preview.** В пустом несохранённом проекте нашли бесплатную модель Buxus megistophylla single series, проверили движение предпросмотра, поставили один экземпляр и получили кадр через MCP. Число видимых строк с этим именем изменилось с 0 до 1. В Inspector подтвердили Location, Rotation и Size. Проверка новых инструментов на 2.11 ещё предстоит.
- **D5 Render 3.2.0.0764, MCP 0.4.0-preview.** В пустом несохранённом проекте переключили Auto Exposure в оба режима, изменили и повторно прочитали Exposure, Exposure Compensation и Highlight. Вернули начальные значения. Попытка изменить поле с неверным названием проекта была отклонена.
- **D5 Render 2.11.1.0620, MCP 0.3.0.** В несохранённом тестовом проекте прочитали список, переключили `Scene 2 → Scene 1 → Scene 2`, изменили яркость солнца и размеры растения. Перед ошибочным запросом на изменение размера другого объекта сервер проверил имя и отклонил запрос. Результаты подтверждены повторным чтением D5.
- **D5 Render 3.2.0.0764, MCP 0.2.0.** В несохранённом тестовом проекте прочитали список и подтвердили переключение `Scene 2 → Scene 1`.

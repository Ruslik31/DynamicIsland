# Discord Island 1.8.1

[Русский](#русский) · [English](#english) · [Сравнить с 1.8.0](https://github.com/Ruslik31/DynamicIsland/compare/v1.8.0...v1.8.1)

## Русский

- Плеер раскрывается с первого клика в режимах «Мини» и «Сбоку».
- Уведомления больше не прерывают будильник.
- Управление звонком привязано к показанному аккаунту и каналу.
- Частоту проверки обновлений можно выбрать в настройках.
- Прогресс трека работает и при выключенной анимации.
- Для онлайн-поиска текста песен требуется явное согласие.

### После обновления

Если нужен поиск текста, откройте «Текст песен» и включите «Искать текст онлайн». Ваш выбор источников сохранён. Если вы управляете звонками через BetterDiscord, обновите DiscordIslandBridge до **1.2.0** через меню Discord в острове. Для голосовых звонков через обычный Discord плагин не требуется.

### Другие исправления

- Остров восстанавливает список участников после переподключения. Команды, отправленные после смены канала или аккаунта, отклоняются. Плагин скрывает сообщения, если не может проверить блокировки и отключённые уведомления.
- При автоскрытии и переходе в полноэкранный режим музыкальный островок скрывается вместе с основным. Исправлены возврат из плеера в звонок, вытягивание ручки и прокрутка меню на небольших экранах.
- Во время перетаскивания громкости ползунок микшера сохраняет выбранную позицию. При недоступной громкости приложения колесо больше не меняет общую громкость Windows.
- Компактное окно занимает меньше места. Ещё пять страниц создаются при первом открытии. На паузе плеер прекращает лишнюю отрисовку, а скрытые строки текста освобождают данные анимации.
- Полка сохраняет ссылки на временно недоступные файлы. Windows DPAPI защищает сохранённый токен RPC.
- По умолчанию первая проверка обновлений происходит через пять секунд, затем каждые два часа. Можно выбрать другой интервал или ручную проверку. При последующих обновлениях приложение проверит SHA-256 файла и восстановит предыдущую версию при сбое запуска.

[Какие изменения Dynamic Island v1.31.1 вошли в форк](https://github.com/Ruslik31/DynamicIsland/blob/v1.8.1/docs/upstream-sync.md)

## English

The Mini and Side players now open on the first click. Notifications no longer interrupt alarms, and playback progress keeps moving when animation is disabled.

**After upgrading**, enable online lyrics in the lyrics settings if you want to use them. Your source choices are preserved. For BetterDiscord call controls, update DiscordIslandBridge to **1.2.0** from the island's Discord menu. Native Discord voice support works without the plugin.

- Call controls follow the displayed account and channel. Reconnecting restores the participant list. The bridge withholds messages when it cannot check blocks or mute settings.
- Both islands hide together in full screen and auto-hide mode. Fixed the return to a call, long pulls on the edge handle and scrolling on short displays.
- Mixer sliders stay under the pointer during a drag. When per-app volume is unavailable, the wheel leaves Windows master volume unchanged.
- Reduced compact window height, deferred five more pages and cut unnecessary rendering for paused tracks and offscreen lyrics.
- The shelf keeps temporarily unavailable files. Windows DPAPI protects the cached RPC token.
- Update checks start after five seconds and repeat every two hours by default. Choose a different interval or manual checks in Settings. Future updates verify the executable's SHA-256 digest and restore the previous version if startup fails.

**Windows x64** · [DiscordIsland.exe](https://github.com/Ruslik31/DynamicIsland/releases/download/v1.8.1/DiscordIsland.exe) · [DiscordIslandBridge.plugin.js](https://github.com/Ruslik31/DynamicIsland/releases/download/v1.8.1/DiscordIslandBridge.plugin.js)

---

# Discord Island 1.8.0

[English](#english-1) · [Русский](#русский-1) · [Compare with 1.7.6](https://github.com/Ruslik31/DynamicIsland/compare/v1.7.6...v1.8.0)

## English

The first stable release after the 1.7.6 refactor. It brings upstream Dynamic Island improvements to the Discord fork without replacing its call controls, compact music companion, or existing appearance choices.

### Cat Bass and ears

- Added Cat Bass to the quiet island and compact music, with a separate option for Discord calls. The compact settings previews show the corresponding decoration before you close settings.
- Bass in the quiet island follows the original behavior: the clock appears on hover, and the cat looks around, blinks, greets, twitches, yawns, falls asleep, and dreams.
- Ported upstream audio response for the eyes and movement. Bass reacts to the spectrum of the track rather than only to obvious bass hits. Music animation uses real elapsed time.
- The music island and the Discord call island can each show Cat Bass, small ears, large ears, both the cat and ears, or neither. Rim ears and cat ears do not draw twice when combined.
- The separate music island beside or below a Discord call reacts to the pointer too, without using the Discord cat's animation or tint.
- Music decorations follow the current track accent. The call cat and ears follow a gradient from your avatar, with blue used if the avatar is too dark.
- The expanded call shows a larger Bass face. Ears in Discord use the smaller dimensions appropriate to the call pill; the music island retains its own sizes.
- Fixed disappearing ears when closing a narrow Discord call. The compact body can briefly undershoot its resting width; this no longer hides the ears.
- Discord rim ears use a click-through layer. Music uses tight contours around each ear, so the transparent space between and around them does not swallow adjacent clicks.

### Music, karaoke, and lyrics

- Added an optional full-size karaoke view with synchronized lyrics and click-to-seek when enabled. The border follows the track accent and respects the colored rim setting.
- Added a lightweight lyrics overlay near the pointer, in line and column layouts. It sleeps when hidden and leaves clicks to the window underneath.
- In compact synchronized lyrics, long wordless gaps show the title until the next cue. Short gaps stay empty. Pausing playback is separate: the compact island keeps the title and calm cat presentation; resuming brings back the active layout.
- Restored the original track-change card: 340 × 68 at 100%, 44-DIP cover, separate title and artist, original transitions, and about 3.2 seconds on screen. An artist-only metadata update does not restart it.
- Restored the equalizer in the small music island with ears only. Kept the compact Wave toggle and the existing expanded-player background choices.
- Retained separate progress styles in the compact island, including the ring and wash.

### Discord and the music companion

- Kept the dedicated Discord call view and its call controls; the normal Windows mixer is a separate page.
- Fixed reopening the music companion immediately after closing it, without moving the mouse. The click goes to music, not to the main Discord island, even during the return animation.
- Fixed the fading companion intercepting clicks on the expanded player. Mini, side, and lower layouts keep their own placement and input.
- The companion always supports horizontal track swipes. The standalone music island has a separate opt-in switch. The main Discord island still moves horizontally during a call, even when track swipes are enabled. Choose whether a left swipe means Previous or Next; the right swipe does the opposite.
- Horizontal swipes stay on their axis. Only a deliberate vertical gesture changes the companion position, and dragging is bounded to the display.
- Discord microphone and connection-mode controls retain accessible descriptions without adding floating tooltips.

### Windows, activities, and appearance

- Added a Windows mixer with system output and per-app audio sessions, app icons, and live updates. Discord participant volume remains separate.
- Added explicit monitor selection, following the active window's monitor, edge hiding, and Normal / Game / Economy modes. Reduced motion and optional effects respect the selected mode.
- Added opt-in activity monitoring for downloads and supported progress windows, including archive operations. The island can show compact progress or a list of active tasks. It looks at partial-file metadata and visible window status, not file contents.
- Restored upstream weather appearance: original condition glyph colors, hourly rows, and panel tint, without the fork's extra forecast graph. Location selection is unchanged.
- Updated the timer preset controls and vector menu animations. The existing hover and seek effects remain available.

### Performance and verification

- Optional settings, activity, weather, shelf, and karaoke views are created when needed instead of being built up front.
- Bounded the lyrics cache by entry count and retained text; unloaded hidden lyric rows and stopped seek rendering when paused and idle. An actual position change still refreshes the paused player.
- Unloaded hidden animation frames, reduced retained drawing surfaces, restored slower updates when idle and faster updates for lyrics, and brought back Windows audio endpoint change notifications.
- Added regression checks for the narrow-call ear flicker, quick companion reopen, swipe direction and bounds, narrow and negative-coordinate monitors, karaoke, mixer, activities, weather and Bass, and track-change/lyric-gap behavior.

### Download and update

- **DiscordIsland.exe** is the self-contained Windows x64 app. Close the previous instance before replacing it or launching this build. No separate .NET runtime is required.
- **DiscordIslandBridge.plugin.js** is optional for BetterDiscord/Vesktop. Native Discord RPC still works without it. Existing settings are kept.
- The fork remains based on [mihailkotovski/DynamicIsland](https://github.com/mihailkotovski/DynamicIsland). Upstream features were adapted to the Discord Island layout.

## Русский

Первый стабильный выпуск после переработки 1.7.6. Перенесли новые возможности из оригинального Dynamic Island, сохранив управление звонками, отдельный музыкальный остров и настройки внешнего вида форка.

### Кот Бас и ушки

- Кот Бас появился в спокойном режиме и на музыкальном острове. Для звонков Discord есть отдельная настройка. В настройках музыки и Discord видно превью.
- В спокойном режиме Бас ведёт себя как в оригинале: показывает часы при наведении, оглядывается, моргает, здоровается, шевелит ушами, зевает, засыпает и видит сны.
- Перенесли оригинальную реакцию глаз и движения на звук. Бас реагирует на спектр песни, а не только на громкие басы. Скорость анимации привязана к реальному времени.
- Для музыки и Discord отдельно выбирается, включать ли кота и какие ушки показывать: маленькие, большие или никакие. Можно оставить только кота, только ушки или совместить их. В совместном режиме уши не дублируются.
- Музыка рядом со звонком или под ним реагирует на мышку независимо от Баса в звонке. Музыкальный Бас окрашивается по треку; в Discord цвет берётся из градиента аватарки, а для слишком тёмной аватарки используется голубой.
- В раскрытом звонке Бас крупнее. Ушки на ободке Discord подогнаны под размер острова; у музыкального острова свои размеры.
- Исправили мигание ушек при закрытии узкого острова Discord: когда пружина анимации на миг сжимает корпус чуть сильнее нужного, ушки больше не выключаются.
- Ушки Discord не перехватывают клики. В музыке область попадания повторяет контуры ушек, а не закрывает невидимым прямоугольником соседние элементы.

### Музыка, караоке и текст песни

- Добавили отдельное караоке с синхронным текстом и перемоткой по строке, когда она включена. Цветной ободок берёт оттенок трека и подчиняется общей настройке ободка.
- Текст у курсора можно показывать строкой или колонкой. Он не забирает клики и перестаёт отрисовываться, когда скрыт.
- В длинных паузах между строками название остаётся до следующей строки, как в оригинале. Короткие паузы остаются пустыми. При настоящей паузе воспроизведения видны название и спокойный Бас, а после возобновления возвращается активный вид.
- Вернули карточку смены трека из оригинала: 340 × 68 при масштабе 100%, обложка 44, отдельно название и исполнитель, исходная анимация и примерно 3,2 секунды показа. Если поменялась только подпись исполнителя, карточка не запускается заново.
- В маленьком музыкальном острове с одними ушками снова есть эквалайзер. «Волна» в малом острове осталась прежней, фоны раскрытого плеера сохранены.
- Сохранены варианты отображения прогресса в компактном острове, в том числе кольцо и заливка.

### Discord и дополнительный музыкальный остров

- Управление звонком и громкостью участников осталось на своём месте. Системный микшер Windows вынесен отдельно.
- Исправили быстрый повторный клик по музыке после закрытия карточки. Не нужно уводить курсор: даже пока идёт анимация, открывается музыка, а не главный остров Discord.
- Закрывающийся островок больше не перехватывает нажатия у раскрытого плеера. Режимы «Мини», «Сбоку» и «Снизу» сохранили свои позиции и управление.
- Дополнительная музыка всегда переключает треки свайпом. Для самостоятельного музыкального острова это отдельная настройка. Главный остров Discord по-прежнему перетаскивается влево и вправо даже при включённом свайпе. Можно выбрать, переключает ли свайп влево на предыдущий или следующий трек.
- При горизонтальном жесте островок не тянется вниз и не улетает за экран. Положение меняется только при намеренном вертикальном жесте.
- Для кнопки микрофона и переключателя способа подключения оставили доступные описания вместо всплывающих подсказок.

### Windows, фоновые операции и внешний вид

- Добавили системный микшер Windows с общей громкостью, отдельными приложениями и их значками, без смешивания с настройками участников звонка.
- Добавили выбор монитора, следование за активным окном, скрытие у края и режимы «Обычный», «Игра» и «Экономия». Тяжёлые эффекты и анимации учитывают выбранный режим.
- По желанию можно включить отслеживание скачиваний и поддерживаемых окон с прогрессом, включая операции архиваторов. Остров показывает текущий прогресс и список задач. Файлы не читаются: используются метаданные недокачанных файлов и состояние видимых окон.
- Вернули погоде оформление оригинала: цвета значков, почасовой ряд и фон без дополнительного графика. Выбор местоположения не менялся.
- Перенесли управление пресетами таймера и векторные анимации меню. Эффекты наведения и перемотки оставили.

### Быстродействие и проверки

- Страницы настроек, погоды, полки, фоновых операций и караоке создаются по мере необходимости.
- Ограничили кэш текста песен по числу записей и объёму. Скрытые строки выгружаются, а неподвижный плеер на паузе не продолжает отрисовывать перемотку. При изменении позиции отображение обновляется.
- Выгружаются скрытые кадры анимации, уменьшено число удерживаемых поверхностей, восстановлены редкие обновления в простое и более частые для текста песен. Смена аудиоустройств снова отслеживается через уведомления Windows.
- В регрессионные проверки добавлены узкий звонок и мигание ушек, быстрый повторный клик по музыке, жесты и границы экранов, караоке, микшер, фоновые операции, погода, Бас, паузы в тексте и карточка смены трека.

### Как обновиться

- **DiscordIsland.exe** — готовый автономный файл для Windows x64. Закрой старый остров, прежде чем запускать новую версию или заменять старый файл. Отдельно ставить .NET не нужно.
- **DiscordIslandBridge.plugin.js** нужен только при использовании моста для BetterDiscord/Vesktop. Обычный Discord RPC работает без плагина. Настройки сохраняются.
- Discord Island основан на [mihailkotovski/DynamicIsland](https://github.com/mihailkotovski/DynamicIsland). Возможности оригинала адаптированы под интерфейс форка.


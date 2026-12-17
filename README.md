<p align="center">
  <img src="docs/mushotbar.png" width="100%" alt="MusHotbar на панели задач. Четыре трека и четыре палитры обложек">
</p>

<p align="center">
  <strong>Музыка на панели задач Windows 11</strong><br>
  Обложка задаёт цвета. Звук оживляет волну. Один щелчок открывает управление.
</p>

<p align="center">
  <a href="https://github.com/Lorenzo3177/MusHotbar/releases/latest/download/MusHotbar.exe"><strong>Скачать MusHotbar.exe · Windows x64</strong></a>
  &nbsp; · &nbsp;
  <a href="https://github.com/Lorenzo3177/MusHotbar/releases">Все версии</a>
  &nbsp; · &nbsp;
  <a href="#spotify">Подключить Spotify</a>
</p>

## Первый запуск

1. Сохраните **MusHotbar.exe** в постоянную папку и запустите его. Устанавливать .NET отдельно не нужно.
2. Включите музыку в приложении, которое передаёт Windows сведения о треке. MusHotbar найдёт активный плеер и подберёт палитру по обложке.
3. Нажмите на плашку, чтобы переключить трек, поставить музыку на паузу или перетащить бегунок по волне.

Виджет занимает свободное место слева на панели задач. Когда места мало, он располагается над ней. Для обычного управления музыкой подключать Spotify не требуется.

## Управление

| Действие | Результат |
| --- | --- |
| Щелчок по обложке или названию | Раскрыть или свернуть плеер |
| Двойной щелчок по виджету | Остановить виджет, оставив музыку играть |
| Двойной щелчок по значку в трее | Вернуть остановленный виджет или открыть настройки работающего |
| Правая кнопка мыши по плашке | Открыть настройки |
| <kbd>Ctrl</kbd> + <kbd>&#92;</kbd> | Открыть мини-плеер Spotify или закрыть его активное окно |
| <kbd>Ctrl</kbd> + <kbd>F</kbd> | Перейти к поиску в мини-плеере |
| <kbd>Esc</kbd> | Закрыть окно или свернуть плеер |

В настройках можно выбрать монитор, отступ и скругление углов, включить автозапуск, выключить визуализатор или скрывать виджет без музыки. Перед игрой можно полностью остановить виджет. В этом режиме отключаются анализ звука, таймеры, отслеживание медиасессий и горячая клавиша. В трее остаётся значок для возврата.

<p align="center">
  <img src="docs/settings.png" width="39%" alt="Настройки MusHotbar в бирюзовой палитре">
  &nbsp;&nbsp;
  <img src="docs/spotify.png" width="54%" alt="Мини-плеер Spotify с поиском и примером медиатеки в палитре Navigating">
</p>

## Spotify

Введите запрос и нажмите **Enter**. Под строкой поиска появятся вкладки **Треки**, **Исполнители** и **Альбомы**. Нажмите на имя исполнителя, чтобы открыть его треки, альбомы и синглы. Кнопка **Слушать** запускает музыку артиста на [активном устройстве Spotify Connect](https://developer.spotify.com/personal/documentation/web-api/reference/start-a-users-playback).

Внизу окна можно поставить трек на паузу, перейти к следующему или предыдущему, перетащить бегунок по волне и добавить песню в «Любимые». Если выбрать трек в поиске, на странице исполнителя или в «Любимых», в очередь попадут композиции с текущей страницы начиная с выбранной. При запуске из альбома или плейлиста Spotify продолжит играть эту подборку.

**Первый вход** занимает несколько шагов. Для [личного приложения](https://developer.spotify.com/personal/documentation/web-api/concepts/access-tiers) нужен Spotify Premium.

1. Создайте приложение для Web API в [Spotify Developer Dashboard](https://developer.spotify.com/dashboard).
2. В **Redirect URIs** добавьте `http://127.0.0.1:8888/callback` без завершающего слеша и сохраните настройки.
3. Откройте «Spotify · Мини-плеер» в настройках MusHotbar. Вставьте **Client ID**, нажмите «Войти через Spotify» и подтвердите доступ в браузере. Client Secret не нужен.
4. Включите любой трек в Spotify на нужном устройстве.

В раскрытом виджете настольного Spotify появится **♡**. Щелчок добавит текущую композицию в «Любимые». Если сердце уже заполнено, повторный щелчок оставит трек в библиотеке.

Кнопка **AI DJ** в мини-плеере запрашивает запуск подборки. Если прямой запуск недоступен, попробуйте открыть DJ в самом Spotify. При распознанном контексте DJ кнопка на виджете откроет его в клиенте. [Доступность DJ](https://support.spotify.com/us/article/dj/) зависит от аккаунта и региона.

<details>
<summary><strong>Как хранятся данные</strong></summary>

Визуализатор обрабатывает общий звук устройства вывода в памяти. В волну могут попадать уведомления и звуки других приложений. Аудиозаписи на диск не сохраняются.

Настройки и технический журнал находятся в `%LOCALAPPDATA%\MusHotbar`. При подключении Spotify программа использует [OAuth с PKCE](https://developer.spotify.com/personal/documentation/web-api/concepts/authorization-code-pkce-flow). На время входа открывается локальный порт 8888. Windows DPAPI защищает Client ID и токен обновления в файле `spotify.bin` для текущего пользователя. Кнопка «Отключить» удаляет локальное подключение. Разрешение можно [отозвать в Spotify](https://www.spotify.com/account/apps/).

</details>

<details>
<summary><strong>Если чего-то не видно</strong></summary>

- Проверьте значок в трее и настройку «Скрывать без музыки». При полноэкранном воспроизведении виджет может скрываться автоматически.
- Доступность обложки, длительности и перемотки зависит от медиасессии Windows. При нескольких плеерах активный источник выбирает система.
- В мини-плеере сердце сохраняет показанный трек Spotify Connect. В виджете перед сохранением MusHotbar сверяет название и исполнителя из настольного Spotify с активным треком аккаунта.
- [Некоторые плейлисты Spotify](https://developer.spotify.com/personal/documentation/web-api/reference/get-playlists-items) не отдают список треков через API.
- Если сочетание клавиш занято, откройте мини-плеер из настроек.

</details>

<details>
<summary><strong>Сборка и тесты</strong></summary>

Для разработки понадобятся Windows, .NET SDK 8.0.4xx и доступ к NuGet. Выполните в корне проекта

~~~powershell
dotnet build MusHotbar.csproj -c Release
dotnet run --project MusHotbar.csproj -c Release
~~~

Автономная сборка для Windows x64

~~~powershell
dotnet publish MusHotbar.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -p:DebugType=None -o dist
~~~

Тесты палитры, аудиоанализа и интерфейса, затем проверка Spotify на локальных тестовых ответах

~~~powershell
dotnet run --project tests -c Release
dotnet run --project tests -c Release -- --spotify
~~~

Флаг `--dock` выводит координаты панели задач. Флаг `--session` создаёт временную медиасессию Windows. Запускайте его после обычных тестов и при закрытом основном виджете.

В основе проекта — C# и WPF. [Media](Services/Media.cs) работает с системными медиасессиями, [Spectrum](Services/Spectrum.cs) использует NAudio и WASAPI, [Palette](Services/Palette.cs) подбирает цвета, а [Dock](Services/Dock.cs) отвечает за позиционирование.

</details>

---

<sub>На иллюстрациях показана демонстрационная подборка. Justice — Prologue · <a href="https://open.spotify.com/track/5yvVYFDUpbnjcnRBgjwTzM">Tame Impala, JENNIE — Dracula</a> · <a href="https://open.spotify.com/track/3gy21TwRSP40aUMwcY7Rtq">Twenty One Pilots — Navigating</a> · <a href="https://open.spotify.com/track/08LKY645KgYD3buqBg65Nx">MORGENSHTERN — Пустой Вокзал (Acoustic Live)</a>.</sub>

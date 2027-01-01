# Tantrum's Battlegrounds Toolkit

[English](README.md) | **Українська**

Безкоштовний оверлей для Полів бою Hearthstone на Windows, а також на Linux через Wine або Proton: MMR суперників, рівні таверни й типи істот біля кожного
портрета, їхні останні столи, рейтинг вашої сесії, темні дари й пошук карт на `F3`. Працює сам по собі, без
Hearthstone Deck Tracker чи іншого трекера, а також поруч із HDT або Firestone.

**Функції, зображення та завантаження: [hsbg.cards/plugin](https://hsbg.cards/plugin)**

![Тулкіт поверх матчу Полів бою](assets/toolkit.png)

## Встановлення

Windows. Для Linux див. [Linux (Wine / Proton)](#linux-wine--proton). Запускайте Hearthstone у режимі
**Borderless** або **Windowed**.

1. Завантажте `TantrumsBattlegroundsToolkit-Setup-X.Y.Z.exe` з
   [Releases](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/releases/latest) або з
   [hsbg.cards/plugin](https://hsbg.cards/plugin).
2. Запустіть його. Якщо Windows SmartScreen попереджає про невідомого видавця, натисніть *Докладніше → Усе одно
   запустити*.
3. Запустіть Hearthstone. Тулкіт живе в треї Windows: клацніть його значок, щоб відкрити налаштування, а в грі
   натисніть `F3` для пошуку карт.

Переходите з плагіна для HDT? Запустіть той самий Setup: він вимкне старий плагін, щоб нічого не показувалося двічі.

Оновлення: дзвіночок біля кнопки пошуку в грі повідомляє про нову версію. Через день після виходу тулкіт сам
встановлює нову версію поза матчем, підписаним Setup релізу з GitHub (**Налаштування → Програма й оновлення**,
*Встановлювати оновлення автоматично*; увімкнено, доки ви не вимкнете). Щоб оновити вручну, запустіть новий Setup. [Нотатки релізів](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/releases)

## Linux (Wine / Proton)

> **Нове, тестування ще триває.** Для Linux тепер є готове завантаження:
> [1.6.0 для Linux через Wine](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/releases/tag/v1.6.0-wine).

Тулкіт — програма для Windows. На Linux він працює через Wine або Proton, той самий, у якому працює ваш Hearthstone
(Lutris, Steam, Heroic чи сам Wine).

### Встановлення

Потрібні Battle.net і Hearthstone, які вже працюють.

1. Завантажте `tantrums-toolkit-1.6.0-linux-wine.tar.gz` з [цього релізу](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/releases/tag/v1.6.0-wine) і розпакуйте його.
2. Запустіть Battle.net, як зазвичай, а потім у розпакованій теці:

   ```sh
   ./install.sh
   ```

3. Пройдіть вікно Setup, яке відкриється.

Надалі запускайте Battle.net і відкривайте **Tantrum's Battlegrounds Toolkit** з меню програм. У грі натисніть `F3`,
щоб відкрити пошук карт; кнопка з шестернею в ньому відкриває налаштування.

У налаштуваннях, у розділі **Програма й оновлення**, вимкніть **Встановлювати оновлення автоматично**. Інакше
наступний реліз для Windows замінить цю збірку, а в ньому ще може не бути виправлень для Wine.

**Видалення:** `./install.sh --uninstall`, коли Battle.net відкрито.

### Або зберіть самостійно

Ще потрібні `git` і .NET SDK 8 або новіший з пакетів вашого дистрибутива.

1. Завантажте код і зберіть його:

   ```sh
   git clone -b wine-proton https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit.git
   cd Tantrums-Battlegrounds-Toolkit
   dotnet build Standalone/Standalone.csproj -c Release
   ```

2. Запустіть Battle.net, як зазвичай, а потім:

   ```sh
   ./installer/linux/install.sh
   ```

**Оновлення:** вийдіть з тулкіта, виконайте `git pull`, знову зберіть і запустіть `install.sh`. **Видалення:**
`./installer/linux/install.sh --uninstall`.

<details>
<summary>Якщо щось не працює</summary>

- **Тулкіт не запускається.** Йому потрібен Wine Mono. У Proton він є; для Wine з вашого дистрибутива це може бути
  окремий пакет, зазвичай `wine-mono`.
- **Оверлей лишається порожнім.** Закрийте тулкіт, Hearthstone і Battle.net. Запустіть Battle.net, потім тулкіт, потім
  Hearthstone з цього вікна Battle.net.
- **Оверлей переходить на інший робочий стіл, має відступ згори або забирає фокус.** Додайте у віконному менеджері
  правило для назви `Tantrum's BG Toolkit - Overlay`: плаваюче, над іншими вікнами, без фокуса під час відкриття, у
  позиції 0,0.
- **Оверлей згасає.** Під Wine так буває щоразу, коли Hearthstone не активне вікно.
- **Battle.net працює у Flatpak** (Bottles, Lutris з Flatpak). `install.sh` поки не може до нього під'єднатися.
- **Моди BepInEx не завантажуються.** У `winecfg` для префікса гри: *Applications → Add application →
  Hearthstone.exe*, далі *Libraries → winhttp → Native then Builtin*. Перезапустіть Hearthstone.

Щось інше? [Створіть issue](https://github.com/RTantrumR/Tantrums-Battlegrounds-Toolkit/issues): вкажіть дистрибутив,
робочий стіл і версію Wine або Proton та додайте `~/.local/share/tantrums-bg-toolkit/run.log` і
`userdata/standalone.log` з теки тулкіта в префіксі гри.

</details>

## Конфіденційність

Тулкіт завантажує дані карт, арт, список модів і сповіщення з hsbg.cards і перевіряє на GitHub, чи вийшла нова
версія. Якщо **Дані матчів** увімкнено (Setup питає про це; у **Налаштування → Дані матчів** той самий перемикач),
після кожного матчу соло на hsbg.cards іде короткий звіт для статистики спільноти: герої лобі, типи істот і місця,
ваш рейтинг і ваш фінальний стіл, без імен — ні вашого, ні суперників. Повний текст:
[політика конфіденційності](https://hsbg.cards/privacy#match-stats) hsbg.cards.

## Видалення

Видаліть «Tantrum's Battlegrounds Toolkit» у Windows **Settings → Apps**. Програма видалення
запитає, чи видалити також налаштування, записи матчів і завантажений арт карт; якщо залишите, вони будуть у теці
`userdata` там, де був встановлений тулкіт.

## Збірка з вихідного коду

Див. [BUILDING.md](BUILDING.md) (англійською). Виправлення текстів тулкіта приймаються як правки до
`HsbgCardLookup/data/ui/<мова>.json`.

## Без російської

Тулкіт не робиться російською і ніколи не буде. Збірка, форк, клон чи будь-яка інша робота на основі цього коду, що
додає російську, не підтримується жодним чином:

- Issues, pull requests і повідомлення про таку збірку або надіслані з неї закриваються без відповіді.
- Така збірка не є Tantrum's Battlegrounds Toolkit і не має себе за нього видавати. Автор залишає за собою право
  вжити проти неї будь-яких заходів, які дозволяють закон і правила платформ, де її розміщено.

## Форки та власні збірки

Нові мови й виправлення приймаються як pull requests до цього репозиторію. Якщо ви випускаєте власну версію, вона
ваша, а не цей тулкіт: їй потрібні власна назва, власний ідентифікатор встановлення і, якщо ви її підписуєте, власний
сертифікат — ніколи «Tantrum's Battlegrounds Toolkit», «TantrumUA», «RTantrumR» чи «hsbg.cards». Назва й опис її
репозиторію мають прямо казати, що вона не пов'язана з автором оригіналу й не підтримується ним. Точні умови —
у [NOTICE](NOTICE) (розділ «Additional terms», англійською).

## Ліцензія

[GNU General Public License v3.0](LICENSE). Що саме вона охоплює та сторонні компоненти — див. [NOTICE](NOTICE).
Версії до 1.1.0 включно були опубліковані під Apache License 2.0.

Показ MMR натхненний плагіном [HDT-BGMMRPlugin](https://github.com/Reign-in-blood/HDT-BGMMRPlugin) і зроблений у
співпраці з його автором.

*Hearthstone — торговельна марка Blizzard Entertainment, Inc. Це неофіційний фанатський проєкт, не пов'язаний із
Blizzard і не схвалений нею.*

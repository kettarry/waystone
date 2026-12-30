# Waystone

![Waystone](docs/media/banner.svg)

[![Latest release](https://img.shields.io/github/v/release/kettarry/waystone?display_name=tag&sort=date&style=flat)](https://github.com/kettarry/waystone/releases/latest)
[![CI](https://img.shields.io/github/actions/workflow/status/kettarry/waystone/ci.yml?branch=main&label=CI&style=flat)](https://github.com/kettarry/waystone/actions/workflows/ci.yml?query=branch%3Amain)
[![License](https://img.shields.io/github/license/kettarry/waystone?style=flat)](LICENSE)

[English](README.md) · **Русский** | **[Скачать ZIP и контрольную сумму](https://github.com/kettarry/waystone/releases/latest)** · [Установка](#установка-на-windows) · [Руководство](docs/guide.ru.md) · [Обратная связь](https://github.com/kettarry/waystone/issues)

Waystone показывает маршрут кампании Path of Exile 2 поверх игры. Когда вы переходите в другую зону, приложение узнаёт об этом из журнала игры и подсказывает, куда идти дальше. Награды вы отмечаете сами. Пропущенная награда означает, что вы побывали в зоне, но не отметили награду.

> [!NOTE]
> Waystone читает только один файл игры — журнал `Client.txt`. Приложение не изменяет игровые файлы, не читает память клиента, не внедряет код и не имитирует ввод.
>
> Waystone — независимый проект. Он не связан с Grinding Gear Games и не получил одобрения студии. [Условия использования GGG](https://www.pathofexile.com/legal/terms-of-use-and-privacy-policy).

**Windows 10 или 11 x64 · WebView2 · Русский и английский**

<a href="docs/screenshot.png"><img src="docs/screenshot.png" width="360" alt="Маршрут кампании в русской версии Waystone"></a>

Язык переключается в шапке. [Панель на английском](docs/screenshot-en.png) · [Отдельный деморежим](docs/guide.ru.md#деморежим). Маршрут, подсказки и список наград хранятся локально. Приложение не собирает их с сайтов гайдов.

## Установка на Windows

Понадобится [Microsoft Edge WebView2 Evergreen Runtime](https://developer.microsoft.com/microsoft-edge/webview2/). В архив уже входит .NET 10, но не WebView2. Играйте в оконном режиме или в окне без рамки. В эксклюзивном полноэкранном режиме панель может не отображаться.

1. Скачайте `Waystone-win-x64.zip` и `Waystone-win-x64.zip.sha256` из [одного выпуска](https://github.com/kettarry/waystone/releases/latest).
2. В PowerShell из папки загрузки выполните `Get-FileHash .\Waystone-win-x64.zip -Algorithm SHA256`. Сравните результат с первым полем файла `.sha256`. При несовпадении остановитесь. Проверка выявляет повреждение файла, но не подтверждает издателя. Приложение не подписано, поэтому SmartScreen может показать предупреждение.
3. Создайте отдельную папку с правом записи. Распакуйте в неё **весь архив**: внутри нет общей папки. Запустите `Waystone.exe`. При ручном обновлении сначала закройте Waystone через трей и распакуйте проверенный архив поверх старых файлов.

Откройте **Маршрут**. Клавиши `Ctrl+Alt+O` скрывают и показывают панель.

[Билды](docs/guide.ru.md#билды-и-пассивные-умения) · [Трейд](docs/guide.ru.md#трейд) · [Обновления](docs/guide.ru.md#обновления) · [Клавиши](docs/guide.ru.md#горячие-клавиши) · [Журнал и личные данные](docs/guide.ru.md#журнал-и-локальные-файлы)

[История выпусков](docs/releases) · [Разработка](docs/guide.ru.md#разработка) · [Лицензия MIT](LICENSE)

Права на Path of Exile и связанные товарные знаки принадлежат их владельцам.
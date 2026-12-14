# Zapret + TG для Windows

<img src="docs/logo.png" width="72" align="right" alt="Иконка Zapret + TG" />

Графическая оболочка для Windows, которая объединяет установку и управление Zapret с локальным MTProto-прокси для Telegram. В сборку входят [Zapret 2.0.0 от Flowseal](https://github.com/Flowseal/zapret-discord-youtube/releases/tag/2.0.0) и [TG WS Proxy 1.12.0 от Flowseal](https://github.com/Flowseal/tg-ws-proxy/releases/tag/v1.12.0).

[Скачать сборку Windows x64](https://github.com/LImpaR1/zapret-tg-windows/releases/latest) · [Собрать из исходников](BUILD.md) · [Сообщить об ошибке](https://github.com/LImpaR1/zapret-tg-windows/issues/new)

## Установка

1. Скачайте ZIP со [страницы релизов](../../releases) и извлеките `ZapretTG.exe`.
2. Запустите EXE, выберите папку и нажмите **«Установить»**. Обе части входят в EXE. Для установки службы и управления движком Zapret Windows может запросить права администратора.
3. В приложении выберите стратегию Zapret и запустите движок. Для Telegram откройте вкладку **Telegram**, запустите прокси и нажмите **«Открыть в Telegram»**.

Если приложение уже установлено, полностью закройте его через значок в трее и запустите новый EXE. Настройки Telegram сохраняются сразу. Если настройка требует перезапуска, оболочка перезапускает движок Telegram.

Сборка предназначена для Windows x64 и поставляется без цифровой подписи. Версии компонентов и сведения об их исходниках приведены в [заметках о сторонних компонентах](THIRD_PARTY.md).

Отдельный проект для телефона — [TG WS Proxy для Android](https://github.com/LImpaR1/tg-ws-proxy-android).

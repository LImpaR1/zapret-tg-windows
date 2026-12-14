# Сторонние компоненты

В Windows-сборке v0.1 используются следующие компоненты. Лицензионные тексты приложены в папке `licenses/`.

| Компонент | Версия и исходники |
|---|---|
| Стратегии и комплект Zapret от Flowseal | [Zapret 2.0.0](https://github.com/Flowseal/zapret-discord-youtube/releases/tag/2.0.0), [исходники](https://github.com/Flowseal/zapret-discord-youtube/tree/2.0.0), [MIT](licenses/Flowseal-Zapret-MIT.txt) |
| Движок Zapret | [zapret2 от bol-van](https://github.com/bol-van/zapret2), версия из комплекта Flowseal 2.0.0 |
| Локальный MTProto-прокси | [TG WS Proxy 1.12.0 от Flowseal](https://github.com/Flowseal/tg-ws-proxy/tree/v1.12.0), [MIT](licenses/Flowseal-TG-WS-Proxy-MIT.txt) |
| Python | [CPython 3.12](https://www.python.org/downloads/), [лицензия](licenses/Python.txt) |
| Cygwin DLL | [Исходники Cygwin 3.4.10](https://github.com/mirror/newlib-cygwin/tree/cygwin-3.4.10), [условия лицензии](https://cygwin.com/licensing.html) |
| WinDivert | [Исходники WinDivert 2.2.2](https://github.com/basil00/WinDivert/tree/v2.2.2), [лицензия](licenses/WinDivert.txt) |
| pystray | [Исходный пакет pystray 0.19.5](https://pypi.org/project/pystray/0.19.5/#files) |

Уведомления о лицензиях остальных библиотек Python входят во встроенный пакет приложения. Для их просмотра можно извлечь `payload.zip` с помощью скрипта из [инструкции по сборке](BUILD.md).

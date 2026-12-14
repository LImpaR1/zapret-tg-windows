# Сборка Zapret + TG

Для сборки нужны Windows x64, PowerShell и компилятор C# из .NET Framework. В репозитории находятся исходники оболочки в `src/`, сборщика в `builder/` и проверки в `tests/`.

## Собрать версию с теми же компонентами

Скачайте ZIP [релиза v0.1](https://github.com/LImpaR1/zapret-tg-windows/releases/tag/v0.1), извлеките `ZapretTG.exe` в отдельную папку, например `build\published\`, и выполните из корня репозитория:

```powershell
.\tools\Get-ReleaseInputs.ps1 -ReleaseExe .\build\published\ZapretTG.exe
.\build.ps1 -PayloadPath .\build\release-inputs\payload.zip -ZapretZip .\build\release-inputs\flowseal.zip -ZapretVersion 2.0.0 -OutputPath .\build\ZapretTG.exe
```

Скрипт подготовки читает из EXE встроенные ZIP и версию Zapret. Сборка создаёт новый EXE с датой сборки в свойствах файла.

## Собрать с новыми выпусками компонентов

Нужен Python 3.11 или новее с pip. Сначала извлеките пакет Python и прокси, как описано выше. Поместите полученный `payload.zip` в корень проекта. Положите в `builder\Входящие` **Source code (zip)** [релиза TG WS Proxy](https://github.com/Flowseal/tg-ws-proxy/releases) и **Windows ZIP** [релиза Zapret](https://github.com/Flowseal/zapret-discord-youtube/releases).

```powershell
python .\builder\assemble.py
```

Сборщик проверяет распаковку Zapret, загрузку стратегий и запуск прокси. EXE и файл состава появятся в `builder\Сборки`.
